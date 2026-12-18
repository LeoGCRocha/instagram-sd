using Instagram.Domain;

namespace Instagram.Application.Photos.Download;

public sealed class GetPhotoDownload(IPhotoRepository photos, IDownloadUrlSigner signer)
{
    /// <summary>A signed GET for an Uploaded photo; <c>null</c> when the photo does not exist or is not Uploaded yet.</summary>
    public async Task<PresignedDownload?> ExecuteAsync(Guid photoId, CancellationToken cancellationToken)
    {
        var photo = await photos.FindByIdAsync(photoId, cancellationToken);

        // A Pending or Error photo has no (trustworthy) object: never hand out a URL for it.
        return photo is { Status: PhotoStatus.Uploaded } ? signer.SignGet(photo) : null;
    }
}
