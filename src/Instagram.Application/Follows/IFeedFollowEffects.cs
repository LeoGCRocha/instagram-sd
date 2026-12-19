using Instagram.Domain;

namespace Instagram.Application.Follows;

/// <summary>Redis effects of a follow change on one user's personal feed. Every call is idempotent.</summary>
public interface IFeedFollowEffects
{
    /// <summary>
    /// Adds the entries to <c>feed:{userId}</c> and trims it to the newest 50, only if the feed already exists
    /// (a write never creates a window). True when written.
    /// </summary>
    Task<bool> MergeIntoFeedAsync(Guid userId, IReadOnlyCollection<FeedEntry> entries, CancellationToken cancellationToken);

    /// <summary>Drops the feed; the next read without a cursor rebuilds it from Postgres.</summary>
    Task DeleteFeedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Drops the feeds of a page of users in one pipelined round trip (docs/flows/05); each rebuilds on its next read.</summary>
    Task DeleteFeedsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Drops <c>feedEmpty:{userId}</c> so a new follow shows up before the 30 s marker expires.</summary>
    Task ClearEmptyMarkerAsync(Guid userId, CancellationToken cancellationToken);
}
