using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFamousFollowingWriter(IConnectionMultiplexer redis) : IFamousFollowingWriter
{
    public async Task AddAsync(Guid userId, Guid accountId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().SetAddAsync(RedisKeys.FamousFollowing(userId), accountId.ToString()).WaitAsync(cancellationToken);

    public async Task RemoveAsync(Guid userId, Guid accountId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().SetRemoveAsync(RedisKeys.FamousFollowing(userId), accountId.ToString()).WaitAsync(cancellationToken);
}
