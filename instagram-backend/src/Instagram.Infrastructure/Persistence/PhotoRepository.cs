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

    public async Task<bool> TryMarkUploadedAsync(
        Guid photoId, DateTimeOffset uploadedAt, PhotoUploaded announcement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        var message = OutboxMessage.Create(
            OutboxMessageTypes.PhotoUploaded,
            JsonSerializer.Serialize(announcement, PhotoUploadedJsonContext.Default.PhotoUploaded),
            time.GetUtcNow());

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Database.ExecuteSqlAsync(
            $"""
            WITH confirmed AS (
                UPDATE photos
                SET status = {nameof(PhotoStatus.Uploaded)}, uploaded_at = {uploadedAt}
                WHERE id = {photoId} AND status = {nameof(PhotoStatus.Pending)}
                RETURNING id
            )
            INSERT INTO outbox_messages (id, type, payload, created_at)
            SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}
            FROM confirmed
            """,
            cancellationToken);

        return rows == 1;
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
