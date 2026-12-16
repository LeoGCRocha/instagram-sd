using Instagram.Application.Follows;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Follows;

/// <summary>
/// Defines success for IFamousTransitions.TryMarkFamousAsync (docs/flows/03, box V). These start RED: the owner
/// implements the statement. Thresholds: famous at 10,000 followers or more (flow 03), never below.
/// </summary>
public sealed class FamousTransitionsTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;

    public FamousTransitionsTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Flips_an_account_at_the_threshold_and_records_one_event()
    {
        var account = await SeedAsync(followers: 10_000);

        Assert.True(await TryAsync(account));

        Assert.True(await IsFamousAsync(account));
        Assert.Single(await EventsForAsync(account));
    }

    [Fact]
    public async Task Does_nothing_below_the_threshold()
    {
        var account = await SeedAsync(followers: 9_999);

        Assert.False(await TryAsync(account));

        Assert.False(await IsFamousAsync(account));
        Assert.Empty(await EventsForAsync(account));
    }

    [Fact]
    public async Task A_second_call_flips_nothing_and_records_nothing()
    {
        var account = await SeedAsync(followers: 12_000);
        await TryAsync(account);

        Assert.False(await TryAsync(account));

        Assert.Single(await EventsForAsync(account));
    }

    [Fact]
    public async Task Concurrent_calls_produce_exactly_one_flip()
    {
        var account = await SeedAsync(followers: 12_000);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => TryAsync(account)));

        Assert.Single(results, r => r);
        Assert.Single(await EventsForAsync(account));
    }

    [Fact]
    public async Task Unknown_account_flips_nothing()
    {
        Assert.False(await TryAsync(Guid.CreateVersion7()));
    }

    [Fact]
    public async Task Returns_a_famous_account_to_normal_below_the_lower_threshold_and_records_one_event()
    {
        var account = await SeedAsync(followers: 8_999, famous: true);

        Assert.True(await TryNormalAsync(account));

        Assert.False(await IsFamousAsync(account));
        Assert.Single(await EventsForAsync(account, OutboxMessageTypes.BecameNormal));
    }

    [Fact]
    public async Task Hysteresis_keeps_an_account_famous_between_9000_and_the_flip_up_threshold()
    {
        var account = await SeedAsync(followers: 9_000, famous: true);

        Assert.False(await TryNormalAsync(account));

        Assert.True(await IsFamousAsync(account));
        Assert.Empty(await EventsForAsync(account, OutboxMessageTypes.BecameNormal));
    }

    [Fact]
    public async Task A_normal_account_is_never_flipped_back_and_a_second_call_writes_nothing()
    {
        var normal = await SeedAsync(followers: 10);
        Assert.False(await TryNormalAsync(normal));

        var famous = await SeedAsync(followers: 100, famous: true);
        await TryNormalAsync(famous);
        Assert.False(await TryNormalAsync(famous));
        Assert.Single(await EventsForAsync(famous, OutboxMessageTypes.BecameNormal));
    }

    [Fact]
    public async Task Concurrent_flips_back_produce_exactly_one_event()
    {
        var account = await SeedAsync(followers: 100, famous: true);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => TryNormalAsync(account)));

        Assert.Single(results, r => r);
        Assert.Single(await EventsForAsync(account, OutboxMessageTypes.BecameNormal));
    }

    private Task<bool> TryNormalAsync(Guid accountId) =>
        _services.GetRequiredService<IFamousTransitions>().TryMarkNormalAsync(accountId, CancellationToken.None);

    private Task<bool> TryAsync(Guid accountId) =>
        _services.GetRequiredService<IFamousTransitions>().TryMarkFamousAsync(accountId, CancellationToken.None);

    private async Task<Guid> SeedAsync(long followers, bool famous = false)
    {
        await using var db = await _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>().CreateDbContextAsync();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE users SET follower_count = {followers}, is_famous = {famous} WHERE id = {user.Id}");
        return user.Id;
    }

    private async Task<bool> IsFamousAsync(Guid id)
    {
        await using var db = await _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>().CreateDbContextAsync();
        return await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.IsFamous).SingleAsync();
    }

    private async Task<List<OutboxMessage>> EventsForAsync(Guid id, string type = OutboxMessageTypes.BecameFamous)
    {
        var needle = id.ToString();
        await using var db = await _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>().CreateDbContextAsync();
        return await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type == type && m.Payload.Contains(needle))
            .ToListAsync();
    }
}
