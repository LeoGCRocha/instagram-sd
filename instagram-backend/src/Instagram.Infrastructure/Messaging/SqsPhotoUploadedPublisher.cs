using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Photos;

namespace Instagram.Infrastructure.Messaging;

public sealed class SqsPhotoUploadedPublisher(IAmazonSQS sqs, PhotoUploadedPublisherOptions options) : IPhotoUploadedPublisher
{
    public async Task PublishAsync(PhotoUploaded message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        await sqs.SendMessageAsync(
            new SendMessageRequest
            {
                QueueUrl = options.QueueUrl,
                MessageBody = JsonSerializer.Serialize(message, PhotoUploadedJsonContext.Default.PhotoUploaded),
            },
            cancellationToken);
    }
}
