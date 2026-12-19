using System.Text.Json;
using Instagram.Application.Photos;
using Instagram.Application.Photos.Upload;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Singleton-safe: every method is a single statement (or one transaction) on its own short-lived context from the
/// pooled factory, so concurrent handlers never share a DbContext (which is not thread-safe) and no scope is needed.
/// </summary>
public sealed class PhotoRepository(IDbContextFactory<InstagramDbContext> contexts, TimeProvider time) : IPhotoRepository
{
    public async Task<Photo?> FindByIdAsync(Guid photoId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Photos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId, cancellationToken);
    }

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
            INSERT INTO outbox_messages (id, type, payload, created_at, trace_parent)
            SELECT {message.Id}, {message.Type}, {message.Payload}, {message.CreatedAt}, {message.TraceParent}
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

    public async Task<CreatePendingResult> CreatePendingAsync(
        Photo photo, PhotoUploadRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);
        ArgumentNullException.ThrowIfNull(request);

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        try
        {
            var rows = await db.Database.SqlQuery<Guid>(
                $"""
                WITH req AS (
                    INSERT INTO photo_upload_requests (owner_id, idempotency_key, photo_id, created_at)
                    VALUES ({request.OwnerId}, {request.IdempotencyKey}, {photo.Id}, {request.CreatedAt})
                    ON CONFLICT (owner_id, idempotency_key) DO NOTHING
                    RETURNING photo_id
                )
                INSERT INTO photos (id, owner_id, title, description, object_key, content_type, size_bytes, status, created_at)
                SELECT req.photo_id, {photo.OwnerId}, {photo.Title}, {photo.Description}, {photo.ObjectKey},
                       {photo.ContentType}, {photo.SizeBytes}, {photo.Status.ToString()}, {photo.CreatedAt}
                FROM req -- 0 rows when the key conflicted, so no photo is inserted
                RETURNING id AS "Value"
                """
            ).ToListAsync(cancellationToken);

            if (rows.Count == 1) // No conflicts
                return new CreatePendingResult(CreatePendingStatus.Created, photo);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return new CreatePendingResult(CreatePendingStatus.OwnerNotFound, null);
        }

        // Lost the race, conflict has happened
        var winner = await db.Set<PhotoUploadRequest>()
            .Where(r => r.OwnerId == request.OwnerId && r.IdempotencyKey == request.IdempotencyKey)
            .Join(db.Photos, r => r.PhotoId, p => p.Id, (_, p) => p)
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        return new CreatePendingResult(CreatePendingStatus.KeyAlreadyUsed, winner);
    }
}
