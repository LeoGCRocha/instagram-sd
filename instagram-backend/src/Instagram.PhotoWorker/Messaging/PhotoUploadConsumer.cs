using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Instagram.Infrastructure.Messaging;

namespace Instagram.PhotoWorker.Messaging;

public sealed class PhotoUploadWorkerConsumer : SqsConsumer
{
    private readonly DbSet<Photo> _photoContext;

    public PhotoUploadWorkerConsumer(IAmazonSQS sqs, SqsConsumerOptions options, ILogger logger,
        DbSet<Photo> photoContext) : base(sqs, options, logger)
    {
        _photoContext = photoContext;
    }

    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        // rps does not need to do a bulk operation since we're talking about 30 photos per second in spikes
        var payload = JsonSerializer.Deserialize(message.Body, S3EventJsonContext.Default.S3EventNotification)?.Records?.FirstOrDefault();
        if (payload is null)
            throw new ArgumentException("Invalid record received."); // @claude: improve this

        var entity = await _photoContext.FirstOrDefaultAsync(f => f.Status == PhotoStatus.Uploaded && f.ObjectKey == payload.S3.Item.Key,
            cancellationToken: cancellationToken);

        if (entity is null)
            throw new ArgumentException("Entity not found"); // @claude: improve this

        // @claude <we're missing the Redis scaffold>

        entity.SetStatus(PhotoStatus.Uploaded);
    }
}
