using System.Globalization;
using Amazon.Runtime;
using Amazon.S3;
using Instagram.Application.Photos.Download;
using Instagram.Application.Photos.Upload;
using Amazon.SQS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Instagram.Infrastructure.Aws;

public static class AwsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the SQS client. With <c>Aws:ServiceUrl</c> set (local floci or LocalStack) it targets that endpoint with
    /// dummy credentials; without it, it uses the default region and credentials chain of real AWS.
    /// </summary>
    public static IServiceCollection AddSqsClient(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var serviceUrl = configuration["Aws:ServiceUrl"];
        var region = configuration["Aws:Region"] ?? "us-east-1";

        services.AddSingleton<IAmazonSQS>(_ => string.IsNullOrWhiteSpace(serviceUrl)
            ? new AmazonSQSClient()
            : new AmazonSQSClient(
                new BasicAWSCredentials("test", "test"),
                new AmazonSQSConfig { ServiceURL = serviceUrl, AuthenticationRegion = region }));

        return services;
    }

    /// <summary>
    /// Registers the pre-signed upload and download signers (one shared S3 client). Its S3 client is private to the signer because the URL embeds the
    /// client's endpoint: <c>Aws:PublicServiceUrl</c> (what the browser can reach) wins over <c>Aws:ServiceUrl</c>
    /// (what the backend uses, which inside compose may be a container host name). With neither set, real AWS.
    /// Needs <c>S3:Bucket</c>; <c>S3:UploadUrlTtl</c> is optional (TimeSpan, default 10 minutes).
    /// </summary>
    public static IServiceCollection AddS3UploadSigner(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var bucket = configuration["S3:Bucket"];
        if (string.IsNullOrWhiteSpace(bucket))
        {
            throw new InvalidOperationException("S3:Bucket is required.");
        }

        var ttlSetting = configuration["S3:UploadUrlTtl"];
        var ttl = string.IsNullOrWhiteSpace(ttlSetting)
            ? S3UploadOptions.DefaultUrlTtl
            : TimeSpan.Parse(ttlSetting, CultureInfo.InvariantCulture);

        var publicUrl = configuration["Aws:PublicServiceUrl"] ?? configuration["Aws:ServiceUrl"];
        var region = configuration["Aws:Region"] ?? "us-east-1";

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new S3UploadOptions(bucket, ttl));
        services.AddSingleton(_ => new S3PresignClient(string.IsNullOrWhiteSpace(publicUrl)
            ? new AmazonS3Client()
            : new AmazonS3Client(
                new BasicAWSCredentials("test", "test"),
                new AmazonS3Config { ServiceURL = publicUrl, AuthenticationRegion = region, ForcePathStyle = true })));
        services.AddSingleton<IUploadUrlSigner>(sp => new S3UploadUrlSigner(
            sp.GetRequiredService<S3PresignClient>().Client, sp.GetRequiredService<S3UploadOptions>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IDownloadUrlSigner>(sp => new S3DownloadUrlSigner(
            sp.GetRequiredService<S3PresignClient>().Client, sp.GetRequiredService<S3UploadOptions>(), sp.GetRequiredService<TimeProvider>()));

        return services;
    }

    /// <summary>Owns the signing client so the container disposes it; the signers share it.</summary>
    private sealed class S3PresignClient(IAmazonS3 client) : IDisposable
    {
        public IAmazonS3 Client { get; } = client;

        public void Dispose() => Client.Dispose();
    }
}
