using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.Domain;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public sealed class RedisFeedWindows(IConnectionMultiplexer redis) : IFeedWindows
{
    public async Task<int> AddToFeedsAsync(
        IReadOnlyCollection<Guid> userIds, PhotoUploaded photo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(photo);

        if (userIds.Count == 0)
        {
            return 0;
        }

        var arguments = ArgumentsOf(photo, RedisKeys.FeedMaxLength);
        var batch = redis.GetDatabase().CreateBatch();

        // Batch processing for Redis, create the commands and then send all of them, similar to Mongo's BulkWrite
        // It's NOT ATOMIC, the same way as Mongo Db. The main difference is that there is no "ordered" in Redis
        // never stops until reach the last command.
        var pending = userIds
            .Select(userId => batch.ScriptEvaluateRespAsync(
                LuaScripts.AddIfWindowExists, new RedisKey[] { RedisKeys.Feed(userId) }, arguments))
            .ToArray();
        batch.Execute(); // sends every command together: one round trip for the whole batch

        var written = 0;
        try
        {
            await Task.WhenAll(pending).WaitAsync(cancellationToken);
            written = pending.Count(task => !task.Result.IsNull);
        }
        finally
        {
            foreach (var task in pending.Where(task => task.IsCompletedSuccessfully))
            {
                task.Result.Dispose(); // results are leased buffers
            }
        }

        return written;
    }

    public async Task<bool> AddToFamousWindowAsync(Guid accountId, PhotoUploaded photo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);

        using var result = await redis.GetDatabase()
            .ScriptEvaluateRespAsync(
                LuaScripts.AddIfWindowExists,
                new RedisKey[] { RedisKeys.FamousPosts(accountId) },
                ArgumentsOf(photo, RedisKeys.FamousPostsMaxLength))
            .WaitAsync(cancellationToken);

        return !result.IsNull;
    }

    private static RedisValue[] ArgumentsOf(PhotoUploaded photo, int maxLength) =>
        [FeedOrdering.ScoreOf(photo.CreatedAt), photo.PhotoId.ToString(), maxLength];
}
