using Instagram.Application.Feeds;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>OWNER IMPLEMENTS: <c>SMEMBERS famousFollowing:{userId}</c>, parsed to Guids (skip malformed members).</summary>
public sealed class RedisFamousFollowingReader(IConnectionMultiplexer redis) : IFamousFollowingReader
{
    public async Task<IReadOnlyList<Guid>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        // SMembers is O(N)
        var database = redis.GetDatabase();

        RedisValue[] members = await database.SetMembersAsync(RedisKeys.FamousFollowing(userId));

        return
        [
            .. members
                .Select(member => Guid.Parse(member.ToString()))
        ];
    }
}
