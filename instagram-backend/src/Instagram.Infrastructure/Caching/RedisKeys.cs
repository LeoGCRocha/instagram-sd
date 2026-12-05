namespace Instagram.Infrastructure.Caching;

/// <summary>
/// Single place for Redis key names and sizing from the design. Build keys only through this class.
/// Every operation touches one key, so no cluster hash tags are needed.
/// </summary>
public static class RedisKeys
{
    /// <summary>Newest photos kept per precomputed feed (ZSET trimmed with ZREMRANGEBYRANK).</summary>
    public const int FeedMaxLength = 50;

    /// <summary>Newest photos kept per famous-account window.</summary>
    public const int FamousPostsMaxLength = 50;

    /// <summary>
    /// Lifetime of the famous flag. A safety net: the flag is meant to be recomputed from follow events,
    /// and this expiry repairs it if an event is ever lost.
    /// </summary>
    public static readonly TimeSpan FamousFlagTtl = TimeSpan.FromDays(1);

    /// <summary>Lifetime of a famous account's cached recent posts; refilled by a single flight.</summary>
    public static readonly TimeSpan FamousPostsTtl = TimeSpan.FromHours(24);

    /// <summary>Precomputed feed of one user (ZSET).</summary>
    public static string Feed(Guid userId) => $"feed:{userId}";

    /// <summary>Famous accounts a user follows (SET), merged into the feed at read time.</summary>
    public static string FamousFollowing(Guid userId) => $"famousFollowing:{userId}";

    /// <summary>Recent posts of a famous account (cache with TTL).</summary>
    public static string FamousPosts(Guid accountId) => $"famousPosts:{accountId}";

    /// <summary>Cached answer to "is this account famous?" (cache with TTL).</summary>
    public static string FamousFlag(Guid accountId) => $"famousFlag:{accountId}";
}
