using Instagram.Domain;

namespace Instagram.Application.Feeds;

/// <summary>Postgres side of the feed: the source of truth behind the Redis windows. Hot query: Dapper over the shared data source.</summary>
public interface IFeedPhotoReader
{
    /// <summary>
    /// Keyset page of Uploaded photos from every account <paramref name="userId"/> follows, newest first:
    /// <c>(created_at, id) &lt; (cursor)</c>, <c>ORDER BY created_at DESC, id DESC LIMIT n</c>. Famous accounts
    /// are included. Served by the (owner_id, created_at DESC, id DESC) partial index; read the PRIMARY when
    /// feeding a rebuild.
    /// </summary>
    Task<IReadOnlyList<FeedEntry>> GetPageAsync(Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken);

    /// <summary>Bodies for the page's ids in one query (<c>WHERE id = ANY(@ids)</c>). Order is unspecified; unknown ids are skipped.</summary>
    Task<IReadOnlyList<FeedItem>> GetItemsAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken);
}
