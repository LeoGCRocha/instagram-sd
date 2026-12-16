namespace Instagram.Application.Follows;

public interface IHandleFollowChanged
{
    Task<FollowChangedOutcome> ExecuteAsync(FollowChanged change, CancellationToken cancellationToken);
}

/// <param name="AccountWasFamous">Which branch the follower's side took.</param>
/// <param name="BecameFamous">This call flipped the account to famous (the backfill of flow 04 must follow).</param>
/// <param name="BecameNormal">This call flipped the account back to normal (the cleanup of flow 05 must follow).</param>
public readonly record struct FollowChangedOutcome(bool AccountWasFamous, bool BecameFamous, bool BecameNormal = false);
