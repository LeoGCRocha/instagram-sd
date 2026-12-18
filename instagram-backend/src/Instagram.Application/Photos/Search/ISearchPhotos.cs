using Instagram.Application.Feeds;
using Instagram.Domain;

namespace Instagram.Application.Photos.Search;

public interface ISearchPhotos
{
    /// <summary>
    /// One page of matches. Throws <see cref="ArgumentException"/> when the title is shorter than
    /// <see cref="SearchPhotos.MinTitleLength"/> or longer than <see cref="PhotoLimits.MaxTitleLength"/>.
    /// </summary>
    Task<FeedPage> ExecuteAsync(string title, FeedCursor? after, int limit, CancellationToken cancellationToken);
}
