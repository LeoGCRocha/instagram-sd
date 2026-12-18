using System.Diagnostics;
using Amazon.SQS.Model;
using Instagram.Application.Telemetry;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Aws;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Instagram.IntegrationTests.Telemetry;

/// <summary>
/// One trace id from the request that caused an event to the worker that handles it: the outbox row stores the W3C
/// <c>traceparent</c>, the relay sends it as an SQS message attribute, and the consumer continues the trace from it.
/// Activities only exist while something listens, as OpenTelemetry does in production, so each test registers a listener.
/// </summary>
public sealed class TracePropagationTests : IClassFixture<FlociFixture>, IClassFixture<PostgresFixture>, IAsyncLifetime, IDisposable
{
    private readonly FlociFixture _aws;
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private readonly ActivityListener _listener = new()
    {
        ShouldListenTo = source => source.Name == InstagramTelemetry.Name,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
    };

    public TracePropagationTests(FlociFixture aws, PostgresFixture postgres)
    {
        _aws = aws;
        _services = new ServiceCollection().AddPersistence(postgres.ConnectionString).BuildServiceProvider();
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
        ActivitySource.AddActivityListener(_listener);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    public void Dispose() => _listener.Dispose();

    [Fact]
    public void An_outbox_row_created_inside_a_trace_remembers_its_traceparent_and_one_outside_has_none()
    {
        Assert.Null(OutboxMessage.Create("t", "{}", DateTimeOffset.UtcNow).TraceParent);

        using var request = InstagramTelemetry.Source.StartActivity("request");
        var message = OutboxMessage.Create("t", "{}", DateTimeOffset.UtcNow);

        Assert.Equal(request!.Id, message.TraceParent);
    }

    [Fact]
    public async Task The_traceparent_survives_the_database_round_trip()
    {
        using var request = InstagramTelemetry.Source.StartActivity("request");
        var message = OutboxMessage.Create("t", "{}", DateTimeOffset.UtcNow);
        await using (var db = await _contexts.CreateDbContextAsync())
        {
            db.OutboxMessages.Add(message);
            await db.SaveChangesAsync();
        }

        await using var read = await _contexts.CreateDbContextAsync();
        var stored = await read.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == message.Id);

        Assert.Equal(request!.Id, stored.TraceParent);
    }

    [Fact]
    public async Task The_relay_forwards_the_trace_as_an_sqs_attribute_in_the_same_trace()
    {
        var queueUrl = (await _aws.Sqs.CreateQueueAsync($"trace-{Guid.NewGuid():N}")).QueueUrl;
        ActivityTraceId originalTrace;
        await using (var db = await _contexts.CreateDbContextAsync())
        {
            await db.OutboxMessages.ExecuteDeleteAsync();
            using var request = InstagramTelemetry.Source.StartActivity("request");
            originalTrace = request!.TraceId;
            db.OutboxMessages.Add(OutboxMessage.Create("PhotoUploaded", "{}", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        using var relay = new OutboxRelay(
            new OutboxStore(_contexts, TimeProvider.System),
            _aws.Sqs,
            new OutboxRelayOptions
            {
                QueueUrlsByType = new Dictionary<string, string> { ["PhotoUploaded"] = queueUrl },
                PollInterval = TimeSpan.FromMilliseconds(100),
            },
            TimeProvider.System,
            NullLogger<OutboxRelay>.Instance);
        await relay.StartAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var received = await _aws.Sqs.ReceiveMessageAsync(
            new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 10, MessageAttributeNames = ["traceparent"] }, cts.Token);
        await relay.StopAsync(CancellationToken.None);

        var attribute = Assert.Single(received.Messages).MessageAttributes["traceparent"].StringValue;
        Assert.Equal(originalTrace, ActivityContext.Parse(attribute, null).TraceId);
    }

    [Fact]
    public async Task A_consumer_continues_the_trace_carried_by_the_message_and_starts_a_new_one_without_it()
    {
        var queueUrl = (await _aws.Sqs.CreateQueueAsync($"consume-{Guid.NewGuid():N}")).QueueUrl;
        using var origin = InstagramTelemetry.Source.StartActivity("origin");
        var carried = origin!.Id!;
        origin.Stop();
        await _aws.Sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = queueUrl,
            MessageBody = "with-trace",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                ["traceparent"] = new() { DataType = "String", StringValue = carried },
            },
        });
        await _aws.Sqs.SendMessageAsync(queueUrl, "without-trace");
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, Activity?>();

        using var consumer = new TestConsumer(_aws.Sqs, new SqsConsumerOptions { QueueUrl = queueUrl, WaitTimeSeconds = 1 }, message =>
        {
            seen[message.Body] = Activity.Current;
            return Task.CompletedTask;
        });
        await consumer.StartAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (seen.Count < 2)
        {
            await Task.Delay(100, cts.Token);
        }

        await consumer.StopAsync(CancellationToken.None);

        var continued = seen["with-trace"];
        Assert.NotNull(continued);
        Assert.Equal(origin.TraceId, continued.TraceId);
        Assert.Equal(origin.SpanId, continued.ParentSpanId);
        Assert.Equal(ActivityKind.Consumer, continued.Kind);
        var fresh = seen["without-trace"];
        Assert.NotNull(fresh);
        Assert.NotEqual(origin.TraceId, fresh.TraceId);
    }

    private sealed class TestConsumer(Amazon.SQS.IAmazonSQS sqs, SqsConsumerOptions options, Func<Message, Task> handler)
        : SqsConsumer(sqs, options, NullLogger.Instance)
    {
        protected override Task HandleAsync(Message message, CancellationToken cancellationToken) => handler(message);
    }
}
