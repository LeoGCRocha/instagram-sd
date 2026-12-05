using System.Collections.Concurrent;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Outbox;

public sealed class OutboxStoreTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;

    public OutboxStoreTests(PostgresFixture postgres)
    {
        _services = new ServiceCollection().AddPersistence(postgres.ConnectionString).BuildServiceProvider();
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
    }

    public async Task InitializeAsync()
    {
        await using var db = await _contexts.CreateDbContextAsync();
        await db.OutboxMessages.ExecuteDeleteAsync(); // the container is shared by the tests of this class
    }

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Dispatches_oldest_first_up_to_the_batch_size_and_marks_them_processed()
    {
        await SeedAsync(5);
        var store = new OutboxStore(_contexts, new FixedTime(Start.AddHours(1)));
        var seen = new List<string>();

        var dispatched = await store.DispatchPendingAsync(3, (m, _) => { seen.Add(m.Payload); return Task.CompletedTask; }, CancellationToken.None);

        Assert.Equal(3, dispatched);
        Assert.Equal(["payload-0", "payload-1", "payload-2"], seen);
        Assert.Equal(2, await PendingAsync());
    }

    [Fact]
    public async Task A_failing_dispatch_keeps_that_message_pending_and_records_the_earlier_ones()
    {
        await SeedAsync(3);
        var store = new OutboxStore(_contexts, new FixedTime(Start.AddHours(1)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.DispatchPendingAsync(
            10,
            (m, _) => m.Payload == "payload-1" ? throw new InvalidOperationException("boom") : Task.CompletedTask,
            CancellationToken.None));

        Assert.Equal(2, await PendingAsync()); // payload-1 and payload-2 remain; payload-0 was recorded as sent
    }

    [Fact]
    public async Task Concurrent_dispatchers_never_send_the_same_message_twice()
    {
        await SeedAsync(60);
        var store = new OutboxStore(_contexts, TimeProvider.System);
        var sent = new ConcurrentBag<string>();

        async Task DrainAsync()
        {
            while (await store.DispatchPendingAsync(
                       7, async (m, ct) => { await Task.Delay(5, ct); sent.Add(m.Payload); }, CancellationToken.None) > 0)
            {
            }
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => DrainAsync()));

        Assert.Equal(60, sent.Count);
        Assert.Equal(60, sent.Distinct().Count());
        Assert.Equal(0, await PendingAsync());
    }

    [Fact]
    public async Task Cleanup_deletes_only_old_processed_messages()
    {
        await SeedAsync(2);
        var oldStore = new OutboxStore(_contexts, new FixedTime(Start));
        await oldStore.DispatchPendingAsync(1, (_, _) => Task.CompletedTask, CancellationToken.None); // processed at Start
        var newStore = new OutboxStore(_contexts, new FixedTime(Start.AddDays(10)));
        await newStore.DispatchPendingAsync(1, (_, _) => Task.CompletedTask, CancellationToken.None); // processed at Start+10d

        var deleted = await newStore.DeleteProcessedBeforeAsync(Start.AddDays(5), CancellationToken.None);

        Assert.Equal(1, deleted);
        await using var db = await _contexts.CreateDbContextAsync();
        Assert.Equal(1, await db.OutboxMessages.CountAsync());
    }

    private async Task SeedAsync(int count)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        for (var i = 0; i < count; i++)
        {
            db.OutboxMessages.Add(OutboxMessage.Create("test", $"payload-{i}", Start.AddSeconds(i)));
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> PendingAsync()
    {
        await using var db = await _contexts.CreateDbContextAsync();
        return await db.OutboxMessages.CountAsync(m => m.ProcessedAt == null);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
