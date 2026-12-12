using Dapper;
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
    /// <summary>Only what a page entry needs: the id and the creation time (the score is derived from it).</summary>
    private sealed record EntryRow(Guid Id, DateTime CreatedAt);

    // Newest photos of every account the user follows. CROSS JOIN LATERAL runs the inner query once per followed
    // account, so its ORDER BY ... LIMIT applies PER ACCOUNT and each account costs one short seek on the partial index
    // (owner_id, created_at DESC, id DESC) WHERE status = 'Uploaded'. The final ORDER BY / LIMIT cuts the merged rows.
    // Keep "status = 'Uploaded'" identical to the index predicate, or the partial index is not used.
    private const string FirstPageSql = """
        SELECT p.id, p.created_at AS CreatedAt
        FROM user_follows f
        CROSS JOIN LATERAL (
            SELECT pho.id, pho.created_at
            FROM photos pho
            WHERE pho.owner_id = f.following_id
              AND pho.status = 'Uploaded'
            ORDER BY pho.created_at DESC, pho.id DESC
            LIMIT @limit
        ) p
        WHERE f.follower_id = @userId
        ORDER BY p.created_at DESC, p.id DESC
        LIMIT @limit
        """;

    // Same query plus the keyset condition: strictly OLDER than the cursor, because the feed is newest first.
    // The row comparison breaks ties on created_at by id. Two strings (not "@c IS NULL OR ...") keep the index usable.
    private const string NextPageSql = """
        SELECT p.id, p.created_at AS CreatedAt
        FROM user_follows f
        CROSS JOIN LATERAL (
            SELECT pho.id, pho.created_at
            FROM photos pho
            WHERE pho.owner_id = f.following_id
              AND pho.status = 'Uploaded'
              AND (pho.created_at, pho.id) < (@cursorCreatedAt, @cursorId)
            ORDER BY pho.created_at DESC, pho.id DESC
            LIMIT @limit
        ) p
        WHERE f.follower_id = @userId
        ORDER BY p.created_at DESC, p.id DESC
        LIMIT @limit
        """;

    public async Task<IReadOnlyList<FeedEntry>> GetPageAsync(
        Guid userId, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var command = after is { } cursor
            ? new CommandDefinition(
                NextPageSql,
                new { userId, limit, cursorCreatedAt = FeedOrdering.CreatedAtOf(cursor.Score), cursorId = cursor.PhotoId },
                cancellationToken: cancellationToken)
            : new CommandDefinition(FirstPageSql, new { userId, limit }, cancellationToken: cancellationToken);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<EntryRow>(command);

        // The SQL already returns newest first; the score is the creation time in microseconds (FeedOrdering).
        return
        [
            .. rows.Select(r => new FeedEntry(
                r.Id, FeedOrdering.ScoreOf(new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc))))),
        ];
    }

    /// <summary>
    /// Columns the query must return, matched to <see cref="PhotoRow"/> by name (case-insensitive) and by EXACT type.
    /// Dapper does not map snake_case, so alias each column (<c>owner_id AS OwnerId</c>). Npgsql reads timestamptz
    /// as <see cref="DateTime"/> (UTC), hence the conversion below.
    /// </summary>
    private sealed record PhotoRow(Guid Id, Guid OwnerId, string Title, string? Description, DateTime CreatedAt);

    private const string GetItemsSql = $"""
                                        SELECT id,
                                               owner_id    AS OwnerId,
                                               title,
                                               description,
                                               created_at  AS CreatedAt
                                        FROM photos
                                        WHERE id = ANY(@ids)
                                          AND status = 'Uploaded'
                                        """;

    public async Task<IReadOnlyList<FeedItem>> GetItemsAsync(
        IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photoIds);
        if (photoIds.Count == 0)
        {
            return [];
        }

        // The shared data source hands out a pooled connection; disposing returns it (PgBouncer: no session state).
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<PhotoRow>(new CommandDefinition(
            GetItemsSql, new { ids = photoIds.ToArray() }, cancellationToken: cancellationToken));

        // Order is unspecified by contract: the caller restores the merged order. Unknown ids are simply absent.
        return
        [
            .. rows.Select(r => new FeedItem(
                r.Id, r.OwnerId, r.Title, r.Description, new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc)))),
        ];
    }
}
