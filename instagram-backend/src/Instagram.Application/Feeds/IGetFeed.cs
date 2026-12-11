namespace Instagram.Application.Feeds;

/// <summary>
/// One page of a user's feed, newest first. Read path (design: Mermaid "GET /feed"):
/// famous accounts the user follows + the precomputed window, merged; deep pages fall back to Postgres.
/// </summary>
public interface IGetFeed
{
    Task<FeedPage> ExecuteAsync(GetFeedQuery query, CancellationToken cancellationToken);
}
