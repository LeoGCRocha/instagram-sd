using Instagram.Application;
using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Feeds;

public sealed class FanOutToFollowersTests : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private readonly IFanOutToFollowers _fanOut;
    private readonly IDatabase _redis;

    public FanOutToFollowersTests(PostgresFixture postgres, RedisFixture redis)
    {
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddRedis(redis.ConnectionString)
            .AddFeedFanOut()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
        _fanOut = _services.GetRequiredService<IFanOutToFollowers>();
        _redis = _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Writes_only_the_active_feeds_across_several_pages()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 2_500);
        var active = seeded.FollowerIds.Where((_, i) => i % 10 == 0).ToList();
        foreach (var follower in active)
        {
            await ActivateFeedAsync(follower);
        }

        var photo = NewPhoto(seeded.AccountId);

        var result = await _fanOut.ExecuteAsync(photo, CancellationToken.None);

        Assert.Equal(new FanOutResult(Followers: 2_500, FeedsWritten: 250), result);
        foreach (var follower in active)
        {
            Assert.Contains(photo.PhotoId.ToString(), await MembersAsync(follower));
        }

        foreach (var inactive in seeded.FollowerIds.Except(active).Take(50))
        {
            Assert.False(await _redis.KeyExistsAsync(RedisKeys.Feed(inactive)));
        }
    }

    [Fact]
    public async Task A_follower_count_that_is_an_exact_multiple_of_the_page_size_terminates()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, FanOutToFollowers.PageSize * 2);

        var result = await _fanOut.ExecuteAsync(NewPhoto(seeded.AccountId), CancellationToken.None);

        Assert.Equal(new FanOutResult(Followers: FanOutToFollowers.PageSize * 2, FeedsWritten: 0), result);
    }

    [Fact]
    public async Task Running_the_same_fan_out_twice_changes_nothing()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 30);
        var active = seeded.FollowerIds.Take(10).ToList();
        foreach (var follower in active)
        {
            await ActivateFeedAsync(follower);
        }

        var photo = NewPhoto(seeded.AccountId);
        await _fanOut.ExecuteAsync(photo, CancellationToken.None);
        var second = await _fanOut.ExecuteAsync(photo, CancellationToken.None);

        Assert.Equal(10, second.FeedsWritten);
        foreach (var follower in active)
        {
            Assert.Equal(2, await _redis.SortedSetLengthAsync(RedisKeys.Feed(follower))); // the seed and the photo, once
        }
    }

    [Fact]
    public async Task An_account_with_no_followers_does_nothing()
    {
        var loner = await FollowGraph.AddUserAsync(_contexts);

        var result = await _fanOut.ExecuteAsync(NewPhoto(loner.Id), CancellationToken.None);

        Assert.Equal(new FanOutResult(0, 0), result);
    }

    [Fact]
    public async Task The_owner_and_people_who_do_not_follow_are_left_alone()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 3);
        var stranger = await FollowGraph.AddUserAsync(_contexts);
        await ActivateFeedAsync(seeded.AccountId);
        await ActivateFeedAsync(stranger.Id);

        await _fanOut.ExecuteAsync(NewPhoto(seeded.AccountId), CancellationToken.None);

        Assert.Equal(1, await _redis.SortedSetLengthAsync(RedisKeys.Feed(seeded.AccountId))); // only its seed
        Assert.Equal(1, await _redis.SortedSetLengthAsync(RedisKeys.Feed(stranger.Id)));
    }

    private static PhotoUploaded NewPhoto(Guid ownerId) =>
        new(Guid.CreateVersion7(), ownerId, new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

    private async Task ActivateFeedAsync(Guid userId) => await _redis.SortedSetAddAsync(RedisKeys.Feed(userId), "seed", 0);

    private async Task<string[]> MembersAsync(Guid userId) =>
        (await _redis.SortedSetRangeByRankAsync(RedisKeys.Feed(userId))).Select(v => (string)v!).ToArray();
}
