using Instagram.Application.Photos.Upload;
using Instagram.Domain;

namespace Instagram.Application.Photos;

public interface IPhotoRepository
{
    Task<Photo?> FindByIdAsync(Guid photoId, CancellationToken cancellationToken);

    Task<Photo?> FindByObjectKeyAsync(string objectKey, CancellationToken cancellationToken);

    /// <summary>
    /// Pending to Uploaded as one conditional update (WHERE status = 'Pending'). In the same transaction it records
    /// <paramref name="announcement"/> for publishing, so the photo cannot be confirmed without the event
    /// (and no event exists for a confirmation that did not happen).
    /// True when this call made the transition; false when the photo had already left Pending, and nothing is recorded.
    /// </summary>
    Task<bool> TryMarkUploadedAsync(
        Guid photoId, DateTimeOffset uploadedAt, PhotoUploaded announcement, CancellationToken cancellationToken);

    /// <summary>Pending to Error with a reason, same conditional semantics (no event is recorded).</summary>
    Task<bool> TryMarkFailedAsync(Guid photoId, string reason, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a new Pending <paramref name="photo"/> together with its idempotency <paramref name="request"/>.
    /// The unique (owner_id, idempotency_key) row is the arbiter when identical requests race: exactly one call returns
    /// <see cref="CreatePendingStatus.Created"/>; every other one returns <see cref="CreatePendingStatus.KeyAlreadyUsed"/>
    /// with the winner's photo and leaves NO extra photo row behind.
    /// </summary>
    Task<CreatePendingResult> CreatePendingAsync(Photo photo, PhotoUploadRequest request, CancellationToken cancellationToken);
}
