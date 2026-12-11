using Instagram.Application.Feeds;
using Instagram.Domain;
using Npgsql;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// OWNER IMPLEMENTS with Dapper over the shared <see cref="NpgsqlDataSource"/> (the one hot query meant for Dapper).
/// Keep it bounded (LIMIT), parameterized, and index-served; run EXPLAIN and record it in TODO step 6.
/// </summary>
public sealed class FeedPhotoReader(NpgsqlDataSource dataSource) : IFeedPhotoReader
{
    public Task<IReadOnlyList<FeedEntry>> GetPageAsync(
        Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        _ = dataSource;
        throw new NotImplementedException();
    }

    public Task<IReadOnlyList<FeedItem>> GetItemsAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
