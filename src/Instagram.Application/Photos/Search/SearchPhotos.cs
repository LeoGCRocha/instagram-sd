using Instagram.Application.Feeds;
using Instagram.Domain;

namespace Instagram.Application.Photos.Search;

public sealed class SearchPhotos(IPhotoSearchReader reader)
{
    /// <summary>Below three characters a trigram index has nothing to match, and the scan would read the whole table.</summary>
    public const int MinTitleLength = 3;

    /// <summary>
    /// One page of matches. Throws <see cref="ArgumentException"/> when the title is shorter than
    /// <see cref="SearchPhotos.MinTitleLength"/> or longer than <see cref="PhotoLimits.MaxTitleLength"/>.
    /// </summary>
    public async Task<FeedPage> ExecuteAsync(string title, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, FeedLimits.MaxPageSize);
        var term = title?.Trim() ?? string.Empty;
        if (term.Length < MinTitleLength)
        {
            throw new ArgumentException($"Must have at least {MinTitleLength} characters.", nameof(title));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(term.Length, PhotoLimits.MaxTitleLength, nameof(title));

        var rows = await reader.SearchAsync(term, after, limit + 1, cancellationToken); // one extra: is there an older page?
        var items = rows.Take(limit).ToList();

        return new FeedPage(items, rows.Count > limit ? FeedCursor.After(ToEntry(items[^1])) : null);
    }

    private static FeedEntry ToEntry(FeedItem item) => new(item.PhotoId, FeedOrdering.ScoreOf(item.CreatedAt));
}
