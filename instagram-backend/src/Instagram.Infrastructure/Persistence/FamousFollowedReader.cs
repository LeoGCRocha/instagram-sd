using Instagram.Application.Follows;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>Served by the (follower_id, following_id) primary key, then a primary-key lookup per followed account.</summary>
public sealed class FamousFollowedReader(IDbContextFactory<InstagramDbContext> contexts) : IFamousFollowedReader
{
    public async Task<IReadOnlyList<Guid>> GetAsync(Guid userId, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await db.Database.SqlQuery<Guid>($"""
            SELECT f.following_id AS "Value"
            FROM user_follows f
            JOIN users u ON u.id = f.following_id
            WHERE f.follower_id = {userId} AND u.is_famous
            ORDER BY f.following_id
            LIMIT {limit}
            """).ToListAsync(cancellationToken);
    }
}
