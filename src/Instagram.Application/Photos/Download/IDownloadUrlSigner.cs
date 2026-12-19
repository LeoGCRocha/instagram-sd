using Instagram.Domain;

namespace Instagram.Application.Photos.Download;

/// <summary>A pre-signed GET the client uses to fetch the bytes straight from object storage.</summary>
public sealed record PresignedDownload(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>Signs a GET for <see cref="Photo.ObjectKey"/>. Local computation, like <c>IUploadUrlSigner</c>: nothing is stored.</summary>
public interface IDownloadUrlSigner
{
    PresignedDownload SignGet(Photo photo);
}
