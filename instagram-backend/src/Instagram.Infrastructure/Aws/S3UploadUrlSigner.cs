using Amazon.S3;
using Amazon.S3.Model;
using Instagram.Application.Photos.Upload;
using Instagram.Domain;

namespace Instagram.Infrastructure.Aws;

/// <summary>
/// Signs a SigV4 PUT for the photo's object key. Pure computation over the credentials: no network call, so replays
/// re-sign instead of storing URLs.
/// <para>
/// <paramref name="client"/> must be built with the endpoint the CLIENT (browser) will call, because the URL embeds
/// it. Locally that is <c>http://localhost:4566</c> with <c>ForcePathStyle</c>; on AWS it is the regional endpoint.
/// </para>
/// <para>
/// Content-Type is signed, so S3 rejects a PUT with any other type (403): free validation of the declared type.
/// Content-Length cannot be pinned by a pre-signed PUT; <see cref="Photo.EvaluateUpload"/> checks the stored size.
/// </para>
/// </summary>
public sealed class S3UploadUrlSigner(IAmazonS3 client, S3UploadOptions options, TimeProvider time) : IUploadUrlSigner
{
    // The SDK presigns https by default; follow the client's endpoint so a local http endpoint gets an http URL.
    private readonly Protocol _protocol =
        client.Config.ServiceURL?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP
            : Protocol.HTTPS;

    public PresignedUpload SignPut(Photo photo)
    {
        ArgumentNullException.ThrowIfNull(photo);

        var expiresAt = time.GetUtcNow().Add(options.UrlTtl);
        var url = client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = options.Bucket,
            Key = photo.ObjectKey,
            Verb = HttpVerb.PUT,
            ContentType = photo.ContentType,
            Expires = expiresAt.UtcDateTime,
            Protocol = _protocol,
        });

        return new PresignedUpload(new Uri(url), expiresAt);
    }
}
