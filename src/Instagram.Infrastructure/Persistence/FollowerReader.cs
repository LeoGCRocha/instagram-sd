using Instagram.Application.Feeds;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

public sealed class FollowerReader(IDbContextFactory<InstagramDbContext> contexts) : IFollowerReader
{
    // Keyset on follower_id. The index (following_id, follower_id) holds both columns in this order, so the page
    // is an index-only range scan that starts exactly after the cursor, however deep it is. Do not use OFFSET.
    public async Task<IReadOnlyList<Guid>> GetFollowerPageAsync(
        Guid accountId, Guid? afterFollowerId, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        var query = afterFollowerId is { } after
            ? db.Database.SqlQuery<Guid>($"""
                SELECT follower_id AS "Value" FROM user_follows
                WHERE following_id = {accountId} AND follower_id > {after}
                ORDER BY follower_id
                LIMIT {pageSize}
                """)
            : db.Database.SqlQuery<Guid>($"""
                SELECT follower_id AS "Value" FROM user_follows
                WHERE following_id = {accountId}
                ORDER BY follower_id
                LIMIT {pageSize}
                """);

        return await query.ToListAsync(cancellationToken);
    }
}
