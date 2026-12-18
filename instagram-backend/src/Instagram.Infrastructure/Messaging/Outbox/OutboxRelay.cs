using System.Diagnostics;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Instagram.Infrastructure.Messaging.Outbox;

/// <summary>
/// Publishes outbox rows to SQS. Delivery is at least once: if the process dies after sending and before the row is
/// marked processed, the row is sent again, so consumers must be idempotent. Safe to run in several replicas.
/// </summary>
public sealed partial class OutboxRelay : BackgroundService
{
    private static readonly TimeSpan CleanupEvery = TimeSpan.FromMinutes(1);

    private readonly IOutboxStore _store;
    private readonly IAmazonSQS _sqs;
    private readonly OutboxRelayOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboxRelay> _logger;

    public OutboxRelay(IOutboxStore store, IAmazonSQS sqs, OutboxRelayOptions options, TimeProvider time, ILogger<OutboxRelay> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _store = store;
        _sqs = sqs;
        _options = options;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // never block host startup

        var nextCleanup = _time.GetUtcNow();
        while (!stoppingToken.IsCancellationRequested)
        {
            int dispatched;
            try
            {
                dispatched = await _store.DispatchPendingAsync(_options.BatchSize, SendAsync, stoppingToken);

                if (_time.GetUtcNow() >= nextCleanup)
                {
                    await _store.DeleteProcessedBeforeAsync(_time.GetUtcNow() - _options.Retention, stoppingToken);
                    nextCleanup = _time.GetUtcNow() + CleanupEvery;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogRelayFailed(ex);
                await DelayOrStopAsync(_options.ErrorBackoff, stoppingToken);
                continue;
            }

            if (dispatched < _options.BatchSize)
            {
                await DelayOrStopAsync(_options.PollInterval, stoppingToken); // a full batch means more is waiting
            }
        }
    }

    private async Task SendAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (!_options.QueueUrlsByType.TryGetValue(message.Type, out var queueUrl))
        {
            throw new InvalidOperationException($"No queue is configured for outbox message type '{message.Type}'.");
        }

        // The producer span continues the trace of whatever wrote the row; its id (or, with no listener, the stored
        // one) travels with the message so the consumer's span continues the same trace.
        ActivityContext parent = default;
        _ = message.TraceParent is not null && ActivityContext.TryParse(message.TraceParent, null, out parent);
        using var activity = InstagramTelemetry.Source.StartActivity($"{message.Type} publish", ActivityKind.Producer, parent);
        activity?.SetTag("messaging.system", "aws_sqs");
        activity?.SetTag("messaging.operation", "publish");
        activity?.SetTag("instagram.outbox.type", message.Type);
        var request = new SendMessageRequest { QueueUrl = queueUrl, MessageBody = message.Payload };
        var carried = activity?.Id ?? message.TraceParent;
        if (carried is not null)
        {
            // SDK v4 leaves collection properties null until assigned.
            request.MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                [InstagramTelemetry.TraceParentKey] = new() { DataType = "String", StringValue = carried },
            };
        }

        try
        {
            await _sqs.SendMessageAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            activity?.AddException(ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }

        var tags = new KeyValuePair<string, object?>("type", message.Type);
        InstagramTelemetry.OutboxPublished.Add(1, tags);
        InstagramTelemetry.OutboxLag.Record((_time.GetUtcNow() - message.CreatedAt).TotalSeconds, tags);
    }

    private static async Task DelayOrStopAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // stopping; the loop condition ends the relay
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay failed; retrying after the backoff")]
    private partial void LogRelayFailed(Exception exception);
}
