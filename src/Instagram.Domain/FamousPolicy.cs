namespace Instagram.Domain;

/// <summary>Famous accounts skip fan-out on write; their posts are merged at read time.</summary>
public static class FamousPolicy
{
    public const int FollowerThreshold = 10_000;

    /// <summary>
    /// Hysteresis: a famous account goes back to normal only below this count, well under <see cref="FollowerThreshold"/>,
    /// so an account hovering near the threshold does not flip on every follow and trigger a full backfill each time.
    /// </summary>
    public const int ReturnToNormalThreshold = 9_000;

    public static bool IsFamous(long followerCount) => followerCount >= FollowerThreshold;
}
