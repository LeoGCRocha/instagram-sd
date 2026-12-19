using Instagram.Application.Feeds;
using Instagram.Domain;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

/// <summary>Read side of the Redis windows. Keys come from <see cref="RedisKeys"/>; scores from <see cref="FeedOrdering"/>.</summary>
public sealed class RedisFeedWindowReader(IConnectionMultiplexer redis) : IFeedWindowReader
{
    private sealed record WindowRead(Task<SortedSetEntry[]> Page, Task<long> Count);

    public async Task<FeedWindowPage> ReadFeedAsync(
        Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        var batch = redis.GetDatabase().CreateBatch();
        var key = RedisKeys.Feed(userId);

        // One round trip: page, ZCARD, the negative marker, and the TTL refresh.
        var read = Queue(batch, key, after, limit);
        var emptyMarker = batch.KeyExistsAsync(RedisKeys.FeedEmpty(userId));
        _ = batch.KeyExpireAsync(key, RedisKeys.FeedTtl, CommandFlags.FireAndForget); // reads refresh the TTL, writes never do

        batch.Execute();
        await Task.WhenAll(read.Page, read.Count, emptyMarker).WaitAsync(cancellationToken);

        var page = ToPage(await read.Page, await read.Count, after, limit, RedisKeys.FeedMaxLength);
        return page with { IsEmpty = !page.Exists && await emptyMarker };
    }

    public async Task<IReadOnlyList<FeedWindowPage>> ReadFamousWindowsAsync(
        IReadOnlyList<Guid> accountIds, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return [];
        }

        // N accounts, 2N commands, one flush. Famous windows have their own TTL and refill: reading never extends it.
        var batch = redis.GetDatabase().CreateBatch();
        var reads = accountIds.Select(id => Queue(batch, RedisKeys.FamousPosts(id), after, limit)).ToList();

        batch.Execute();
        await Task.WhenAll(reads.SelectMany(r => new Task[] { r.Page, r.Count })).WaitAsync(cancellationToken);

        var pages = new List<FeedWindowPage>(reads.Count);
        foreach (var read in reads)
        {
            pages.Add(ToPage(await read.Page, await read.Count, after, limit, RedisKeys.FamousPostsMaxLength));
        }

        return pages;
    }

    /// <summary>
    /// Queues the page and ZCARD on the batch (nothing is sent until Execute; never await before it).
    /// Newest first: stop is the MAX score, inclusive, so entries tied with the cursor's score are still returned and
    /// filtered in memory by <see cref="FeedCursor.IsBefore"/>. Fetching one extra covers the cursor's own entry.
    /// </summary>
    private static WindowRead Queue(IBatch batch, RedisKey key, FeedCursor? after, int limit)
    {
        var max = after is { } cursor ? cursor.Score : double.PositiveInfinity;
        var take = after is null ? limit : limit + 1;

        return new WindowRead(
            batch.SortedSetRangeByScoreWithScoresAsync(
                key, start: double.NegativeInfinity, stop: max, order: Order.Descending, take: take),
            batch.SortedSetLengthAsync(key));
    }

    private static FeedWindowPage ToPage(SortedSetEntry[] raw, long count, FeedCursor? after, int limit, int maxLength)
    {
        var entries = new List<FeedEntry>(limit);
        // A window still being rebuilt is incomplete: report it as missing so the read goes to Postgres.
        if (raw.Any(item => item.Element == RedisKeys.FeedRebuildSentinel))
        {
            return new FeedWindowPage(Exists: false, [], WindowIsFull: false, IsEmpty: false);
        }

        foreach (var item in raw)
        {
            // TryParse drops the empty-window placeholder: it is not a photo id.
            if (!Guid.TryParse((string?)item.Element, out var photoId))
            {
                continue;
            }

            var entry = new FeedEntry(photoId, (long)item.Score);
            if (after is { } cursor && !cursor.IsBefore(entry))
            {
                continue;
            }

            entries.Add(entry);
            if (entries.Count == limit)
            {
                break;
            }
        }

        // IsEmpty is filled by the caller: only the personal feed has a negative marker.
        return new FeedWindowPage(Exists: count > 0, entries, WindowIsFull: count >= maxLength, IsEmpty: false);
    }
}
