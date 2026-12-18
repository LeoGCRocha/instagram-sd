namespace Instagram.Application.Maintenance;

public interface IPhotoHousekeeping
{
    /// <summary>
    /// Pending to Error for up to <paramref name="batchSize"/> photos created before <paramref name="createdBefore"/>.
    /// Conditional (<c>WHERE status = 'Pending'</c>) and skip-locked, so replays and concurrent replicas are harmless.
    /// Returns how many changed.
    /// </summary>
    Task<int> ExpirePendingPhotosAsync(DateTimeOffset createdBefore, string reason, int batchSize, CancellationToken cancellationToken);

    /// <summary>Deletes up to <paramref name="batchSize"/> idempotency rows created before <paramref name="createdBefore"/>. Returns how many.</summary>
    Task<int> DeleteUploadRequestsAsync(DateTimeOffset createdBefore, int batchSize, CancellationToken cancellationToken);
}
