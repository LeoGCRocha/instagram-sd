using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Instagram.Infrastructure.Messaging;

/// <summary>
/// Consumer loop for an SQS standard queue.
/// <list type="bullet">
/// <item>Long polls up to <see cref="SqsConsumerOptions.MaxMessages"/> messages per call.</item>
/// <item>Handles the messages of a batch concurrently and independently: one failure never blocks the others.</item>
/// <item>Success means <see cref="HandleAsync"/> returned: the message is then deleted (the SQS "ack"),
/// with a single DeleteMessageBatch call per batch.</item>
/// <item>An exception means retry: no delete it, and the visibility timeout is reset to an exponential delay.
/// After the queue's maxReceiveCount receives, SQS moves the message to the DLQ by itself.</item>
/// </list>
/// Delivery is at least once and unordered, so handlers must be idempotent.
/// </summary>
public abstract partial class SqsConsumer : BackgroundService
{
    // SQS charges per request, so it's really useful to do batch processing.
    // Each message is delegated to a single consumer, so if we need to implement FAN-OUT, we need to use the SNS
    //  it's really close to. EXCHANGE from Rabbit MQ
    // SQS have retention from 1 minute to 14 days
    // A new consumer (queue) plugged in the SNS cannot receive messages from the past
    private const string ReceiveCountAttribute = "ApproximateReceiveCount";
    private static readonly TimeSpan DeleteGracePeriod = TimeSpan.FromSeconds(5);

    private readonly IAmazonSQS _sqs;
    private readonly SqsConsumerOptions _options;
    private readonly ILogger _logger;
    private readonly string _queueName;

