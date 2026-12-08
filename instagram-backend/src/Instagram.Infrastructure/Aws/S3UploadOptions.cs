namespace Instagram.Infrastructure.Aws;

/// <param name="Bucket">Bucket the photos go to (<c>S3:Bucket</c>).</param>
/// <param name="UrlTtl">How long a pre-signed PUT stays valid (<c>S3:UploadUrlTtl</c>, default 10 minutes).</param>
public sealed record S3UploadOptions(string Bucket, TimeSpan UrlTtl)
{
    public static readonly TimeSpan DefaultUrlTtl = TimeSpan.FromMinutes(10);
}
