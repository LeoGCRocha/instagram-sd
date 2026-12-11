using Instagram.Application.Feeds;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>
/// OWNER IMPLEMENTS the rebuild protocol described on <see cref="IFeedRebuilder"/>. A photo committed before the
/// Postgres read is in the query; one committed after it fires an event whose guarded write finds the key already
/// there. That is why the sentinel creates the key BEFORE the read, and why the read must hit the primary.
/// </summary>
public sealed class RedisFeedRebuilder(IConnectionMultiplexer redis, IFeedPhotoReader photos) : IFeedRebuilder
{
    public async Task<bool> RebuildAsync(Guid userId, CancellationToken cancellationToken)
    {
        var db = redis.GetDatabase();

        // Distributed locking
        if (!await db.StringSetAsync(RedisKeys.FeedRebuildLock(userId), "1", RedisKeys.FeedRebuildLockTtl, When.NotExists))
            return false;

        var feed = RedisKeys.Feed(userId);
        try
        {
            // Create feed in Redis to avoid a racing condition with the FAN-OUT
            await db.SortedSetAddAsync(feed, RedisKeys.FeedRebuildSentinel, 0);
            await db.KeyExpireAsync(feed, RedisKeys.FeedTtl);

            var entries = await photos.GetPageAsync(userId, null, RedisKeys.FeedMaxLength, cancellationToken);

            if (entries.Count > 0)
                await db.SortedSetAddAsync(feed,
                    [.. entries.Select(e => new SortedSetEntry(e.PhotoId.ToString(), e.Score))]);

            await db.SortedSetRemoveAsync(feed, RedisKeys.FeedRebuildSentinel);

            if (entries.Count == 0)
                await db.StringSetAsync(RedisKeys.FeedEmpty(userId), "1", RedisKeys.FeedEmptyMarkerTtl);

            return true;
        }
        catch
        {
            await db.KeyDeleteAsync(feed, CommandFlags.FireAndForget);
            throw;
        }

    }
}
