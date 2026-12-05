using System.Net;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Photos;
using Instagram.Infrastructure.Messaging;

namespace Instagram.PhotoWorker.Messaging;

public sealed class PhotoUploadWorkerConsumer(
    IAmazonSQS sqs,
    SqsConsumerOptions options,
    ILogger<PhotoUploadWorkerConsumer> logger,
    IConfirmPhotoUpload confirmUpload) : SqsConsumer(sqs, options, logger)
{
    private const string ObjectCreatedPrefix = "ObjectCreated:";

    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        // <<RPS>> does not need to do a bulk operation since we're talking about 30 photos per second in spikes
        var records = JsonSerializer.Deserialize(message.Body, S3EventJsonContext.Default.S3EventNotification)?.Records;
        if (records is null)
            return; // <s3>:TestEvent has no Records: nothing to process, and returning acks (deletes) it instead of retrying 5 times into the DLQ

        foreach (var record in records.Where(r => r.EventName.StartsWith(ObjectCreatedPrefix, StringComparison.Ordinal)))
        {
            // S3 URL-encodes keys in events ('+' for a space), so decode before comparing with the stored key.
            var objectKey = WebUtility.UrlDecode(record.S3.Item.Key);

            var outcome = await confirmUpload.ExecuteAsync(objectKey, record.S3.Item.Size, cancellationToken);

            if (outcome == ConfirmUploadOutcome.PhotoNotFound)
                // Throwing keeps the evidence: SQS retries with backoff, then parks the message in the DLQ with its key and id.
                throw new InvalidOperationException(
                    $"No photo found for object key '{objectKey}' (SQS message {message.MessageId}).");
        }
    }
}
