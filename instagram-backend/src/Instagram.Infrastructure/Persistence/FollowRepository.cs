using System.Text.Json;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Instagram.Application.Follows;

namespace Instagram.Infrastructure.Persistence;

public sealed class FollowRepository(IDbContextFactory<InstagramDbContext> contexts, TimeProvider time) : IFollowRepository
{
    public async Task<FollowWriteResult> TryFollowAsync(
        Guid followerId, Guid followingId, FollowChanged announcement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        var message = OutboxMessage.Create(
            OutboxMessageTypes.FollowChanged,
            JsonSerializer.Serialize(announcement, FollowChangedJsonContext.Default.FollowChanged),
            time.GetUtcNow());

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        try
        {
            // One statement is atomic on its own: edge, count and event commit together or not at all.
            // An empty "inserted" (repeat or race loser) makes the count update and the outbox insert write nothing.
            var rows = await db.Database.ExecuteSqlAsync(
                $"""
                WITH inserted AS (
                    INSERT INTO user_follows (follower_id, following_id, created_at)
                    VALUES ({followerId}, {followingId}, {announcement.OccurredAt})
                    ON CONFLICT (follower_id, following_id) DO NOTHING
                    RETURNING following_id
                ),
                counted AS (
                    UPDATE users u
                    SET follower_count = u.follower_count + 1
                    WHERE EXISTS (SELECT 1 FROM inserted)
                      AND u.id = {followingId}
                )
                INSERT INTO outbox_messages (id, type, payload, created_at, trace_parent)
                SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}, {message.TraceParent}
                FROM inserted
                """,
                cancellationToken);

            return rows == 1 ? FollowWriteResult.Followed : FollowWriteResult.AlreadyFollowing;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return FollowWriteResult.UserNotFound;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return FollowWriteResult.UserNotFound; // raw SQL (ExecuteSql/SqlQuery) surfaces the Npgsql exception directly
        }
    }

    public async Task<UnfollowWriteResult> TryUnfollowAsync(
        Guid followerId, Guid followingId, FollowChanged announcement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        var message = OutboxMessage.Create(
            OutboxMessageTypes.FollowChanged,
            JsonSerializer.Serialize(announcement, FollowChangedJsonContext.Default.FollowChanged),
            time.GetUtcNow());

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Mirror of TryFollowAsync. No FK error is possible: an unknown account simply deletes nothing.
        var rows = await db.Database.ExecuteSqlAsync(
            $"""
            WITH deleted AS (
                DELETE FROM user_follows
                WHERE follower_id = {followerId} AND following_id = {followingId}
                RETURNING following_id
            ),
            counted AS (
                UPDATE users u
                SET follower_count = u.follower_count - 1
                FROM deleted d
                WHERE u.id = d.following_id
            )
            INSERT INTO outbox_messages (id, type, payload, created_at, trace_parent)
            SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}, {message.TraceParent}
            FROM deleted
            """,
            cancellationToken);

        return rows == 1 ? UnfollowWriteResult.Unfollowed : UnfollowWriteResult.NotFollowing;
    }
}
