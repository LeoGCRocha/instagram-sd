using Microsoft.Extensions.DependencyInjection;

namespace Instagram.Infrastructure.Messaging;

public static class SqsConsumerServiceCollectionExtensions
{
    /// <summary>
    /// Runs <typeparamref name="TConsumer"/> as a hosted service on <paramref name="queueUrl"/>. The consumer's other
    /// constructor parameters (the SQS client, its logger, its handler) come from the container, so each queue is one line.
    /// </summary>
    public static IServiceCollection AddSqsConsumer<TConsumer>(
        this IServiceCollection services, string queueUrl)
        where TConsumer : SqsConsumer
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(queueUrl);

        return services.AddHostedService(sp =>
            ActivatorUtilities.CreateInstance<TConsumer>(sp, new SqsConsumerOptions { QueueUrl = queueUrl }));
    }
}
