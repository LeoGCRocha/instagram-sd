using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>
/// Cache-aside over the Postgres flag (<c>famousFlag:{id}</c> = "1"/"0", 1 day TTL). The flag is a safety net, not the
/// truth: the became-famous flow (04) overwrites it when it flips, so a stale "0" lasts only until that flow ends.
/// A Redis failure degrades to Postgres.
/// </summary>
public sealed class CachedFamousAccountReader(IFamousAccountReader inner, IConnectionMultiplexer redis) : IFamousAccountReader
{
    public async Task<bool> IsFamousAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var key = RedisKeys.FamousFlag(accountId);
        var database = redis.GetDatabase();

        try
        {
            var cached = await database.StringGetAsync(key).WaitAsync(cancellationToken);
            if (cached.HasValue)
            {
                return cached == "1";
            }
        }
        catch (RedisException)
        {
            return await inner.IsFamousAsync(accountId, cancellationToken);
        }

        var famous = await inner.IsFamousAsync(accountId, cancellationToken);
        try
        {
            await database.StringSetAsync(key, famous ? "1" : "0", RedisKeys.FamousFlagTtl).WaitAsync(cancellationToken);
        }
        catch (RedisException)
        {
            // cache write is best effort
        }

        return famous;
    }
}
