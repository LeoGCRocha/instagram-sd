namespace Instagram.Domain;

/// <summary>Edge in the follow graph. Unique on (FollowerId, FollowingId).</summary>
public sealed class UserFollow
{
    public Guid FollowerId { get; private set; }
    public Guid FollowingId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private UserFollow() { } // EF Core

    public static UserFollow Create(Guid followerId, Guid followingId, TimeProvider time)
    {
        if (followerId == Guid.Empty || followingId == Guid.Empty)
        {
            throw new ArgumentException("Both user ids are required.");
        }

        if (followerId == followingId)
        {
            throw new ArgumentException("A user cannot follow themselves.", nameof(followingId));
        }

        return new UserFollow
        {
            FollowerId = followerId,
            FollowingId = followingId,
            CreatedAt = Clock.UtcNow(time),
        };
    }
}
