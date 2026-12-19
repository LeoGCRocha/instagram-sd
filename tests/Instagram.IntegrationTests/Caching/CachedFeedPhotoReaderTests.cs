using Instagram.Application.Feeds;
using Instagram.Domain;
using Instagram.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Caching;

public sealed class CachedFeedPhotoReaderTests : IClassFixture<RedisFixture>, IAsyncDisposable
{
    private readonly ConnectionMultiplexer _redis;
    private readonly FakePhotos _inner = new();
    private readonly CachedFeedPhotoReader _reader;

    public CachedFeedPhotoReaderTests(RedisFixture fixture)
    {
        _redis = ConnectionMultiplexer.Connect(fixture.ConnectionString);
        _reader = new CachedFeedPhotoReader(_inner, _redis, NullLogger<CachedFeedPhotoReader>.Instance);
    }

    public async ValueTask DisposeAsync() => await _redis.DisposeAsync();

    [Fact]
    public async Task Second_read_is_served_from_redis_without_touching_the_inner_reader()
    {
        var photo = _inner.Add();

        var first = await _reader.GetItemsAsync([photo.PhotoId], default);
        await WaitForCacheAsync(photo.PhotoId);
        var second = await _reader.GetItemsAsync([photo.PhotoId], default);

        Assert.Equal(photo, Assert.Single(first));
        Assert.Equal(photo, Assert.Single(second));
        Assert.Equal(1, _inner.Calls);
    }

    [Fact]
    public async Task Only_the_misses_go_to_the_inner_reader()
    {
        var cached = _inner.Add();
        var fresh = _inner.Add();
        await _reader.GetItemsAsync([cached.PhotoId], default);
        await WaitForCacheAsync(cached.PhotoId);
        _inner.RequestedIds.Clear();

        var items = await _reader.GetItemsAsync([cached.PhotoId, fresh.PhotoId], default);

        Assert.Equal(2, items.Count);
        Assert.Equal([fresh.PhotoId], _inner.RequestedIds);
    }

    [Fact]
    public async Task Unknown_photos_are_skipped_and_not_cached()
    {
        var unknown = Guid.CreateVersion7();

        var items = await _reader.GetItemsAsync([unknown], default);

        Assert.Empty(items);
        Assert.False(await _redis.GetDatabase().KeyExistsAsync(RedisKeys.Photo(unknown)));
    }

    [Fact]
    public async Task A_corrupt_cache_entry_is_treated_as_a_miss_and_repaired()
    {
        var photo = _inner.Add();
        await _redis.GetDatabase().StringSetAsync(RedisKeys.Photo(photo.PhotoId), "not json");

        var items = await _reader.GetItemsAsync([photo.PhotoId], default);

        Assert.Equal(photo, Assert.Single(items));
    }

    private async Task WaitForCacheAsync(Guid id)
    {
        for (var i = 0; i < 50 && !await _redis.GetDatabase().KeyExistsAsync(RedisKeys.Photo(id)); i++)
        {
            await Task.Delay(20); // the write-back is fire-and-forget
        }
    }

    private sealed class FakePhotos : IFeedPhotoReader
    {
        private readonly Dictionary<Guid, FeedItem> _all = [];
        public int Calls { get; private set; }
        public List<Guid> RequestedIds { get; } = [];

        public FeedItem Add()
        {
            var item = new FeedItem(Guid.CreateVersion7(), Guid.CreateVersion7(), "t", null, DateTimeOffset.UnixEpoch.AddDays(1));
            _all[item.PhotoId] = item;
            return item;
        }

        public Task<IReadOnlyList<FeedItem>> GetItemsAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken)
        {
            Calls++;
            RequestedIds.AddRange(photoIds);
            return Task.FromResult<IReadOnlyList<FeedItem>>([.. photoIds.Where(_all.ContainsKey).Select(id => _all[id])]);
        }

        public Task<IReadOnlyList<FeedEntry>> GetPageAsync(Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
