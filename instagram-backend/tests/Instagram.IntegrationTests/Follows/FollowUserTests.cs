using System.Text.Json;
using Instagram.Application;
using Instagram.Application.Follows;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Follows;

/// <summary>docs/flows/01-follow.md against real Postgres: edge, count and outbox row move together or not at all.</summary>
public sealed class FollowUserTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;

    public FollowUserTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddFollows()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Follow_writes_the_edge_increments_the_count_and_records_one_event()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());

        var outcome = await FollowAsync(a, b);

        Assert.Equal(FollowOutcome.Followed, outcome);
        Assert.True(await EdgeExistsAsync(a, b));
        Assert.Equal(1, await FollowerCountAsync(b));
        Assert.Equal(0, await FollowerCountAsync(a));
        var message = Assert.Single(await OutboxForAsync(b));
        Assert.Equal(OutboxMessageTypes.FollowChanged, message.Type);
        var payload = JsonSerializer.Deserialize(message.Payload, FollowChangedJsonContext.Default.FollowChanged)!;
        Assert.Equal((a, b, FollowChangeKind.Follow), (payload.FollowerId, payload.FollowingId, payload.Kind));
    }

    [Fact]
    public async Task Repeated_follow_reports_already_following_and_writes_nothing()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());
        await FollowAsync(a, b);

        var outcome = await FollowAsync(a, b);

        Assert.Equal(FollowOutcome.AlreadyFollowing, outcome);
        Assert.Equal(1, await FollowerCountAsync(b));
        Assert.Single(await OutboxForAsync(b));
    }

    [Fact]
    public async Task Concurrent_identical_follows_count_once()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => FollowAsync(a, b)));

        Assert.Single(outcomes, o => o == FollowOutcome.Followed);
        Assert.Equal(1, await FollowerCountAsync(b));
        Assert.Single(await OutboxForAsync(b));
    }

    [Fact]
    public async Task Concurrent_follows_from_different_users_give_an_exact_count()
    {
        var b = await SeedUserAsync();
        var followers = new List<Guid>();
        for (var i = 0; i < 20; i++)
        {
            followers.Add(await SeedUserAsync());
        }

        await Task.WhenAll(followers.Select(f => FollowAsync(f, b)));

        Assert.Equal(20, await FollowerCountAsync(b));
        Assert.Equal(20, (await OutboxForAsync(b)).Count);
    }

    [Fact]
    public async Task Unknown_account_is_reported_and_nothing_is_written()
    {
        var a = await SeedUserAsync();
        var ghost = Guid.CreateVersion7();

        Assert.Equal(FollowOutcome.UserNotFound, await FollowAsync(a, ghost));
        Assert.Equal(FollowOutcome.UserNotFound, await FollowAsync(ghost, a));
        Assert.Equal(0, await FollowerCountAsync(a));
        Assert.Empty(await OutboxForAsync(ghost));
        Assert.Empty(await OutboxForAsync(a));
    }

    [Fact]
    public async Task Self_follow_is_rejected_before_any_write()
    {
        var a = await SeedUserAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => FollowAsync(a, a));
        Assert.Equal(0, await FollowerCountAsync(a));
    }

    private Task<FollowOutcome> FollowAsync(Guid follower, Guid following) =>
        _services.GetRequiredService<IFollowUser>().ExecuteAsync(follower, following, CancellationToken.None);

    private async Task<InstagramDbContext> DbAsync() =>
        await _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>().CreateDbContextAsync();

    private async Task<Guid> SeedUserAsync()
    {
        await using var db = await DbAsync();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<long> FollowerCountAsync(Guid userId)
    {
        await using var db = await DbAsync();
        return await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FollowerCount).SingleAsync();
    }

    private async Task<bool> EdgeExistsAsync(Guid follower, Guid following)
    {
        await using var db = await DbAsync();
        return await db.UserFollows.AnyAsync(f => f.FollowerId == follower && f.FollowingId == following);
    }

    private async Task<List<OutboxMessage>> OutboxForAsync(Guid followingId)
    {
        var needle = followingId.ToString();
        await using var db = await DbAsync();
        return await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type == OutboxMessageTypes.FollowChanged && m.Payload.Contains(needle))
            .ToListAsync();
    }
}
