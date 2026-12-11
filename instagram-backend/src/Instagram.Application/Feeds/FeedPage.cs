using Instagram.Domain;

namespace Instagram.Application.Feeds;

public sealed record FeedItem(Guid PhotoId, Guid OwnerId, string Title, string? Description, DateTimeOffset CreatedAt);

/// <param name="Next">Cursor of the last item; null when there is nothing older.</param>
public sealed record FeedPage(IReadOnlyList<FeedItem> Items, FeedCursor? Next);
