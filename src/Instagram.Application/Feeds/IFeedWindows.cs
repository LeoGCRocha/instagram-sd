using Instagram.Application.Photos;

namespace Instagram.Application.Feeds;

/// <summary>
/// Bounded "newest N" windows of photo ids: one per active user's feed, and one per famous account.
/// Writes are guarded: a window that does not exist is never created here. A window created by a write would hold
/// one photo and look complete, so windows are created only by a rebuild from Postgres. A user without a feed
/// window is inactive and reads from Postgres. Every write is idempotent and independent of arrival order.
/// </summary>
public interface IFeedWindows
{
    /// <summary>
    /// Adds the photo to the feed of every listed user who already has one, in one pipelined round trip.
    /// Keep batches bounded (about a thousand users).
    /// </summary>
    /// <returns>How many feeds were written; the others belong to inactive users.</returns>
    Task<int> AddToFeedsAsync(IReadOnlyCollection<Guid> userIds, PhotoUploaded photo, CancellationToken cancellationToken);

    /// <summary>Adds the photo to the account's famous window if it exists. True when it was written.</summary>
    Task<bool> AddToFamousWindowAsync(Guid accountId, PhotoUploaded photo, CancellationToken cancellationToken);
}
