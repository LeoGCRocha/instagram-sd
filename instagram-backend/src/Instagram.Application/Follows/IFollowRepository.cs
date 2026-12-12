namespace Instagram.Application.Follows;

public enum FollowWriteResult
{
    /// <summary>This call inserted the edge, incremented the count and recorded the event.</summary>
    Followed,

    /// <summary>The edge already existed: nothing was written (no count change, no event).</summary>
    AlreadyFollowing,

    /// <summary>Follower or following does not exist (FK violation 23503): nothing was written.</summary>
    UserNotFound,
}

public enum UnfollowWriteResult
{
    /// <summary>This call deleted the edge, decremented the count and recorded the event.</summary>
    Unfollowed,

    /// <summary>No edge to delete: nothing was written (no count change, no event).</summary>
    NotFollowing,
}

public interface IFollowRepository
{
    /// <summary>
    /// ONE statement (docs/flows/01-follow.md): insert <c>user_follows</c> with <c>ON CONFLICT DO NOTHING</c>; only when
    /// that row was inserted, increment <c>users.follower_count</c> of the followed account and insert the outbox row
    /// carrying <paramref name="announcement"/>. A repeat or a race loser writes nothing at all.
    /// </summary>
    Task<FollowWriteResult> TryFollowAsync(
        Guid followerId, Guid followingId, FollowChanged announcement, CancellationToken cancellationToken);

    /// <summary>
    /// ONE statement (docs/flows/02-unfollow.md): delete the <c>user_follows</c> row; only when a row was deleted,
    /// decrement <c>users.follower_count</c> of the followed account and insert the outbox row carrying
    /// <paramref name="announcement"/>. A repeat or a race loser writes nothing at all.
    /// </summary>
    Task<UnfollowWriteResult> TryUnfollowAsync(
        Guid followerId, Guid followingId, FollowChanged announcement, CancellationToken cancellationToken);
}
