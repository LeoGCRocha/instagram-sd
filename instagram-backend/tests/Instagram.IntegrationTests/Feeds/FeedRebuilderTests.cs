using Instagram.Application.Feeds;
using Instagram.Infrastructure.Caching;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Feeds;

/// <summary>Written first (red): the rebuild protocol from TODO step 2.</summary>
public sealed class FeedRebuilderTests : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncDisposable
{
    private readonly FeedScenario _s;

    public FeedRebuilderTests(PostgresFixture postgres, RedisFixture redis) => _s = new FeedScenario(postgres, redis);

    public ValueTask DisposeAsync() => _s.DisposeAsync();

    [Fact]
    public async Task Rebuild_fills_the_window_and_leaves_no_sentinel()
    {
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        var photo = await _s.UploadedPhotoAsync(author, minutesAgo: 1);

        Assert.True(await _s.Rebuilder.RebuildAsync(reader.Id, default));

        var members = (await _s.Redis.SortedSetRangeByRankAsync(RedisKeys.Feed(reader.Id))).Select(m => m.ToString());
        Assert.Equal([photo.Id.ToString()], members);
    }

    [Fact]
    public async Task Concurrent_rebuilds_take_the_lock_once()
    {
        var reader = await _s.UserAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _s.Rebuilder.RebuildAsync(reader.Id, default)));

        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public async Task A_photo_confirmed_after_the_key_exists_is_not_lost()
    {
        // The race: the sentinel creates the key first, so a fan-out write landing mid-rebuild is accepted by the guard.
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        await _s.UploadedPhotoAsync(author, minutesAgo: 10); // an empty rebuild leaves no key (a ZSET cannot be empty)
        await _s.Rebuilder.RebuildAsync(reader.Id, default);
        var late = await _s.UploadedPhotoAsync(author, minutesAgo: 0);

        var written = await _s.Services.GetRequiredService<IFeedWindows>()
            .AddToFeedsAsync([reader.Id], FeedScenario.Event(late), default);

        Assert.Equal(1, written);
    }
}
