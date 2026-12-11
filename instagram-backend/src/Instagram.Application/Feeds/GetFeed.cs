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
    IFeedPhotoReader photos) : IGetFeed
{
    public async Task<FeedPage> ExecuteAsync(GetFeedQuery query, CancellationToken cancellationToken)
    {
        // <<TODO>> Continues from here implement all methods that are returning ThrowNotImplemented()
        ArgumentNullException.ThrowIfNull(query);

        var want = query.Limit + 1; // One extra entry tell us whether anything older exists

        // Redis round trip [1]: famousFollowing and the personal window go out together
        var famousIdsTask = famousFollowing.GetAsync(query.UserId, cancellationToken);
        var personalTask = windows.ReadFeedAsync(query.UserId, query.Cursor, want, cancellationToken);
        var famousIds = await famousIdsTask;

        var famous = famousIds.Count == 0
            ? []
            : await windows.ReadFamousWindowsAsync(famousIds, query.Cursor, want, cancellationToken); // TODO
        var personal = await personalTask;

        // Only the top of the feed (no cursor) is worth building. A deep scroll reads postgres directly
        if (!personal.Exists && query.Cursor is null && !personal.IsEmpty)
        {
            await rebuilder.RebuildAsync(query.UserId, cancellationToken);
            // <<claude>> The rebuild maybe could've returned the value so I can skip this ReadFeed and get the value directly from the method below
            personal = await windows.ReadFeedAsync(query.UserId, null, want, cancellationToken);
        }

        if (personal.IsEmpty)
            return new FeedPage([], null);

        IReadOnlyList<FeedEntry> entries;
        if (!personal.Exists || famous.Any(f => !f.Exists))
            // Inactive user, lost lock, deep scroll or cold famous window: Postgres covers all followed accounts.
            entries = await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken);
        else
        {
            entries = FeedMerge.Page([personal.Entries, .. famous.Select(f => f.Entries)], query.Cursor, want); // TODO

            // The windows ran out but older photo exists, so the rest comes from Postgres
            if (entries.Count < want && (personal.WindowIsFull || famous.Any(f => f.WindowIsFull)))
                entries = await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken);
        }

        var hasMore = entries.Count > query.Limit;
        var pageEntries = entries.Take(query.Limit).ToList();

        if (pageEntries.Count == 0)
            return new FeedPage([], null);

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

        // The cursor comes from the last ENTRY, not the last item, so a skipped id cannot stall paging.
        return new FeedPage(items, hasMore ? FeedCursor.After(pageEntries[^1]) : null);
    }
}
