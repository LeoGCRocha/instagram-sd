using Dapper;
using Instagram.Application.Follows;
using Instagram.Domain;
using Npgsql;

namespace Instagram.Infrastructure.Persistence;

public sealed class AccountPhotoReader(NpgsqlDataSource dataSource) : IAccountPhotoReader
{
    private sealed record EntryRow(Guid Id, DateTime CreatedAt);

    // Keep "status = 'Uploaded'" identical to the partial index predicate or the index is not used.
    private const string NewestSql = """
        SELECT id, created_at AS CreatedAt
        FROM photos
        WHERE owner_id = @accountId AND status = 'Uploaded'
        ORDER BY created_at DESC, id DESC
        LIMIT @limit
        """;

    public async Task<IReadOnlyList<FeedEntry>> GetNewestAsync(Guid accountId, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<EntryRow>(
            new CommandDefinition(NewestSql, new { accountId, limit }, cancellationToken: cancellationToken));

        return
        [
            .. rows.Select(r => new FeedEntry(
                r.Id, FeedOrdering.ScoreOf(new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc))))),
        ];
    }
}
