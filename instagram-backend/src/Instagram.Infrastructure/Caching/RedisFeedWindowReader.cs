using Instagram.Application.Feeds;
using Instagram.Domain;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>OWNER IMPLEMENTS. Keys come from <see cref="RedisKeys"/>; scores from <see cref="FeedOrdering"/>.</summary>
public sealed class RedisFeedWindowReader(IConnectionMultiplexer redis) : IFeedWindowReader
{
    public Task<FeedWindowPage> ReadFeedAsync(Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        // TODO(owner): one round trip: page (ZRANGEBYSCORE ... REV with exclusive upper bound + LIMIT, mind ties on
        // score: the cursor also carries the member), ZCARD for WindowIsFull, and EXPIRE FeedTtl (reads refresh).
        // Hide the rebuild sentinel from the result.
        _ = redis;
        throw new NotImplementedException();
    }

    public Task<IReadOnlyList<FeedWindowPage>> ReadFamousWindowsAsync(
        IReadOnlyList<Guid> accountIds, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        // TODO(owner): same page per account inside one IBatch; await all, one flush.
        throw new NotImplementedException();
    }
}
