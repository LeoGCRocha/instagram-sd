using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>
/// <c>SMEMBERS famousFollowing:{userId}</c> with the TTL refreshed in the same round trip. A set without the "built"
/// sentinel is not trusted: it is rebuilt from Postgres (Redis lost the data, or the user is new) and the rebuilt list
/// is returned. Rebuild protocol, same shape as the feed: short single-flight lock, sentinel first (creates the set,
/// so guarded adds from concurrent follow events land), then the Postgres read, then the adds. A caller that loses the
/// lock reads Postgres and writes nothing.
/// </summary>
public sealed class RedisFamousFollowingReader(IConnectionMultiplexer redis, IFamousFollowedReader followed) : IFamousFollowingReader
{
    public async Task<IReadOnlyList<Guid>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var key = RedisKeys.FamousFollowing(userId);
        var batch = redis.GetDatabase().CreateBatch();
        var members = batch.SetMembersAsync(key);
        var refreshed = batch.KeyExpireAsync(key, RedisKeys.FamousFollowingTtl); // no-op on a missing key
        batch.Execute();
        await Task.WhenAll(members, refreshed).WaitAsync(cancellationToken);

        var values = members.Result;
        if (values.Any(m => m == RedisKeys.FamousFollowingSentinel))
        {
            return Parse(values);
        }

        return await RebuildAsync(userId, cancellationToken);
    }

    private async Task<IReadOnlyList<Guid>> RebuildAsync(Guid userId, CancellationToken cancellationToken)
    {
        var db = redis.GetDatabase();

        if (!await db.StringSetAsync(RedisKeys.FamousFollowingRebuildLock(userId), "1", RedisKeys.FamousFollowingRebuildLockTtl, When.NotExists))
        {
            return await followed.GetAsync(userId, FeedLimits.MaxFamousFollowing, cancellationToken);
        }

        var key = RedisKeys.FamousFollowing(userId);
        try
        {
            await db.SetAddAsync(key, RedisKeys.FamousFollowingSentinel);
            await db.KeyExpireAsync(key, RedisKeys.FamousFollowingTtl);

            var accounts = await followed.GetAsync(userId, FeedLimits.MaxFamousFollowing, cancellationToken);
            if (accounts.Count > 0)
            {
                await db.SetAddAsync(key, [.. accounts.Select(a => (RedisValue)a.ToString())]);
            }

            return accounts;
        }
        catch
        {
            await db.KeyDeleteAsync(key, CommandFlags.FireAndForget); // never leave a half-built set that looks built
            throw;
        }
    }

    private static List<Guid> Parse(RedisValue[] members)
    {
        var ids = new List<Guid>(members.Length);
        foreach (var member in members)
        {
            if (Guid.TryParse(member.ToString(), out var id)) // skips the sentinel and anything malformed
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
