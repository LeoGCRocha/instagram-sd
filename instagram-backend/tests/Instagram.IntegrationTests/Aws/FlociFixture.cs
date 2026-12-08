using Amazon.Runtime;
using Amazon.S3;
using Amazon.SQS;
using Floci.Testcontainers.Aws;

namespace Instagram.IntegrationTests.Aws;

/// <summary>One emulator container shared by every test in a class.</summary>
public sealed class FlociFixture : IAsyncLifetime
{
    private readonly FlociContainer _floci = new FlociBuilder("floci/floci:latest")
        .WithEnvironment("FLOCI_AUTH_VALIDATE_SIGNATURES", "true") // reject forged pre-signed URLs like AWS
        .Build();

    public IAmazonS3 S3 { get; private set; } = null!;
    public IAmazonSQS Sqs { get; private set; } = null!;
    public string Endpoint => _floci.GetEndpoint();
    public string Region => _floci.Region;

    public async Task InitializeAsync()
    {
        await _floci.StartAsync();

        var credentials = new BasicAWSCredentials("test", "test");
        var endpoint = _floci.GetEndpoint();

        S3 = new AmazonS3Client(credentials, new AmazonS3Config
        {
            ServiceURL = endpoint,
            AuthenticationRegion = _floci.Region,
            ForcePathStyle = true,
        });
        Sqs = new AmazonSQSClient(credentials, new AmazonSQSConfig
        {
            ServiceURL = endpoint,
            AuthenticationRegion = _floci.Region,
        });
    }

    public async Task DisposeAsync()
    {
        S3?.Dispose();
        Sqs?.Dispose();
        await _floci.DisposeAsync();
    }
}
