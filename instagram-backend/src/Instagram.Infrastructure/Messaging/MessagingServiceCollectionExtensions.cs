using Instagram.Application.Photos;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.Infrastructure.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>Registers the SQS publisher. The host registers the <c>IAmazonSQS</c> client itself.</summary>
    public static IServiceCollection AddPhotoUploadedPublisher(this IServiceCollection services, string feedAggregatorQueueUrl)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(feedAggregatorQueueUrl);

        services.AddSingleton(new PhotoUploadedPublisherOptions(feedAggregatorQueueUrl));
        services.AddSingleton<IPhotoUploadedPublisher, SqsPhotoUploadedPublisher>();

        return services;
    }
}
