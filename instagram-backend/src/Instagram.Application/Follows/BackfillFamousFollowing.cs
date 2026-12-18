using Instagram.Application.Feeds;

namespace Instagram.Application.Follows;

/// <summary>
/// docs/flows/04: one page of B's followers per message, so each message ends far from the visibility timeout.
/// Every write is idempotent, so a replayed page changes nothing.
/// </summary>
public sealed class BackfillFamousFollowing(
    IFollowerReader followers,
    IFamousFollowingWriter famousFollowing,
    IFamousFlagWriter flag,
    IFamousFeedRefil famousRefill)
{
    public const int PageSize = 1000;

    public async Task<BackfillResult> ExecuteAsync(BecameFamous page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);

        // The flag goes up BEFORE the first page is read. A follow committed after this point is handled with the flag
        // set and does its own SADD; a follow committed before it is on a page this walk reaches. Setting the flag at
        // the end would leave a window where a follower the walk already passed is handled as a normal follow.
        if (page.After is null)
        {
            await flag.MarkFamousAsync(page.AccountId, cancellationToken);

            // After the flag (new photos already go to the window), before any follower starts looking for it.
            await famousRefill.RefilFeedAsync(page.AccountId, cancellationToken);
        }

        var ids = await followers.GetFollowerPageAsync(page.AccountId, page.After, PageSize, cancellationToken);
        if (ids.Count == 0)
        {
            return new BackfillResult(0, 0, null);
        }

        var written = await famousFollowing.AddToManyAsync(ids, page.AccountId, cancellationToken);

        // A short page is the last one.
        var next = ids.Count < PageSize ? null : page with { After = ids[^1] };
        return new BackfillResult(ids.Count, written, next);
    }
}

/// <param name="Followers">Followers on this page.</param>
/// <param name="SetsWritten">How many of them had a built set (the others rebuild on their next read).</param>
/// <param name="Next">The message to publish for the next page, or null when this was the last one.</param>
public readonly record struct BackfillResult(int Followers, int SetsWritten, BecameFamous? Next);
