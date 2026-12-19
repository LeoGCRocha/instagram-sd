using Amazon.S3;
using Amazon.S3.Model;
using Instagram.Application.Photos.Download;
using Instagram.Domain;

namespace Instagram.Infrastructure.Aws;

/// <summary>
/// Signs a SigV4 GET for the photo's object key. Same rules as <see cref="S3UploadUrlSigner"/>: pure computation, and the
/// client must carry the endpoint the browser can reach, because the URL embeds it.
/// </summary>
public sealed class S3DownloadUrlSigner(IAmazonS3 client, S3UploadOptions options, TimeProvider time) : IDownloadUrlSigner
{
    private readonly Protocol _protocol =
        client.Config.ServiceURL?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP
            : Protocol.HTTPS;

    public PresignedDownload SignGet(Photo photo)
    {
        ArgumentNullException.ThrowIfNull(photo);

        var expiresAt = time.GetUtcNow().Add(options.UrlTtl);
        var url = client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = options.Bucket,
            Key = photo.ObjectKey,
            Verb = HttpVerb.GET,
            Expires = expiresAt.UtcDateTime,
            Protocol = _protocol,
        });

        return new PresignedDownload(new Uri(url), expiresAt);
    }
}
