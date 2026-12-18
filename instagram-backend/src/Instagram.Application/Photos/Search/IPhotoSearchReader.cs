using Instagram.Application.Feeds;
using Instagram.Domain;

namespace Instagram.Application.Photos.Search;

/// <summary>Postgres read behind <c>GET /photos?title=</c>.</summary>
public interface IPhotoSearchReader
{
    /// <summary>
    /// Uploaded photos whose title contains <paramref name="title"/> (case-insensitive, wildcards are plain text),
    /// newest first, strictly older than <paramref name="after"/>. Keyset on <c>(created_at, id)</c>, at most
    /// <paramref name="limit"/> rows; served by the trigram index.
    /// </summary>
    Task<IReadOnlyList<FeedItem>> SearchAsync(string title, FeedCursor? after, int limit, CancellationToken cancellationToken);
}
