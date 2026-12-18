namespace Instagram.Application.Photos.Download;

public interface IGetPhotoDownload
{
    /// <summary>A signed GET for an Uploaded photo; <c>null</c> when the photo does not exist or is not Uploaded yet.</summary>
    Task<PresignedDownload?> ExecuteAsync(Guid photoId, CancellationToken cancellationToken);
}
