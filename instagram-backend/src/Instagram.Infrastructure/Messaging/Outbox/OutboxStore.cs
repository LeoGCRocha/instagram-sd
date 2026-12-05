using System.Runtime.ExceptionServices;
using Instagram.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Messaging.Outbox;

public sealed class OutboxStore(IDbContextFactory<InstagramDbContext> contexts, TimeProvider time) : IOutboxStore
{
    private static readonly TimeSpan CommitGracePeriod = TimeSpan.FromSeconds(5);

    public async Task<int> DispatchPendingAsync(
        int batchSize, Func<OutboxMessage, CancellationToken, Task> dispatch, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        ArgumentNullException.ThrowIfNull(dispatch);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // FOR UPDATE SKIP LOCKED: concurrent relays claim disjoint rows. Do not compose further LINQ on this query.
        var batch = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE processed_at IS NULL
                ORDER BY created_at, id
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var dispatched = 0;
        Exception? failure = null;
        try
        {
            foreach (var message in batch)
            {
                await dispatch(message, cancellationToken);
                message.MarkProcessed(time.GetUtcNow());
                dispatched++;
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        if (dispatched > 0)
        {
            // Not tied to the caller's token: what was already published must be recorded, even on shutdown.
            using var grace = new CancellationTokenSource(CommitGracePeriod);
            await db.SaveChangesAsync(grace.Token);
            await transaction.CommitAsync(grace.Token);
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return dispatched;
    }

    public async Task<int> DeleteProcessedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
