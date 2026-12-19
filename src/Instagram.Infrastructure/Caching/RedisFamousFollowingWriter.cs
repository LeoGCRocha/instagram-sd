using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFamousFollowingWriter(IConnectionMultiplexer redis) : IFamousFollowingWriter
{
    public async Task<bool> AddAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
    {
        using var result = await redis.GetDatabase()
            .ScriptEvaluateRespAsync(
                LuaScripts.AddIfSetExists, new RedisKey[] { RedisKeys.FamousFollowing(userId) }, new RedisValue[] { accountId.ToString(), FeedLimits.MaxFamousFollowing })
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
                LuaScripts.AddIfSetExists, new RedisKey[] { RedisKeys.FamousFollowing(userId) }, arguments))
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
