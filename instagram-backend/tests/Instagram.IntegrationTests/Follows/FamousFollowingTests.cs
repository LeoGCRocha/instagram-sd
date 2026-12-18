using Instagram.Application;
using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Domain;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Feeds;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Follows;

/// <summary>docs/flows/04 and the per-user rebuild of famousFollowing, against real Postgres and Redis.</summary>
public sealed class FamousFollowingTests : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private readonly IDatabase _redis;

    public FamousFollowingTests(PostgresFixture postgres, RedisFixture redis)
    {
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddRedis(redis.ConnectionString)
            .AddFamousBackfill()
            .AddFamousRevert()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
        _redis = _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    // ---- backfill (flow 04) ----

    [Fact]
    public async Task Backfill_walks_every_page_and_writes_only_sets_that_are_built()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 2_500);
        var built = graph.FollowerIds.Where((_, i) => i % 5 == 0).ToList();
        foreach (var follower in built)
        {
            await _redis.SetAddAsync(RedisKeys.FamousFollowing(follower), RedisKeys.FamousFollowingSentinel);
        }

        var pages = 0;
        var written = 0;
        BecameFamous? message = new(graph.AccountId);
        while (message is not null)
        {
            var result = await Backfill.ExecuteAsync(message, CancellationToken.None);
            written += result.SetsWritten;
            message = result.Next;
            pages++;
        }

        Assert.Equal(3, pages); // 1000 + 1000 + 500
        Assert.Equal(built.Count, written);
        foreach (var follower in built)
        {
            Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(follower), graph.AccountId.ToString()));
        }

        // A set that was not built is never created by a write: it rebuilds from Postgres on read instead.
        foreach (var follower in graph.FollowerIds.Except(built).Take(50))
        {
            Assert.False(await _redis.KeyExistsAsync(RedisKeys.FamousFollowing(follower)));
        }
    }

    [Fact]
    public async Task Backfill_sets_the_famous_flag_on_the_first_page_before_reading_followers()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 3);

        await Backfill.ExecuteAsync(new BecameFamous(graph.AccountId), CancellationToken.None);

        Assert.Equal("1", await _redis.StringGetAsync(RedisKeys.FamousFlag(graph.AccountId)));
    }

    [Fact]
    public async Task A_replayed_page_changes_nothing()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 10);
        var follower = graph.FollowerIds[0];
        await _redis.SetAddAsync(RedisKeys.FamousFollowing(follower), RedisKeys.FamousFollowingSentinel);

        var first = await Backfill.ExecuteAsync(new BecameFamous(graph.AccountId), CancellationToken.None);
        var again = await Backfill.ExecuteAsync(new BecameFamous(graph.AccountId), CancellationToken.None);

        Assert.Equal(first, again);
        Assert.Equal(2, await _redis.SetLengthAsync(RedisKeys.FamousFollowing(follower))); // sentinel + the account
    }

    [Fact]
    public async Task The_first_backfill_page_builds_the_famous_window()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 3);

        await Backfill.ExecuteAsync(new BecameFamous(graph.AccountId), CancellationToken.None);

        Assert.True(await _redis.KeyExistsAsync(RedisKeys.FamousPosts(graph.AccountId)));
    }

    // ---- return to normal (flow 05) ----

    [Fact]
    public async Task One_revert_message_walks_every_page_removing_the_account_and_dropping_the_feeds()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 2_500);
        foreach (var follower in graph.FollowerIds.Take(300))
        {
            await _redis.SetAddAsync(RedisKeys.FamousFollowing(follower),
                [RedisKeys.FamousFollowingSentinel, graph.AccountId.ToString()]);
            await _redis.SortedSetAddAsync(RedisKeys.Feed(follower), Guid.CreateVersion7().ToString(), 1);
        }

        var result = await Revert.ExecuteAsync(new BecameNormal(graph.AccountId), CancellationToken.None);

        Assert.Equal(2_500, result.Followers); // three pages: 1000 + 1000 + 500
        Assert.False(result.Stopped);
        foreach (var follower in graph.FollowerIds.Take(300))
        {
            Assert.False(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(follower), graph.AccountId.ToString()));
            Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(follower), RedisKeys.FamousFollowingSentinel)); // still built
            Assert.False(await _redis.KeyExistsAsync(RedisKeys.Feed(follower))); // rebuilds on the next read
        }

        Assert.Equal("0", await _redis.StringGetAsync(RedisKeys.FamousFlag(graph.AccountId)));
    }

    [Fact]
    public async Task Revert_stops_without_writing_when_the_account_is_famous_again()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 5);
        await MarkFamousAsync(graph.AccountId);
        var follower = graph.FollowerIds[0];
        await _redis.SetAddAsync(RedisKeys.FamousFollowing(follower),
            [RedisKeys.FamousFollowingSentinel, graph.AccountId.ToString()]);

        var result = await Revert.ExecuteAsync(new BecameNormal(graph.AccountId), CancellationToken.None);

        Assert.True(result.Stopped);
        Assert.Equal(0, result.Followers);
        Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(follower), graph.AccountId.ToString()));
        Assert.False(await _redis.KeyExistsAsync(RedisKeys.FamousFlag(graph.AccountId)));
    }

    [Fact]
    public async Task A_replayed_revert_page_changes_nothing()
    {
        var graph = await FollowGraph.SeedAsync(_contexts, 10);

        var first = await Revert.ExecuteAsync(new BecameNormal(graph.AccountId), CancellationToken.None);
        var again = await Revert.ExecuteAsync(new BecameNormal(graph.AccountId), CancellationToken.None);

        Assert.Equal(first, again);
    }

    // ---- guarded writer ----

    [Fact]
    public async Task Add_never_creates_a_set_but_Remove_works_on_a_built_one()
    {
        var writer = _services.GetRequiredService<IFamousFollowingWriter>();
        var (user, account) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        Assert.False(await writer.AddAsync(user, account, CancellationToken.None));
        Assert.False(await _redis.KeyExistsAsync(RedisKeys.FamousFollowing(user)));

        await _redis.SetAddAsync(RedisKeys.FamousFollowing(user), RedisKeys.FamousFollowingSentinel);
        Assert.True(await writer.AddAsync(user, account, CancellationToken.None));
        await writer.RemoveAsync(user, account, CancellationToken.None);

        Assert.False(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(user), account.ToString()));
    }

    [Fact]
    public async Task A_full_set_refuses_new_accounts_but_still_accepts_known_ones_and_frees_room_on_remove()
    {
        var writer = _services.GetRequiredService<IFamousFollowingWriter>();
        var user = Guid.CreateVersion7();
        var key = RedisKeys.FamousFollowing(user);
        await _redis.SetAddAsync(key, RedisKeys.FamousFollowingSentinel);
        var members = Enumerable.Range(0, FeedLimits.MaxFamousFollowing).Select(_ => Guid.CreateVersion7()).ToList();
        await _redis.SetAddAsync(key, [.. members.Select(m => (RedisValue)m.ToString())]);
        var extra = Guid.CreateVersion7();

        Assert.False(await writer.AddAsync(user, extra, CancellationToken.None)); // over the cap: skipped
        Assert.False(await _redis.SetContainsAsync(key, extra.ToString()));
        Assert.True(await writer.AddAsync(user, members[0], CancellationToken.None)); // already there: idempotent replay

        await writer.RemoveAsync(user, members[1], CancellationToken.None);

        Assert.True(await writer.AddAsync(user, extra, CancellationToken.None)); // room again
        Assert.Equal(FeedLimits.MaxFamousFollowing + 1, await _redis.SetLengthAsync(key)); // accounts + the sentinel
    }

    [Fact]
    public async Task The_batched_add_also_respects_the_cap()
    {
        var writer = _services.GetRequiredService<IFamousFollowingWriter>();
        var (full, roomy) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await _redis.SetAddAsync(RedisKeys.FamousFollowing(full), RedisKeys.FamousFollowingSentinel);
        await _redis.SetAddAsync(
            RedisKeys.FamousFollowing(full),
            [.. Enumerable.Range(0, FeedLimits.MaxFamousFollowing).Select(_ => (RedisValue)Guid.CreateVersion7().ToString())]);
        await _redis.SetAddAsync(RedisKeys.FamousFollowing(roomy), RedisKeys.FamousFollowingSentinel);
        var account = Guid.CreateVersion7();

        var written = await writer.AddToManyAsync([full, roomy], account, CancellationToken.None);

        Assert.Equal(1, written);
        Assert.False(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(full), account.ToString()));
        Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(roomy), account.ToString()));
    }

    // ---- per-user rebuild ----

    [Fact]
    public async Task A_missing_set_is_rebuilt_from_Postgres_with_only_the_famous_accounts_followed()
    {
        var reader = _services.GetRequiredService<IFamousFollowingReader>();
        var user = await FollowGraph.AddUserAsync(_contexts);
        var famous = await FollowGraph.AddUserAsync(_contexts);
        var normal = await FollowGraph.AddUserAsync(_contexts);
        await FollowAsync(user.Id, famous.Id);
        await FollowAsync(user.Id, normal.Id);
        await MarkFamousAsync(famous.Id);

        var accounts = await reader.GetAsync(user.Id, CancellationToken.None);

        Assert.Equal([famous.Id], accounts);
        Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(user.Id), RedisKeys.FamousFollowingSentinel));
        Assert.True(await _redis.KeyTimeToLiveAsync(RedisKeys.FamousFollowing(user.Id)) > TimeSpan.FromDays(6));
        Assert.Equal([famous.Id], await reader.GetAsync(user.Id, CancellationToken.None)); // now served from Redis
    }

    [Fact]
    public async Task A_user_who_follows_no_famous_account_still_gets_a_built_marker()
    {
        var reader = _services.GetRequiredService<IFamousFollowingReader>();
        var user = await FollowGraph.AddUserAsync(_contexts);

        Assert.Empty(await reader.GetAsync(user.Id, CancellationToken.None));

        Assert.True(await _redis.SetContainsAsync(RedisKeys.FamousFollowing(user.Id), RedisKeys.FamousFollowingSentinel));
    }

    [Fact]
    public async Task Losing_the_rebuild_lock_reads_Postgres_and_writes_nothing()
    {
        var reader = _services.GetRequiredService<IFamousFollowingReader>();
        var user = await FollowGraph.AddUserAsync(_contexts);
        var famous = await FollowGraph.AddUserAsync(_contexts);
        await FollowAsync(user.Id, famous.Id);
        await MarkFamousAsync(famous.Id);
        await _redis.StringSetAsync(RedisKeys.FamousFollowingRebuildLock(user.Id), "1", TimeSpan.FromSeconds(30));

        Assert.Equal([famous.Id], await reader.GetAsync(user.Id, CancellationToken.None));

        Assert.False(await _redis.KeyExistsAsync(RedisKeys.FamousFollowing(user.Id)));
    }

    [Fact]
    public async Task A_built_set_ignores_a_malformed_member()
    {
        var reader = _services.GetRequiredService<IFamousFollowingReader>();
        var (user, account) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await _redis.SetAddAsync(RedisKeys.FamousFollowing(user),
            [RedisKeys.FamousFollowingSentinel, account.ToString(), "not-a-guid"]);

        Assert.Equal([account], await reader.GetAsync(user, CancellationToken.None));
    }

    private IRevertFamousFollowing Revert => _services.GetRequiredService<IRevertFamousFollowing>();

    private IBackfillFamousFollowing Backfill => _services.GetRequiredService<IBackfillFamousFollowing>();

    private async Task FollowAsync(Guid follower, Guid following)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        db.UserFollows.Add(UserFollow.Create(follower, following, TimeProvider.System));
        await db.SaveChangesAsync();
    }

    private async Task MarkFamousAsync(Guid id)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE users SET is_famous = true WHERE id = {id}");
    }
}
