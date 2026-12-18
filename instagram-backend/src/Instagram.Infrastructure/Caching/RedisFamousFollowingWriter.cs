using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFamousFollowingWriter(IConnectionMultiplexer redis) : IFamousFollowingWriter
{
    // Guarded like the feed windows: never create the set (see IFamousFollowingWriter). Never touches the TTL.
    // Capped: ARGV[2] is the most accounts a set may hold (plus the "built" sentinel). A new account past it is
    // skipped; one already in the set is accepted again, so a replayed event stays idempotent.
    private const string AddIfSetExists = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return false end
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 0 and redis.call('SCARD', KEYS[1]) > tonumber(ARGV[2]) then
            return false
        end
        redis.call('SADD', KEYS[1], ARGV[1])
        return 1
        """;

    public async Task<bool> AddAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
    {
        using var result = await redis.GetDatabase()
            .ScriptEvaluateRespAsync(
                AddIfSetExists, new RedisKey[] { RedisKeys.FamousFollowing(userId) }, new RedisValue[] { accountId.ToString(), FeedLimits.MaxFamousFollowing })
            .WaitAsync(cancellationToken);

        return !result.IsNull;
    }

    public async Task<int> AddToManyAsync(
        IReadOnlyCollection<Guid> userIds, Guid accountId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return 0;
        }

        RedisValue[] arguments = [accountId.ToString(), FeedLimits.MaxFamousFollowing];
        var batch = redis.GetDatabase().CreateBatch();
        var pending = userIds
            .Select(userId => batch.ScriptEvaluateRespAsync(
                AddIfSetExists, new RedisKey[] { RedisKeys.FamousFollowing(userId) }, arguments))
            .ToArray();
        batch.Execute(); // one round trip for the whole page

        try
        {
            await Task.WhenAll(pending).WaitAsync(cancellationToken);
            return pending.Count(task => !task.Result.IsNull);
        }
        finally
        {
            foreach (var task in pending.Where(task => task.IsCompletedSuccessfully))
            {
                task.Result.Dispose(); // leased buffers
            }
        }
    }

    public async Task RemoveFromManyAsync(
        IReadOnlyCollection<Guid> userIds, Guid accountId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return;
        }

        RedisValue member = accountId.ToString();
        var batch = redis.GetDatabase().CreateBatch();
        var pending = userIds.Select(userId => batch.SetRemoveAsync(RedisKeys.FamousFollowing(userId), member)).ToArray();
        batch.Execute(); // one round trip for the whole page
        await Task.WhenAll(pending).WaitAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid userId, Guid accountId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().SetRemoveAsync(RedisKeys.FamousFollowing(userId), accountId.ToString()).WaitAsync(cancellationToken);
}
