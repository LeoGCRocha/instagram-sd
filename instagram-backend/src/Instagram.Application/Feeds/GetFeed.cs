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
    IFeedPhotoReader photos)
{
    /// <summary>Cold famous windows one request tries to refill, so a Redis loss does not make a single read do them all.</summary>
    private const int MaxRefillsPerRead = 5;

    /// <summary>What the Redis side knows for one read: the famous accounts followed, the personal window, one window per account.</summary>
    private sealed record WindowsRead(IReadOnlyList<Guid> FamousIds, FeedWindowPage Personal, IReadOnlyList<FeedWindowPage> Famous);

    public async Task<FeedPage> ExecuteAsync(GetFeedQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var want = query.Limit + 1; // One extra entry tells us whether anything older exists

        var read = await ReadWindowsAsync(query, want, cancellationToken);
        if (read.Personal.IsEmpty)
            return Empty();

        var (entries, path) = await SelectEntriesAsync(query, want, read, cancellationToken);

        var pageEntries = entries.Take(query.Limit).ToList();
        if (pageEntries.Count == 0)
            return Empty();

        var items = await HydrateAsync(pageEntries, cancellationToken);
        CountRead(path);

        // The cursor comes from the last ENTRY, not the last item, so a skipped id cannot stall paging.
        return new FeedPage(items, entries.Count > query.Limit ? FeedCursor.After(pageEntries[^1]) : null);
    }

    /// <summary>
    /// Redis round trip [1] sends famousFollowing and the personal window together; [2] pipelines the famous windows.
    /// A cold famous window is refilled by one caller (whoever loses the lock does not wait: that read goes to Postgres),
    /// and an inactive user's feed is rebuilt, but only for the top of the feed: a deep scroll reads Postgres directly.
    /// </summary>
    private async Task<WindowsRead> ReadWindowsAsync(GetFeedQuery query, int want, CancellationToken cancellationToken)
    {
        var famousIdsTask = famousFollowing.GetAsync(query.UserId, cancellationToken);
        var personalTask = windows.ReadFeedAsync(query.UserId, query.Cursor, want, cancellationToken);
        var famousIds = await famousIdsTask;

        var famous = famousIds.Count == 0
            ? []
            : await windows.ReadFamousWindowsAsync(famousIds, query.Cursor, want, cancellationToken);
        var personal = await personalTask;

        var refilled = false;
        foreach (var accountId in famousIds.Where((_, i) => !famous[i].Exists).Take(MaxRefillsPerRead))
            refilled |= await famousRefill.RefilFeedAsync(accountId, cancellationToken);

        if (refilled)
            famous = await windows.ReadFamousWindowsAsync(famousIds, query.Cursor, want, cancellationToken);

        if (!personal.Exists && query.Cursor is null && !personal.IsEmpty)
        {
            await rebuilder.RebuildAsync(query.UserId, cancellationToken);
            personal = await windows.ReadFeedAsync(query.UserId, null, want, cancellationToken);
        }

        return new WindowsRead(famousIds, personal, famous);
    }

    /// <summary>
    /// Chooses where the page comes from: the merged Redis windows when they can be trusted, Postgres otherwise
    /// (inactive user, lost lock, deep scroll, cold famous window, or a merge that could hide older photos).
    /// </summary>
    private async Task<(IReadOnlyList<FeedEntry> Entries, string Path)> SelectEntriesAsync(
        GetFeedQuery query, int want, WindowsRead read, CancellationToken cancellationToken)
    {
        if (!read.Personal.Exists || read.Famous.Any(f => !f.Exists))
            return (await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken), "postgres");

        var merged = FeedMerge.Page([read.Personal.Entries, .. read.Famous.Select(f => f.Entries)], query.Cursor, want);

        return FeedMerge.IsComplete(merged, want, FloorsOf(read, want, query.Cursor))
            ? (merged, "redis")
            : (await photos.GetPageAsync(query.UserId, query.Cursor, want, cancellationToken), "postgres");
    }

    /// <summary>
    /// A full window read to its end may hide older photos that only Postgres has. Each such window gives the position
    /// of its oldest returned entry (the request cursor when it returned none): the merge is trusted only above them all.
    /// </summary>
    private static List<FeedCursor?> FloorsOf(WindowsRead read, int want, FeedCursor? cursor)
    {
        var floors = new List<FeedCursor?>();
        foreach (var window in read.Famous.Prepend(read.Personal))
        {
            if (window.WindowIsFull && window.Entries.Count < want)
                floors.Add(window.Entries.Count > 0 ? FeedCursor.After(window.Entries[^1]) : cursor);
        }

        return floors;
    }

    /// <summary>
    /// The last round trip (cached by the IFeedPhotoReader registration). The result order is unspecified, so walk the
    /// entries to restore the merged order and skip ids that no longer exist.
    /// </summary>
    private async Task<List<FeedItem>> HydrateAsync(List<FeedEntry> pageEntries, CancellationToken cancellationToken)
    {
        var byId = (await photos.GetItemsAsync([.. pageEntries.Select(e => e.PhotoId)], cancellationToken))
            .ToDictionary(i => i.PhotoId);

        var items = new List<FeedItem>(pageEntries.Count);
        foreach (var entry in pageEntries)
        {
            if (byId.TryGetValue(entry.PhotoId, out var item))
                items.Add(item);
        }

        return items;
    }

    private static FeedPage Empty()
    {
        CountRead("empty");
        return new FeedPage([], null);
    }

    /// <summary>Where a page came from tells how healthy the Redis windows are: a rising "postgres" share is the signal to look at.</summary>
    private static void CountRead(string path) =>
        InstagramTelemetry.FeedReads.Add(1, new KeyValuePair<string, object?>("path", path));
}
