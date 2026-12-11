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
        // TODO(owner): k-way merge of sorted sources (or concat + sort: state the complexity you chose).
        throw new NotImplementedException();
    }
}
