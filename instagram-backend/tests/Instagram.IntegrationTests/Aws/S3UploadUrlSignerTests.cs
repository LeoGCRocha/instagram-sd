using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Instagram.Domain;
using Instagram.Infrastructure.Aws;

namespace Instagram.IntegrationTests.Aws;

/// <summary>Proves the signed URL actually works against the emulator, not just that it looks right.</summary>
public sealed class S3UploadUrlSignerTests : IClassFixture<FlociFixture>, IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    private readonly FlociFixture _aws;
    private readonly string _bucket = $"photos-{Guid.NewGuid():N}"[..20];
    private readonly AmazonS3Client _signingClient;
    private readonly S3UploadUrlSigner _signer;

    public S3UploadUrlSignerTests(FlociFixture aws)
    {
        _aws = aws;
        _signingClient = new AmazonS3Client(
            new BasicAWSCredentials("test", "test"),
            new AmazonS3Config { ServiceURL = aws.Endpoint, AuthenticationRegion = aws.Region, ForcePathStyle = true });
        _signer = new S3UploadUrlSigner(_signingClient, new S3UploadOptions(_bucket, Ttl), TimeProvider.System);
    }

    public async Task InitializeAsync() => await _aws.S3.PutBucketAsync(_bucket);

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _signingClient.Dispose();

    [Fact]
    public async Task Put_with_the_declared_content_type_stores_the_object_at_the_photo_key()
    {
        var photo = NewPhoto("image/png", size: 4);

        var upload = _signer.SignPut(photo);
        var response = await PutAsync(upload.Url, "image/png", [1, 2, 3, 4]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await _aws.S3.GetObjectMetadataAsync(_bucket, photo.ObjectKey);
        Assert.Equal(4, stored.ContentLength);
    }

    [Fact]
    public async Task Put_with_another_content_type_is_rejected()
    {
        var upload = _signer.SignPut(NewPhoto("image/png", size: 3));

        var response = await PutAsync(upload.Url, "image/jpeg", [1, 2, 3]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Url_pointed_at_another_key_is_rejected()
    {
        var photo = NewPhoto("image/png", size: 3);
        var upload = _signer.SignPut(photo);
        var tampered = new Uri(upload.Url.ToString().Replace(photo.Id.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal));

        var response = await PutAsync(tampered, "image/png", [1, 2, 3]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void Url_follows_the_endpoint_scheme_and_reports_its_expiry()
    {
        var before = DateTimeOffset.UtcNow;

        var upload = _signer.SignPut(NewPhoto("image/png", size: 3));

        Assert.Equal(Uri.UriSchemeHttp, upload.Url.Scheme); // the SDK would presign https by default
        // The SDK rounds the remaining lifetime up to whole seconds, so 600 or 601 depending on sub-second timing.
        var expires = int.Parse(
            System.Text.RegularExpressions.Regex.Match(upload.Url.Query, @"X-Amz-Expires=(\d+)").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(expires, 600, 601);
        Assert.InRange(upload.ExpiresAt, before + Ttl - TimeSpan.FromSeconds(5), DateTimeOffset.UtcNow + Ttl);
    }

    private static Photo NewPhoto(string contentType, long size) =>
        Photo.Create(Guid.CreateVersion7(), "sunset", null, contentType, size, TimeProvider.System);

    private static async Task<HttpResponseMessage> PutAsync(Uri url, string contentType, byte[] bytes)
    {
        using var http = new HttpClient();
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new(contentType);
        return await http.PutAsync(url, content);
    }
}
