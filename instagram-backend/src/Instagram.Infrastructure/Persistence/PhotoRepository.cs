using Instagram.Application.Photos;
using Instagram.Domain;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Singleton-safe: every method is a single statement on its own short-lived context from the pooled factory,
/// so concurrent handlers never share a DbContext (which is not thread-safe) and no scope is needed.
/// </summary>
public sealed class PhotoRepository(IDbContextFactory<InstagramDbContext> contexts) : IPhotoRepository
{
    public async Task<Photo?> FindByObjectKeyAsync(string objectKey, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Photos.AsNoTracking().FirstOrDefaultAsync(p => p.ObjectKey == objectKey, cancellationToken);
    }

    // The status guard lives in the WHERE clause, so the check and the write are one atomic statement.
    public async Task<bool> TryMarkUploadedAsync(Guid photoId, DateTimeOffset uploadedAt, CancellationToken cancellationToken)
    {
        // Single atomic update can be used to avoid round-trips and race conditions
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await db.Photos
            .Where(p => p.Id == photoId && p.Status == PhotoStatus.Pending)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, PhotoStatus.Uploaded)
                    .SetProperty(p => p.UploadedAt, uploadedAt),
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