    protected SqsConsumer(IAmazonSQS sqs, SqsConsumerOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sqs);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _sqs = sqs;
        _options = options;
        _logger = logger;
        _queueName = options.QueueUrl[(options.QueueUrl.LastIndexOf('/') + 1)..]; // the last path segment of the URL
    }

    /// <summary>
    /// Processes one message. Return to acknowledge it. Throw to retry it later.
    /// For a failure that retrying cannot fix, record the outcome (for example Photo.MarkFailed) and return.
    /// </summary>
    protected abstract Task HandleAsync(Message message, CancellationToken cancellationToken);

    /// <summary>How many times SQS delivered this message, this delivery included (approximate).</summary>
    private static int GetReceiveCount(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return message.Attributes is not null
            && message.Attributes.TryGetValue(ReceiveCountAttribute, out var value)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            ? count
            : 1;
    }

    /// <summary>Hide time before the next attempt, given how many times the message was received so far.</summary>
    protected virtual TimeSpan RetryDelay(int receiveCount)
    {
        var exponential = _options.RetryBaseDelay * Math.Pow(2, Math.Max(receiveCount - 1, 0));
        var capped = exponential < _options.RetryMaxDelay ? exponential : _options.RetryMaxDelay;
        var jitter = RandomNumberGenerator.GetInt32(80, 121) / 100.0; // 0.8 to 1.2, avoids retry stampedes
        return capped * jitter;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // never block host startup

        await Task.WhenAll(
            Enumerable.Range(0, _options.Pollers).Select(_ => PollAsync(stoppingToken)));
    }

    private async Task PollAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<Message> batch;
            try
            {
                batch = await ReceiveAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogReceiveFailed(ex);
                await DelayOrStopAsync(_options.ReceiveErrorBackoff, stoppingToken);
                continue;
            }

            if (batch.Count == 0)
            {
                continue; // long poll expired with nothing to do
            }

            var succeeded = await Task.WhenAll(batch.Select(message => ProcessAsync(message, stoppingToken)));
            await DeleteAsync(batch.Where((_, i) => succeeded[i]).ToList());
        }
    }

    private async Task<IReadOnlyList<Message>> ReceiveAsync(CancellationToken cancellationToken)
    {
        var response = await _sqs.ReceiveMessageAsync(
            new ReceiveMessageRequest
            {
                QueueUrl = _options.QueueUrl,
                MaxNumberOfMessages = _options.MaxMessages,
                WaitTimeSeconds = _options.WaitTimeSeconds,
                MessageSystemAttributeNames = [ReceiveCountAttribute],
                MessageAttributeNames = [InstagramTelemetry.TraceParentKey],
            },
            cancellationToken);

        return response.Messages ?? [];
    }

    /// <returns>True when the message was handled and can be deleted.</returns>
    private async Task<bool> ProcessAsync(Message message, CancellationToken stoppingToken)
    {
        // One consumer span per message, continuing the trace the producer put in the message (none for a message that
        // did not come through the outbox, such as an S3 event: then the span starts a new trace).
        ActivityContext parent = default;
        _ = message.MessageAttributes is not null
            && message.MessageAttributes.TryGetValue(InstagramTelemetry.TraceParentKey, out var carried)
            && ActivityContext.TryParse(carried.StringValue, null, out parent);
        using var activity = InstagramTelemetry.Source.StartActivity($"{_queueName} process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "aws_sqs");
        activity?.SetTag("messaging.destination.name", _queueName);
        activity?.SetTag("messaging.operation", "process");
        activity?.SetTag("messaging.message.id", message.MessageId);

        var started = Stopwatch.GetTimestamp();
        var outcome = "ok";
        try
        {
            await HandleAsync(message, stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            outcome = "cancelled";
            return false; // shutting down: leave it, it returns after the visibility timeout
        }
        catch (Exception ex)
        {
            outcome = "retry";
            activity?.AddException(ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            var receiveCount = GetReceiveCount(message);
            activity?.SetTag("messaging.sqs.receive_count", receiveCount);
            var delay = RetryDelay(receiveCount);
            LogHandlerFailed(ex, message.MessageId, receiveCount, delay.TotalSeconds);
            await ScheduleRetryAsync(message, delay, stoppingToken);
            return false;
        }
        finally
        {
            InstagramTelemetry.MessagesHandled.Add(
                1, new KeyValuePair<string, object?>("queue", _queueName), new KeyValuePair<string, object?>("outcome", outcome));
            InstagramTelemetry.MessageDuration.Record(
                Stopwatch.GetElapsedTime(started).TotalSeconds, new KeyValuePair<string, object?>("queue", _queueName));
        }
    }

    private async Task ScheduleRetryAsync(Message message, TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await _sqs.ChangeMessageVisibilityAsync(
                _options.QueueUrl, message.ReceiptHandle, (int)Math.Ceiling(delay.TotalSeconds), cancellationToken);
        }
        catch (Exception ex)
        {
            // Not fatal: the message still returns after the queue's own visibility timeout.
            LogRetryScheduleFailed(ex, message.MessageId);
        }
    }

    private async Task DeleteAsync(List<Message> handled)
    {
        if (handled.Count == 0)
        {
            return;
        }

        // Not tied to the stopping token: work that already finished must still be acknowledged on shutdown.
        using var grace = new CancellationTokenSource(DeleteGracePeriod);
        try
        {
            var response = await _sqs.DeleteMessageBatchAsync(
                new DeleteMessageBatchRequest
                {
                    QueueUrl = _options.QueueUrl,
                    Entries = handled
                        .Select((message, i) => new DeleteMessageBatchRequestEntry
                        {
                            Id = i.ToString(CultureInfo.InvariantCulture),
                            ReceiptHandle = message.ReceiptHandle,
                        })
                        .ToList(),
                },
                grace.Token);

            // A batch call can succeed as a whole and still fail entries; they will simply be redelivered.
            foreach (var failed in response.Failed ?? [])
            {
                LogDeleteEntryFailed(handled[int.Parse(failed.Id, CultureInfo.InvariantCulture)].MessageId, failed.Code, failed.Message);
            }
        }
        catch (Exception ex)
        {
            LogDeleteBatchFailed(ex, handled.Count); // redelivery is safe: handlers are idempotent
        }
    }

    private static async Task DelayOrStopAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // stopping; the loop condition ends the poller
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "SQS receive failed")]
    private partial void LogReceiveFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message {MessageId} failed on receive #{ReceiveCount}; retry in {DelaySeconds:F0}s or DLQ")]
    private partial void LogHandlerFailed(Exception exception, string messageId, int receiveCount, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not change visibility of message {MessageId}")]
    private partial void LogRetryScheduleFailed(Exception exception, string messageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Delete failed for message {MessageId}: {Code} {Reason}; it will be redelivered")]
    private partial void LogDeleteEntryFailed(string messageId, string code, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "DeleteMessageBatch failed for {Count} messages; they will be redelivered")]
    private partial void LogDeleteBatchFailed(Exception exception, int count);
}
