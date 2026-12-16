using Instagram.Application.Follows;
using Instagram.Domain;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFeedFollowEffects(IConnectionMultiplexer redis) : IFeedFollowEffects
{
    // Same guard as RedisFeedWindows: never create a window. ARGV = maxLength, then (score, member) pairs.
    private const string MergeIfWindowExists = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return false end
        for i = 2, #ARGV, 2 do
            redis.call('ZADD', KEYS[1], ARGV[i], ARGV[i + 1])
        end
        redis.call('ZREMRANGEBYRANK', KEYS[1], 0, -(tonumber(ARGV[1]) + 1))
        return 1
        """;

    public async Task<bool> MergeIntoFeedAsync(
        Guid userId, IReadOnlyCollection<FeedEntry> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return false;
        }

        var arguments = new List<RedisValue>(1 + (entries.Count * 2)) { RedisKeys.FeedMaxLength };
        foreach (var entry in entries)
        {
            arguments.Add(entry.Score);
            arguments.Add(entry.PhotoId.ToString());
        }

        using var result = await redis.GetDatabase()
            .ScriptEvaluateRespAsync(MergeIfWindowExists, new RedisKey[] { RedisKeys.Feed(userId) }, arguments.ToArray())
            .WaitAsync(cancellationToken);

        return !result.IsNull;
    }

    public async Task DeleteFeedAsync(Guid userId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().KeyDeleteAsync(RedisKeys.Feed(userId)).WaitAsync(cancellationToken);

    public async Task DeleteFeedsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return;
        }

        var batch = redis.GetDatabase().CreateBatch();
        var pending = userIds.Select(userId => batch.KeyDeleteAsync(RedisKeys.Feed(userId))).ToArray();
        batch.Execute(); // one round trip for the whole page
        await Task.WhenAll(pending).WaitAsync(cancellationToken);
    }

    public async Task ClearEmptyMarkerAsync(Guid userId, CancellationToken cancellationToken) =>
        await redis.GetDatabase().KeyDeleteAsync(RedisKeys.FeedEmpty(userId)).WaitAsync(cancellationToken);
}
