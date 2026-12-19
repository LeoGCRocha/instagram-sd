using Instagram.Application.Maintenance;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Batched maintenance statements. Each picks its victims with <c>FOR UPDATE SKIP LOCKED</c> in a sub-select, so several
/// replicas split the work instead of blocking each other, and a batch is one short statement. The Pending sweep is
/// served by the partial index <c>ix_photos_created_at_pending</c>; the request sweep by <c>ix_photo_upload_requests_created_at</c>.
/// </summary>
public sealed class PhotoHousekeeping(IDbContextFactory<InstagramDbContext> contexts) : IPhotoHousekeeping
{
    public async Task<int> ExpirePendingPhotosAsync(
        DateTimeOffset createdBefore, string reason, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var cutoff = createdBefore.ToUniversalTime();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE photos
            SET status = 'Error', failure_reason = {reason}
            WHERE status = 'Pending'
              AND id IN (SELECT id
                         FROM photos
                         WHERE status = 'Pending' AND created_at < {cutoff}
                         ORDER BY created_at
                         LIMIT {batchSize}
                         FOR UPDATE SKIP LOCKED)
            """,
            cancellationToken);
    }

    public async Task<int> DeleteUploadRequestsAsync(DateTimeOffset createdBefore, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        var cutoff = createdBefore.ToUniversalTime();
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM photo_upload_requests
            WHERE (owner_id, idempotency_key) IN (SELECT owner_id, idempotency_key
                                                  FROM photo_upload_requests
                                                  WHERE created_at < {cutoff}
                                                  ORDER BY created_at
                                                  LIMIT {batchSize}
                                                  FOR UPDATE SKIP LOCKED)
            """,
            cancellationToken);
    }
}
