using Amazon.Runtime;
using Amazon.SQS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
}
