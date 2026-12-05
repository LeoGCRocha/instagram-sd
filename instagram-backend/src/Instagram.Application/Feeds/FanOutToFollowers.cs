using Instagram.Application.Photos;

namespace Instagram.Application.Feeds;

/// <summary>
/// Fan-out on write for a normal account: walks the owner's followers a page at a time and adds the photo to every
/// feed that already exists. Safe to run again after a crash, because each write is idempotent and independent of
/// arrival order, so no progress needs to be saved. The famous-account decision is not here yet; it will wrap this.
/// </summary>
public sealed class FanOutToFollowers(IFollowerReader followers, IFeedWindows windows) : IFanOutToFollowers
{
    /// <summary>Followers per page and per Redis batch.</summary>
    public const int PageSize = 1000;

    public async Task<FanOutResult> ExecuteAsync(PhotoUploaded photo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);

        var followersSeen = 0;
        var feedsWritten = 0;
        Guid? cursor = null;

        while (true)
        {
            // <ponytail> Might be a good candidate for replication later.
            var page = await followers.GetFollowerPageAsync(photo.OwnerId, cursor, PageSize, cancellationToken);
            if (page.Count == 0)
            {
                break;
            }

            followersSeen += page.Count;
            feedsWritten += await windows.AddToFeedsAsync(page, photo, cancellationToken);

            if (page.Count < PageSize)
            {
                break; // a short page is the last one
            }

            cursor = page[^1];
        }

        return new FanOutResult(followersSeen, feedsWritten);
    }
}
