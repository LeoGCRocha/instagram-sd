namespace Instagram.Domain;

/// <summary>One photo as it sits in a feed structure: the id and its <see cref="FeedOrdering"/> score.</summary>
public readonly record struct FeedEntry(Guid PhotoId, long Score);
