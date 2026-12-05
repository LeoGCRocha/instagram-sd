using Instagram.Domain;

namespace Instagram.Application.Photos;

public interface IPhotoRepository
{
    Task<Photo?> FindByObjectKeyAsync(string objectKey, CancellationToken cancellationToken);

    /// <summary>
    /// Pending to Uploaded as one conditional update (WHERE status = 'Pending').
    /// True when this call made the transition; false when the photo had already left Pending.
    /// </summary>
    Task<bool> TryMarkUploadedAsync(Guid photoId, DateTimeOffset uploadedAt, CancellationToken cancellationToken);

    /// <summary>Pending to Error with a reason, same conditional semantics as <see cref="TryMarkUploadedAsync"/>.</summary>
    Task<bool> TryMarkFailedAsync(Guid photoId, string reason, CancellationToken cancellationToken);
}
