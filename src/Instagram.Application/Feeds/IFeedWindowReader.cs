using Instagram.Domain;

namespace Instagram.Application.Feeds;

/// <param name="Exists">False when the key is absent: an inactive user (feed) or a cold famous window.</param>
/// <param name="Entries">Newest first, strictly older than the cursor, at most the requested limit.</param>
/// <param name="WindowIsFull">
/// The window holds its maximum length, so older photos may exist in Postgres. When a page asks for entries older
/// than the oldest kept and this is true, the caller must fall back to <see cref="IFeedPhotoReader"/>.
/// </param>
public sealed record FeedWindowPage(bool Exists, IReadOnlyList<FeedEntry> Entries, bool WindowIsFull, bool IsEmpty);

/// <summary>Read side of the Redis windows written through <see cref="IFeedWindows"/>.</summary>
public interface IFeedWindowReader
{
    /// <summary>
    /// A user's precomputed feed page (<c>ZRANGEBYSCORE</c> descending with LIMIT). Refreshes the feed TTL
    /// (reads refresh, writes never do). One round trip.
    /// </summary>
    Task<FeedWindowPage> ReadFeedAsync(Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The same page for each famous account's window, pipelined in ONE round trip (N accounts, N commands, one flush).
    /// The result has one element per account id, in the same order.
    /// </summary>
    Task<IReadOnlyList<FeedWindowPage>> ReadFamousWindowsAsync(
        IReadOnlyList<Guid> accountIds, FeedCursor? after, int limit, CancellationToken cancellationToken);
}
