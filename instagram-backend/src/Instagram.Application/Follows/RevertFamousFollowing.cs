using Instagram.Application.Feeds;

namespace Instagram.Application.Follows;

/// <summary>
/// docs/flows/05: for every follower of B, B leaves <c>famousFollowing</c> and the feed is dropped, so it rebuilds from
/// Postgres on the next read (B's recent photos were only in <c>famousPosts:B</c>; merging them into every feed would
/// cost one write per follower, including inactive ones). The flip only happens below 9,000 followers, so one message
/// walks all the pages (about nine pipelined round trips). Every write is idempotent, so a replay changes nothing.
/// </summary>
public sealed class RevertFamousFollowing(
    IFamousAccountSource accounts,
    IFollowerReader followers,
    IFamousFollowingWriter famousFollowing,
    IFeedFollowEffects feeds,
    IFamousFlagWriter flag)
{
    public const int PageSize = 1000;

    public async Task<RevertResult> ExecuteAsync(BecameNormal message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // A flip up and back down in quick succession can leave a backfill and a revert in flight. Ask Postgres, not the
        // cache, so a revert that lost the race stops instead of undoing the newer backfill. The check is not atomic
        // with the writes; the 7-day TTL and the per-user rebuild repair the rare follower that slips through.
        if (await accounts.IsFamousAsync(message.AccountId, cancellationToken))
        {
            return new RevertResult(0, Stopped: true);
        }

        // Flag first, for the same reason as the backfill: a follow handled from now on takes the normal branch.
        await flag.MarkNormalAsync(message.AccountId, cancellationToken);

        var total = 0;
        Guid? after = null;
        while (true)
        {
            var ids = await followers.GetFollowerPageAsync(message.AccountId, after, PageSize, cancellationToken);
            if (ids.Count == 0)
            {
                break;
            }

            await famousFollowing.RemoveFromManyAsync(ids, message.AccountId, cancellationToken);
            await feeds.DeleteFeedsAsync(ids, cancellationToken);

            total += ids.Count;
            if (ids.Count < PageSize)
            {
                break;
            }

            after = ids[^1];
        }

        return new RevertResult(total, Stopped: false);
    }
}

/// <param name="Followers">Followers cleaned up.</param>
/// <param name="Stopped">The account is famous again, so nothing was written.</param>
public readonly record struct RevertResult(int Followers, bool Stopped);
