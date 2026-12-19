using Dapper;
using Instagram.Application.Feeds;
using Instagram.Application.Photos.Search;
using Instagram.Domain;
using Npgsql;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Title search over the GIN trigram index (<c>gin_trgm_ops</c>): <c>ILIKE '%term%'</c> is served by it for terms of
/// three or more characters. Keyset on <c>(created_at, id)</c> like the feed, so a page costs the same at any depth.
/// The caller's text is a parameter, never concatenated, and LIKE wildcards in it are escaped to plain characters.
/// </summary>
public sealed class PhotoSearchReader(NpgsqlDataSource dataSource) : IPhotoSearchReader
{
    private sealed record Row(Guid Id, Guid OwnerId, string Title, string? Description, DateTime CreatedAt);

    private const string FirstPageSql = """
        SELECT id, owner_id AS OwnerId, title, description, created_at AS CreatedAt
        FROM photos
        WHERE status = 'Uploaded'
          AND title ILIKE @pattern ESCAPE '\'
        ORDER BY created_at DESC, id DESC
        LIMIT @limit
        """;

    private const string NextPageSql = """
        SELECT id, owner_id AS OwnerId, title, description, created_at AS CreatedAt
        FROM photos
        WHERE status = 'Uploaded'
          AND title ILIKE @pattern ESCAPE '\'
          AND (created_at, id) < (@cursorCreatedAt, @cursorId)
        ORDER BY created_at DESC, id DESC
        LIMIT @limit
        """;

    public async Task<IReadOnlyList<FeedItem>> SearchAsync(
        string title, FeedCursor? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var pattern = $"%{Escape(title)}%";
        var command = after is { } cursor
            ? new CommandDefinition(
                NextPageSql,
                new { pattern, limit, cursorCreatedAt = FeedOrdering.CreatedAtOf(cursor.Score), cursorId = cursor.PhotoId },
                cancellationToken: cancellationToken)
            : new CommandDefinition(FirstPageSql, new { pattern, limit }, cancellationToken: cancellationToken);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<Row>(command);

        return
        [
            .. rows.Select(r => new FeedItem(
                r.Id, r.OwnerId, r.Title, r.Description, new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc)))),
        ];
    }

    private static string Escape(string term) =>
        term.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
