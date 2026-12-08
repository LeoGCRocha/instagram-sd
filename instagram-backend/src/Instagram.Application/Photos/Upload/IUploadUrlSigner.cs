using Instagram.Domain;

namespace Instagram.Application.Photos.Upload;

/// <summary>A pre-signed PUT the client uses to send the bytes straight to object storage.</summary>
public sealed record PresignedUpload(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>
/// Signs a PUT for <see cref="Photo.ObjectKey"/>. Local computation (no network call), so it is cheap to re-sign on
/// every replay instead of storing URLs. The S3 adapter comes later (floci presign rules in AGENTS.md).
/// </summary>
public interface IUploadUrlSigner
{
    PresignedUpload SignPut(Photo photo);
}
