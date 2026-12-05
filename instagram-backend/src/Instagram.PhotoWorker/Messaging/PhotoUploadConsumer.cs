using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Instagram.Infrastructure.Messaging;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace Instagram.PhotoWorker.Messaging;

public sealed class PhotoUploadWorkerConsumer : SqsConsumer
{
    private readonly DbSet<Photo> _photoContext;
    private readonly IDatabase _redis;

    public PhotoUploadWorkerConsumer(IAmazonSQS sqs, SqsConsumerOptions options, ILogger logger,
        DbSet<Photo> photoContext, IConnectionMultiplexer redis) : base(sqs, options, logger)
    {
        _photoContext = photoContext;
        _redis = redis.GetDatabase();
    }

    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        // <<RPS>> does not need to do a bulk operation since we're talking about 30 photos per second in spikes
        var payload = JsonSerializer.Deserialize(message.Body, S3EventJsonContext.Default.S3EventNotification)?.Records?.FirstOrDefault();
        if (payload is null)
            return; // <s3>:TestEvent has no Records: nothing to process, and returning acks (deletes) it instead of retrying 5 times into the DLQ

        var entity = await _photoContext.FirstOrDefaultAsync(f => f.Status == PhotoStatus.Uploaded && f.ObjectKey == payload.S3.Item.Key,
            cancellationToken: cancellationToken);

        if (entity is null)
            // Throwing keeps the evidence: SQS retries with backoff, then parks the message in the DLQ with its key and id.
            throw new InvalidOperationException(
                $"No photo found for object key '{payload.S3.Item.Key}' (SQS message {message.MessageId}).");



        entity.SetStatus(PhotoStatus.Uploaded);
    }
}
