namespace Instagram.Application.Follows;

/// <summary>
/// docs/flows/03: the follower's side (A) and the account's side (B). Level-triggered: every step reads current state
/// and every write is idempotent, so duplicated and out-of-order events converge to the same result.
/// </summary>
public sealed class HandleFollowChanged(
    IFamousAccountReader accounts,
    IFamousFollowingWriter famousFollowing,
    IFeedFollowEffects feeds,
    IAccountPhotoReader photos,
    IFamousTransitions transitions)
{
    /// <summary>Photos merged into the follower's feed when the followed account is normal (the feed window size).</summary>
    public const int MergeSize = 50;

    public async Task<FollowChangedOutcome> ExecuteAsync(FollowChanged change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var (follower, following) = (change.FollowerId, change.FollowingId);
        var famous = await accounts.IsFamousAsync(following, cancellationToken);

        switch (famous, change.Kind)
        {
            case (true, FollowChangeKind.Follow):
                await famousFollowing.AddAsync(follower, following, cancellationToken);
                await feeds.ClearEmptyMarkerAsync(follower, cancellationToken); // the famous window now has something to show
                break;
            case (true, FollowChangeKind.Unfollow):
                await famousFollowing.RemoveAsync(follower, following, cancellationToken);
                break;
            case (false, FollowChangeKind.Follow):
                var newest = await photos.GetNewestAsync(following, MergeSize, cancellationToken);
                await feeds.MergeIntoFeedAsync(follower, newest, cancellationToken);
                await feeds.ClearEmptyMarkerAsync(follower, cancellationToken);
                break;
            case (false, FollowChangeKind.Unfollow):
                await feeds.DeleteFeedAsync(follower, cancellationToken);
                break;
        }

        // Box V: the flip up. Only an unfollow can lower the count, so only an unfollow tries the flip back (flow 05).
        var became = await transitions.TryMarkFamousAsync(following, cancellationToken);
        var normal = !became
            && change.Kind == FollowChangeKind.Unfollow
            && await transitions.TryMarkNormalAsync(following, cancellationToken);
        return new FollowChangedOutcome(famous, became, normal);
    }
}

/// <param name="AccountWasFamous">Which branch the follower's side took.</param>
/// <param name="BecameFamous">This call flipped the account to famous (the backfill of flow 04 must follow).</param>
/// <param name="BecameNormal">This call flipped the account back to normal (the cleanup of flow 05 must follow).</param>
public readonly record struct FollowChangedOutcome(bool AccountWasFamous, bool BecameFamous, bool BecameNormal = false);
