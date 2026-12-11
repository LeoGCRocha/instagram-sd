using Instagram.Domain;

namespace Instagram.Application.Feeds;

/// <param name="Cursor">Last entry the client saw; null for the first page.</param>
/// <param name="Limit">1 to <see cref="FeedLimits.MaxPageSize"/>; validated at the edge.</param>
public sealed record GetFeedQuery(Guid UserId, FeedCursor? Cursor, int Limit);
