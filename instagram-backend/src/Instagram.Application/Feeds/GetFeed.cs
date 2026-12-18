using Instagram.Application.Telemetry;
using Instagram.Domain;

namespace Instagram.Application.Feeds;

/// <summary>
/// Expected round trips on the hot path (state what you measure): famousFollowing + personal window (1) ->
/// famous windows pipelined (1) -> photo bodies from the Redis photo cache, misses from Postgres (1 + 1 on a miss).
/// Cases to cover (see GetFeedTests): active user; inactive user (miss -> rebuild or Postgres); lock lost;
/// famous merge; cursor beyond a full window (Postgres keyset); empty feed (short negative marker).
/// </summary>
public sealed class GetFeed(
    IFamousFollowingReader famousFollowing,
    IFeedWindowReader windows,
    IFeedRebuilder rebuilder,
    IFamousFeedRefil famousRefill,
    IFeedPhotoReader photos) : IGetFeed
{
    /// <summary>Cold famous windows one request tries to refill, so a Redis loss does not make a single read do them all.</summary>
    private const int MaxRefillsPerRead = 5;

    public async Task<FeedPage> ExecuteAsync(GetFeedQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var want = query.Limit + 1; // One extra entry tell us whether anything older exists

        // Redis round trip [1]: famousFollowing and the personal window go out together
        var famousIdsTask = famousFollowing.GetAsync(query.UserId, cancellationToken);
        var personalTask = windows.ReadFeedAsync(query.UserId, query.Cursor, want, cancellationToken);
        var famousIds = await famousIdsTask;

        var famous = famousIds.Count == 0
            ? []
            : await windows.ReadFamousWindowsAsync(famousIds, query.Cursor, want, cancellationToken);
        var personal = await personalTask;

        // A cold window is refilled by one caller. Whoever loses the lock does not wait: this read goes to Postgres.
        var refilled = false;
        foreach (var accountId in famousIds.Where((_, i) => !famous[i].Exists).Take(MaxRefillsPerRead))
            refilled |= await famousRefill.RefilFeedAsync(accountId, cancellationToken);

        if (refilled)
            famous = await windows.ReadFamousWindowsAsync(famousIds, query.Cursor, want, cancellationToken);

        // Only the top of the feed (no cursor) is worth building. A deep scroll reads postgres directly
        if (!personal.Exists && query.Cursor is null && !personal.IsEmpty)
        {
            await rebuilder.RebuildAsync(query.UserId, cancellationToken);
            personal = await windows.ReadFeedAsync(query.UserId, null, want, cancellationToken);
        }

        if (personal.IsEmpty)
        {
            CountRead("empty");
            return new FeedPage([], null);
        }

        IReadOnlyList<FeedEntry> entries;
        var path = "redis";
        if (!personal.Exists || famous.Any(f => !f.Exists))
        {
            // Inactive user, lost lock, deep scroll or cold famous window: Postgres covers all followed accounts.
            entries = await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken);
            path = "postgres";
        }
        else
        {
            entries = FeedMerge.Page([personal.Entries, .. famous.Select(f => f.Entries)], query.Cursor, want);

            // A full window read to its end may hide older photos that only Postgres has. Trust the merge only when
            // it reaches no further down than the oldest entry of every such window.
            var floors = new List<FeedCursor?>();
            foreach (var window in famous.Prepend(personal))
            {
                if (window.WindowIsFull && window.Entries.Count < want)
                    floors.Add(window.Entries.Count > 0 ? FeedCursor.After(window.Entries[^1]) : query.Cursor);
            }

            if (!FeedMerge.IsComplete(entries, want, floors))
            {
                entries = await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken);
                path = "postgres";
            }
        }

        var hasMore = entries.Count > query.Limit;
        var pageEntries = entries.Take(query.Limit).ToList();

        if (pageEntries.Count == 0)
        {
            CountRead("empty");
            return new FeedPage([], null);
        }

        // Hydrate (the last round trip; cached by the IFeedPhotoReader registration). The result order is unspecified,
        // so walk pageEntries to restore the merged order and skip ids that no longer exist.
        var byId = (await photos.GetItemsAsync([.. pageEntries.Select(e => e.PhotoId)], cancellationToken))
            .ToDictionary(i => i.PhotoId);

        var items = new List<FeedItem>(pageEntries.Count);
        foreach (var entry in pageEntries)
        {
            if (byId.TryGetValue(entry.PhotoId, out var item))
                items.Add(item);
        }

        CountRead(path);

        // The cursor comes from the last ENTRY, not the last item, so a skipped id cannot stall paging.
        return new FeedPage(items, hasMore ? FeedCursor.After(pageEntries[^1]) : null);
    }

    /// <summary>Where a page came from tells how healthy the Redis windows are: a rising "postgres" share is the signal to look at.</summary>
    private static void CountRead(string path) =>
        InstagramTelemetry.FeedReads.Add(1, new KeyValuePair<string, object?>("path", path));
}
