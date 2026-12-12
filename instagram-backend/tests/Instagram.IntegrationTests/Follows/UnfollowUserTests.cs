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

/// <summary>docs/flows/02-unfollow.md against real Postgres: edge, count and outbox row move together or not at all.</summary>
public sealed class UnfollowUserTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;

    public UnfollowUserTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddFollows()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Unfollow_deletes_the_edge_decrements_the_count_and_records_one_event()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());
        await FollowAsync(a, b);

        var outcome = await UnfollowAsync(a, b);

        Assert.Equal(UnfollowOutcome.Unfollowed, outcome);
        Assert.False(await EdgeExistsAsync(a, b));
        Assert.Equal(0, await FollowerCountAsync(b));
        var message = Assert.Single(await UnfollowEventsForAsync(b));
        var payload = JsonSerializer.Deserialize(message.Payload, FollowChangedJsonContext.Default.FollowChanged)!;
        Assert.Equal((a, b), (payload.FollowerId, payload.FollowingId));
    }

    [Fact]
    public async Task Unfollow_without_an_edge_reports_not_following_and_writes_nothing()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());

        Assert.Equal(UnfollowOutcome.NotFollowing, await UnfollowAsync(a, b));
        Assert.Equal(0, await FollowerCountAsync(b)); // never below zero
        Assert.Empty(await UnfollowEventsForAsync(b));
    }

    [Fact]
    public async Task Repeated_unfollow_counts_once()
    {
        var (a, b, c) = (await SeedUserAsync(), await SeedUserAsync(), await SeedUserAsync());
        await FollowAsync(a, b);
        await FollowAsync(c, b);

        await UnfollowAsync(a, b);
        Assert.Equal(UnfollowOutcome.NotFollowing, await UnfollowAsync(a, b));

        Assert.Equal(1, await FollowerCountAsync(b));
        Assert.Single(await UnfollowEventsForAsync(b));
    }

    [Fact]
    public async Task Concurrent_identical_unfollows_count_once()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());
        await FollowAsync(a, b);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => UnfollowAsync(a, b)));

        Assert.Single(outcomes, o => o == UnfollowOutcome.Unfollowed);
        Assert.Equal(0, await FollowerCountAsync(b));
        Assert.Single(await UnfollowEventsForAsync(b));
    }

    [Fact]
    public async Task Unknown_account_is_not_following_and_nothing_is_written()
    {
        var a = await SeedUserAsync();
        var ghost = Guid.CreateVersion7();

        Assert.Equal(UnfollowOutcome.NotFollowing, await UnfollowAsync(a, ghost));
        Assert.Empty(await UnfollowEventsForAsync(ghost));
    }

    [Fact]
    public async Task Self_unfollow_is_rejected_before_any_write()
    {
        var a = await SeedUserAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => UnfollowAsync(a, a));
    }

    private Task<FollowOutcome> FollowAsync(Guid follower, Guid following) =>
        _services.GetRequiredService<IFollowUser>().ExecuteAsync(follower, following, CancellationToken.None);

    private Task<UnfollowOutcome> UnfollowAsync(Guid follower, Guid following) =>
        _services.GetRequiredService<IUnfollowUser>().ExecuteAsync(follower, following, CancellationToken.None);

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

    private async Task<List<OutboxMessage>> UnfollowEventsForAsync(Guid followingId)
    {
        var needle = followingId.ToString();
        await using var db = await DbAsync();
        var rows = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type == OutboxMessageTypes.FollowChanged && m.Payload.Contains(needle))
            .ToListAsync();
        return rows
            .Where(m => JsonSerializer.Deserialize(m.Payload, FollowChangedJsonContext.Default.FollowChanged)!.Kind
                        == FollowChangeKind.Unfollow)
            .ToList();
    }
}
