namespace Instagram.Application.Feeds;

public static class FeedLimits
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Famous accounts one user keeps in <c>famousFollowing</c> (each adds up to limit + 1 entries to a feed read).</summary>
    public const int MaxFamousFollowing = 500;
}
