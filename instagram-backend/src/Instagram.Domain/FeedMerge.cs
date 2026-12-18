namespace Instagram.Domain;

/// <summary>
/// The pure core of the feed read: combine candidate entries from several sources (the precomputed feed window,
/// each famous account's window, the Postgres fallback) into one page. No I/O, so it is exhaustively unit-tested.
/// </summary>
public static class FeedMerge
{
    /// <summary>
    /// Returns at most <paramref name="limit"/> entries, newest first by <c>(Score, PhotoId)</c> descending, that are
    /// strictly older than <paramref name="after"/> (null for the first page). A photo present in several sources
    /// appears once. Each source is already sorted newest first, but may hold entries newer than the cursor.
    /// </summary>
    public static IReadOnlyList<FeedEntry> Page(
        IReadOnlyList<IReadOnlyList<FeedEntry>> sources, FeedCursor? after, int limit)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        return
        [
            ..sources
                .SelectMany(source => source)
                .Where(entry => after is null || after.Value.IsBefore(entry))
                .DistinctBy(entry => entry.PhotoId)
                .OrderByDescending(entry => entry.Score)
                .ThenByDescending(entry => entry.PhotoId)
                .Take(limit)
        ];
    }

    /// <summary>
    /// Whether a merged page can be trusted. A window that is full and was read to its end may hold only the newest
    /// part of an account's history: older photos live in Postgres only. Each such window contributes a
    /// <paramref name="floors"/> entry, the position of its oldest returned entry (the request cursor when it returned
    /// none, <c>null</c> when even that is unknown). The page is trustworthy when it holds <paramref name="limit"/>
    /// entries and its last one is not older than any floor: everything newer than every floor is fully known.
    /// With no floors every source was complete, so a short page is simply the end of the feed.
    /// </summary>
    public static bool IsComplete(IReadOnlyList<FeedEntry> page, int limit, IReadOnlyList<FeedCursor?> floors)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(floors);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        if (floors.Count == 0)
        {
            return true;
        }

        if (page.Count < limit)
        {
            return false;
        }

        var last = page[limit - 1];
        return floors.All(floor => floor is { } f && !f.IsBefore(last));
    }
}
