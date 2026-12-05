namespace Instagram.Domain;

/// <summary>Famous accounts skip fan-out on write; their posts are merged at read time.</summary>
public static class FamousPolicy
{
    public const int FollowerThreshold = 10_000;

    public static bool IsFamous(long followerCount) => followerCount > FollowerThreshold;
}
