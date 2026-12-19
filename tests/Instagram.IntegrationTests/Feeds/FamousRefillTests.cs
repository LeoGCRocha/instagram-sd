using Instagram.Application.Feeds;
using Instagram.Infrastructure.Caching;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Feeds;

public sealed class FamousRefillTests(PostgresFixture postgres, RedisFixture redis)
    : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncDisposable
{
    private readonly FeedScenario _s = new(postgres, redis);

    private IFamousFeedRefil Refill => _s.Services.GetRequiredService<IFamousFeedRefil>();

    public ValueTask DisposeAsync() => _s.DisposeAsync();

    [Fact]
    public async Task Concurrent_callers_refill_the_window_once()
    {
        var account = await _s.UserAsync();
        var photo = await _s.UploadedPhotoAsync(account, 1);

        var results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Refill.RefilFeedAsync(account.Id, default)));

        Assert.Single(results, refilled => refilled);
        var members = await _s.Redis.SortedSetRangeByRankAsync(RedisKeys.FamousPosts(account.Id));
        Assert.Equal(photo.Id.ToString(), Assert.Single(members).ToString());
        Assert.NotNull(await _s.Redis.KeyTimeToLiveAsync(RedisKeys.FamousPosts(account.Id)));
    }

    [Fact]
    public async Task An_account_without_photos_keeps_a_placeholder_window()
    {
        var account = await _s.UserAsync();

        Assert.True(await Refill.RefilFeedAsync(account.Id, default));

        var members = await _s.Redis.SortedSetRangeByRankAsync(RedisKeys.FamousPosts(account.Id));
        Assert.Equal(RedisKeys.EmptyWindowMember, Assert.Single(members).ToString());
    }

    [Fact]
    public async Task A_feed_read_refills_a_cold_famous_window()
    {
        var reader = await _s.UserAsync();
        var account = await _s.UserAsync();
        await _s.FollowAsync(reader, account);
        var photo = await _s.UploadedPhotoAsync(account, 1);
        await _s.Redis.SetAddAsync(RedisKeys.FamousFollowing(reader.Id),
            [RedisKeys.FamousFollowingSentinel, account.Id.ToString()]);

        var page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default);

        Assert.Equal(photo.Id, Assert.Single(page.Items).PhotoId);
        Assert.True(await _s.Redis.KeyExistsAsync(RedisKeys.FamousPosts(account.Id)));
    }

    [Fact]
    public async Task A_window_still_being_refilled_reads_as_missing()
    {
        var accountId = Guid.CreateVersion7();
        await _s.Redis.SortedSetAddAsync(RedisKeys.FamousPosts(accountId), RedisKeys.FeedRebuildSentinel, 0);

        var windows = await _s.Services.GetRequiredService<IFeedWindowReader>()
            .ReadFamousWindowsAsync([accountId], null, 10, default);

        Assert.False(Assert.Single(windows).Exists);
    }
}
