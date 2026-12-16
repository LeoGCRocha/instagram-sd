using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFamousFlagWriter(IConnectionMultiplexer redis) : IFamousFlagWriter
{
    public async Task MarkFamousAsync(Guid accountId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().StringSetAsync(RedisKeys.FamousFlag(accountId), "1", RedisKeys.FamousFlagTtl).WaitAsync(cancellationToken);

    public async Task MarkNormalAsync(Guid accountId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().StringSetAsync(RedisKeys.FamousFlag(accountId), "0", RedisKeys.FamousFlagTtl).WaitAsync(cancellationToken);
}
