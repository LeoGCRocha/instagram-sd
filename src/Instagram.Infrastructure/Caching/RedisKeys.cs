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

    /// <summary>Lifetime of a feed window; refreshed on read, never on write, so inactive users expire.</summary>
    public static readonly TimeSpan FeedTtl = TimeSpan.FromDays(7);

    /// <summary>Single-flight lock held while one caller rebuilds a feed (SET NX PX).</summary>
    public static readonly TimeSpan FeedRebuildLockTtl = TimeSpan.FromSeconds(5);

    /// <summary>"This user has no photos to show": a short negative marker so an empty feed does not hit Postgres on every read.</summary>
    public static readonly TimeSpan FeedEmptyMarkerTtl = TimeSpan.FromSeconds(30);

    /// <summary>Member placed in a feed while it is being rebuilt, so the key exists before the Postgres read.</summary>
    public const string FeedRebuildSentinel = "rebuilding";

    /// <summary>Placeholder that keeps the window of an account with no photos alive. Not a photo id, so readers drop it.</summary>
    public const string EmptyWindowMember = "empty";

    /// <summary>Lifetime of a cached photo body. Uploaded photos are effectively immutable, so there is nothing to invalidate yet.</summary>
    public static readonly TimeSpan PhotoTtl = TimeSpan.FromHours(24);

    /// <summary>Member that marks a <c>famousFollowing</c> set as built. Without it the set is rebuilt from Postgres on read.</summary>
    public const string FamousFollowingSentinel = "_";

    /// <summary>Lifetime of a famousFollowing set; refreshed on read, never on write, so inactive users expire and drift repairs itself.</summary>
    public static readonly TimeSpan FamousFollowingTtl = TimeSpan.FromDays(7);

    /// <summary>Single-flight lock held while one caller rebuilds a user's famousFollowing (SET NX PX).</summary>
    public static readonly TimeSpan FamousFollowingRebuildLockTtl = TimeSpan.FromSeconds(5);

    /// <summary>Single-flight lock held while one caller refills a famous account's window (SET NX PX).</summary>
    public static readonly TimeSpan FamousPostsRebuildLockTtl = TimeSpan.FromSeconds(5);

    /// <summary>Lock for refilling one famous account's window (string, short TTL).</summary>
    public static string FamousPostsRebuildLock(Guid accountId) => $"famousPostsRebuildLock:{accountId}";

    /// <summary>Precomputed feed of one user (ZSET).</summary>
    public static string Feed(Guid userId) => $"feed:{userId}";

    /// <summary>Famous accounts a user follows (SET), merged into the feed at read time.</summary>
    public static string FamousFollowing(Guid userId) => $"famousFollowing:{userId}";

    /// <summary>Recent posts of a famous account (cache with TTL).</summary>
    public static string FamousPosts(Guid accountId) => $"famousPosts:{accountId}";

    /// <summary>Cached answer to "is this account famous?" (cache with TTL).</summary>
    public static string FamousFlag(Guid accountId) => $"famousFlag:{accountId}";

    /// <summary>Lock for rebuilding one user's feed (string, short TTL).</summary>
    public static string FeedRebuildLock(Guid userId) => $"feedRebuildLock:{userId}";

    /// <summary>Negative marker: the user's feed was rebuilt and is empty (string, short TTL).</summary>
    public static string FeedEmpty(Guid userId) => $"feedEmpty:{userId}";

    /// <summary>Cached body of one Uploaded photo (string, JSON; cache-aside with TTL).</summary>
    public static string Photo(Guid photoId) => $"photo:{photoId}";

    /// <summary>Lock for rebuilding one user's famousFollowing (string, short TTL).</summary>
    public static string FamousFollowingRebuildLock(Guid userId) => $"famousFollowingRebuildLock:{userId}";
}
