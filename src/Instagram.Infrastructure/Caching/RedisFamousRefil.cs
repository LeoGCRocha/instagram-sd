using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Domain;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public class RedisFamousRefil(IConnectionMultiplexer redis, IAccountPhotoReader photos) : IFamousFeedRefil
{
    public async Task<bool> RefilFeedAsync(Guid accountId, CancellationToken cts)
    {
        var db = redis.GetDatabase();

        if (!await db.StringSetAsync(RedisKeys.FamousPostsRebuildLock(accountId), "1", RedisKeys.FamousPostsRebuildLockTtl,
                When.NotExists))
            return false;

        var key = RedisKeys.FamousPosts(accountId);

        if (await db.KeyExistsAsync(key))
            return false;

        try
        {
            await db.SortedSetAddAsync(key, RedisKeys.FeedRebuildSentinel, 0);
            await db.KeyExpireAsync(key, RedisKeys.FamousPostsTtl);

            var entries =
                await photos.GetNewestAsync(accountId, RedisKeys.FamousPostsMaxLength, cancellationToken: cts);

            if (entries.Count > 0)
                await db.SortedSetAddAsync(key,
                    [.. entries.Select(e => new SortedSetEntry(e.PhotoId.ToString(), e.Score))]);
            else
                // Removing the sentinel would leave no members, and Redis drops an empty key: every read would refill.
                await db.SortedSetAddAsync(key, RedisKeys.EmptyWindowMember, 0);

            await db.SortedSetRemoveAsync(key, RedisKeys.FeedRebuildSentinel);
            return true;
        }
        catch
        {
            await db.KeyDeleteAsync(key, CommandFlags.FireAndForget);
            throw;
        }
    }
}
