using Amazon.SQS.Model;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Aws;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Instagram.IntegrationTests.Outbox;

public sealed class OutboxRelayTests : IClassFixture<FlociFixture>, IClassFixture<PostgresFixture>, IAsyncLifetime, IDisposable
{
    private readonly FlociFixture _aws;
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private OutboxRelay? _relay;

    public OutboxRelayTests(FlociFixture aws, PostgresFixture postgres)
    {
        _aws = aws;
        _services = new ServiceCollection().AddPersistence(postgres.ConnectionString).BuildServiceProvider();
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
    }

    public async Task InitializeAsync()
    {
        await using var db = await _contexts.CreateDbContextAsync();
        await db.OutboxMessages.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        if (_relay is not null)
        {
            await _relay.StopAsync(CancellationToken.None);
        }

        await _services.DisposeAsync();
    }

    public void Dispose() => _relay?.Dispose();

    [Fact]
    public async Task Pending_messages_reach_the_queue_for_their_type_and_are_marked_processed()
    {
        var queueUrl = (await _aws.Sqs.CreateQueueAsync($"relay-{Guid.NewGuid():N}")).QueueUrl;
        await SeedAsync("PhotoUploaded", """{"photoId":"p-1"}""");
        await StartRelayAsync(new Dictionary<string, string> { ["PhotoUploaded"] = queueUrl });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var received = await _aws.Sqs.ReceiveMessageAsync(
            new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 10 }, cts.Token);

        Assert.Equal("""{"photoId":"p-1"}""", Assert.Single(received.Messages).Body);
        await WaitUntilAsync(async () => await PendingAsync() == 0);
    }

    [Fact]
    public async Task A_message_type_without_a_queue_stays_pending_instead_of_being_lost()
    {
        await SeedAsync("UnknownType", "{}");
        await StartRelayAsync(new Dictionary<string, string>());

        await Task.Delay(1_500); // several polls and backoffs

        Assert.Equal(1, await PendingAsync());
    }

    private async Task StartRelayAsync(IReadOnlyDictionary<string, string> queues)
    {
        _relay = new OutboxRelay(
            new OutboxStore(_contexts, TimeProvider.System),
            _aws.Sqs,
            new OutboxRelayOptions
            {
                QueueUrlsByType = queues,
                PollInterval = TimeSpan.FromMilliseconds(100),
                ErrorBackoff = TimeSpan.FromMilliseconds(200),
            },
            TimeProvider.System,
            NullLogger<OutboxRelay>.Instance);
        await _relay.StartAsync(CancellationToken.None);
    }

    private async Task SeedAsync(string type, string payload)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        db.OutboxMessages.Add(OutboxMessage.Create(type, payload, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
    }

    private async Task<int> PendingAsync()
    {
        await using var db = await _contexts.CreateDbContextAsync();
        return await db.OutboxMessages.CountAsync(m => m.ProcessedAt == null);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!await condition())
        {
            await Task.Delay(100, cts.Token);
        }
    }
}
