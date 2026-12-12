using Instagram.Domain;

namespace Instagram.Application.Follows;

public enum UnfollowOutcome
{
    Unfollowed,

    /// <summary>No edge existed (never followed, already unfollowed, or the account does not exist). Nothing written.</summary>
    NotFollowing,
}

public interface IUnfollowUser
{
    /// <exception cref="ArgumentException">Invalid ids or a self-unfollow (domain rule); nothing was written.</exception>
    Task<UnfollowOutcome> ExecuteAsync(Guid unfollowerId, Guid unfollowingId, CancellationToken cancellationToken);
}

/// <summary>
/// Mirror of <see cref="FollowUser"/>: removing the edge, decrementing the count and recording
/// <see cref="FollowChanged"/> (kind Unfollow) happen in one statement. Redis is not touched here: the consumer
/// clears <c>feed:{follower}</c> after the commit (docs/flows/03).
/// </summary>
public sealed class UnfollowUser(IFollowRepository followRepository, TimeProvider provider) : IUnfollowUser
{
    public async Task<UnfollowOutcome> ExecuteAsync(Guid unfollowerId, Guid unfollowingId, CancellationToken cancellationToken)
    {
        var edge = UserFollow.Create(unfollowerId, unfollowingId, provider); // same rules as follow: throws on self and empty ids

        var announcement = new FollowChanged(edge.FollowerId, edge.FollowingId, FollowChangeKind.Unfollow, edge.CreatedAt);

        return await followRepository.TryUnfollowAsync(edge.FollowerId, edge.FollowingId, announcement, cancellationToken) switch
        {
            UnfollowWriteResult.Unfollowed => UnfollowOutcome.Unfollowed,
            UnfollowWriteResult.NotFollowing => UnfollowOutcome.NotFollowing,
            var other => throw new InvalidOperationException($"Unexpected result {other}."),
        };
    }
}
