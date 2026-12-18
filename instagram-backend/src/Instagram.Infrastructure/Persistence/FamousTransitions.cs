using System.Text.Json;
using Instagram.Application.Follows;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

public sealed class FamousTransitions(IDbContextFactory<InstagramDbContext> contexts, TimeProvider time) : IFamousTransitions
{
    public async Task<bool> TryMarkFamousAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var message = OutboxMessage.Create(
            OutboxMessageTypes.BecameFamous,
            JsonSerializer.Serialize(new BecameFamous(accountId), BecameFamousJsonContext.Default.BecameFamous),
            time.GetUtcNow());
        var threshold = FamousPolicy.FollowerThreshold;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // One statement: the flip and its event commit together. Concurrent callers queue on the row lock, re-check the
        // WHERE against the committed row, see is_famous = true and flip nothing, so only one call writes the event.
        var rows = await db.Database.ExecuteSqlAsync(
            $"""
            WITH flipped AS (
                UPDATE users
                SET is_famous = true
                WHERE id = {accountId}
                  AND NOT is_famous
                  AND follower_count >= {threshold}
                RETURNING id
            )
            INSERT INTO outbox_messages (id, type, payload, created_at, trace_parent)
            SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}, {message.TraceParent}
            FROM flipped
            """,
            cancellationToken);

        return rows == 1;
    }

    public async Task<bool> TryMarkNormalAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var message = OutboxMessage.Create(
            OutboxMessageTypes.BecameNormal,
            JsonSerializer.Serialize(new BecameNormal(accountId), BecameNormalJsonContext.Default.BecameNormal),
            time.GetUtcNow());
        var threshold = FamousPolicy.ReturnToNormalThreshold;

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        // Mirror of the flip up: one statement, only the call that flips writes the event.
        var rows = await db.Database.ExecuteSqlAsync(
            $"""
            WITH flipped AS (
                UPDATE users
                SET is_famous = false
                WHERE id = {accountId}
                  AND is_famous
                  AND follower_count < {threshold}
                RETURNING id
            )
            INSERT INTO outbox_messages (id, type, payload, created_at, trace_parent)
            SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}, {message.TraceParent}
            FROM flipped
            """,
            cancellationToken);

        return rows == 1;
    }
}
