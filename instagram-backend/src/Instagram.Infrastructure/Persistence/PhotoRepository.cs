using System.Text.Json;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Singleton-safe: every method is a single statement (or one transaction) on its own short-lived context from the
/// pooled factory, so concurrent handlers never share a DbContext (which is not thread-safe) and no scope is needed.
/// </summary>
public sealed class PhotoRepository(IDbContextFactory<InstagramDbContext> contexts, TimeProvider time) : IPhotoRepository
{
    public async Task<Photo?> FindByObjectKeyAsync(string objectKey, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Photos.AsNoTracking().FirstOrDefaultAsync(p => p.ObjectKey == objectKey, cancellationToken);
    }

    // The status guard lives in the WHERE clause, so the check and the write are one atomic statement.
    public async Task<bool> TryMarkUploadedAsync(
        Guid photoId, DateTimeOffset uploadedAt, PhotoUploaded announcement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Single atomic update can be used to avoid round-trips and race conditions
        var rows = await db.Photos
            .Where(p => p.Id == photoId && p.Status == PhotoStatus.Pending)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, PhotoStatus.Uploaded)
                    .SetProperty(p => p.UploadedAt, uploadedAt),
                cancellationToken);

        if (rows != 1)
        {
            return false; // someone else confirmed it: leaving the scope rolls back, so no second event exists
        }

        // Same transaction: the photo and its announcement commit together or not at all.
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxMessageTypes.PhotoUploaded,
            JsonSerializer.Serialize(announcement, PhotoUploadedJsonContext.Default.PhotoUploaded),
            time.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> TryMarkFailedAsync(Guid photoId, string reason, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        // Single atomic update can be used to avoid round-trips and race conditions.
        // With this we can avoid an optimist concurrency control with version or timestamp
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Photos
            .Where(p => p.Id == photoId && p.Status == PhotoStatus.Pending)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, PhotoStatus.Error)
                    .SetProperty(p => p.FailureReason, reason.Trim()),
                cancellationToken);

        return rows == 1;
    }
}
