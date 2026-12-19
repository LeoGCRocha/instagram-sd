using System.Text.Json;
using Instagram.Application.Feeds;
using Instagram.Domain;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>
/// Cache-aside for photo bodies in front of the Postgres reader. Photo ids come from the feed windows; the bodies
/// (title, owner, ...) are read here: one pipelined round trip for the hits, one Postgres query for the misses,
/// then a fire-and-forget write-back. Redis is an optimization, never a dependency: if it fails, Postgres answers.
/// Reads are one GET per key in a batch (not MGET), so every command touches one key and nothing needs cluster hash tags.
/// Absent photos are not cached (no negative entries): a photo that is not yet Uploaded must not be remembered as missing.
/// </summary>
public sealed partial class CachedFeedPhotoReader(
    IFeedPhotoReader inner, IConnectionMultiplexer redis, ILogger<CachedFeedPhotoReader> logger) : IFeedPhotoReader
{
    public Task<IReadOnlyList<FeedEntry>> GetPageAsync(
        Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken) =>
        inner.GetPageAsync(userId, after, limit, cancellationToken);

    public async Task<IReadOnlyList<FeedItem>> GetItemsAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken)
    {
        var ids = photoIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var db = redis.GetDatabase();
        var found = new List<FeedItem>(ids.Length);
        var misses = new List<Guid>();

        try
        {
            var batch = db.CreateBatch();
            var reads = ids.Select(id => batch.StringGetAsync(RedisKeys.Photo(id))).ToArray();
            batch.Execute();
            var values = await Task.WhenAll(reads);

            for (var i = 0; i < ids.Length; i++)
            {
                if (TryDeserialize(values[i], out var item))
                {
                    found.Add(item);
                }
                else
                {
                    misses.Add(ids[i]);
                }
            }
        }
        catch (RedisException e)
        {
            LogCacheReadFailed(e, ids.Length);
            return await inner.GetItemsAsync(ids, cancellationToken);
        }

        if (misses.Count == 0)
        {
            return found;
        }

        var loaded = await inner.GetItemsAsync(misses, cancellationToken);
        foreach (var item in loaded)
        {
            // Fire-and-forget: the multiplexer pipelines these; a failed write-back only costs a later miss.
            _ = db.StringSetAsync(
                RedisKeys.Photo(item.PhotoId),
                JsonSerializer.SerializeToUtf8Bytes(item, FeedItemJsonContext.Default.FeedItem),
                expiry: RedisKeys.PhotoTtl,
                flags: CommandFlags.FireAndForget);
            found.Add(item);
        }

        return found;
    }

    private static bool TryDeserialize(RedisValue value, out FeedItem item)
    {
        item = null!;
        if (value.IsNull)
        {
            return false;
        }

        try
        {
            item = JsonSerializer.Deserialize((byte[])value!, FeedItemJsonContext.Default.FeedItem)!;
            return item is not null;
        }
        catch (JsonException)
        {
            return false; // a corrupt entry is just a miss; the write-back overwrites it
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Photo cache read failed; serving {Count} photos from Postgres")]
    private partial void LogCacheReadFailed(Exception exception, int count);
}
