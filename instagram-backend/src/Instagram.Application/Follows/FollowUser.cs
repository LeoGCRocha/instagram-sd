using Instagram.Domain;

namespace Instagram.Application.Follows;

public enum FollowOutcome
{
    Followed,
    AlreadyFollowing,
    UserNotFound,
}

public interface IFollowUser
{
    /// <exception cref="ArgumentException">Invalid ids or a self-follow (domain rule); nothing was written.</exception>
    Task<FollowOutcome> ExecuteAsync(Guid followerId, Guid followingId, CancellationToken cancellationToken);
}

/// <summary>
/// Follows an account. The rules live in the domain (<see cref="UserFollow.Create"/>); the edge, the follower count
/// and the <see cref="FollowChanged"/> event are written by one statement, so a crash cannot split them.
/// </summary>
public sealed class FollowUser(IFollowRepository follows, TimeProvider time) : IFollowUser
{
    public async Task<FollowOutcome> ExecuteAsync(Guid followerId, Guid followingId, CancellationToken cancellationToken)
    {
        var edge = UserFollow.Create(followerId, followingId, time); // throws on self-follow and empty ids

        var announcement = new FollowChanged(edge.FollowerId, edge.FollowingId, FollowChangeKind.Follow, edge.CreatedAt);

        return await follows.TryFollowAsync(edge.FollowerId, edge.FollowingId, announcement, cancellationToken) switch
        {
            FollowWriteResult.Followed => FollowOutcome.Followed,
            FollowWriteResult.AlreadyFollowing => FollowOutcome.AlreadyFollowing,
            FollowWriteResult.UserNotFound => FollowOutcome.UserNotFound,
            var other => throw new InvalidOperationException($"Unexpected result {other}."),
        };
    }
}
