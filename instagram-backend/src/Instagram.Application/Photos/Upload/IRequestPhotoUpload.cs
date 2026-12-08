namespace Instagram.Application.Photos.Upload;

/// <summary>
/// Creates a Pending photo and returns where to PUT its bytes. Idempotent per (owner, idempotency key):
/// a retry, even one racing the original, gets the same photo back and never creates a second one.
/// </summary>
public interface IRequestPhotoUpload
{
    Task<RequestPhotoUploadResult> ExecuteAsync(RequestPhotoUploadCommand command, CancellationToken cancellationToken);
}
