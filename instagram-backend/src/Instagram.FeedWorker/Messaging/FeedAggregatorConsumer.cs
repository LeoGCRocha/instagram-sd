using Amazon.SQS;
using Amazon.SQS.Model;
using System.Text.Json;
using System.Diagnostics;
using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Infrastructure.Messaging;

namespace Instagram.FeedWorker.Messaging;

/// <summary>
/// Reads PhotoUploaded events and fans the photo out to the owner's followers' feeds in Redis.
/// Delivery is at least once and unordered; both are safe because every feed write is idempotent and ordered by score.
/// </summary>
public sealed partial class FeedAggregatorConsumer(
    IAmazonSQS sqs,
    SqsConsumerOptions options,
    ILogger<FeedAggregatorConsumer> logger,
    IFeedWindows feedWindows,
    IFamousAccountReader accounts,

    IFanOutToFollowers fanOut) : SqsConsumer(sqs, options, logger)
{
    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        // A body that is not a PhotoUploaded throws: SQS retries it, then parks it in the DLQ for inspection.
        var photo = JsonSerializer.Deserialize(message.Body, PhotoUploadedJsonContext.Default.PhotoUploaded)
            ?? throw new InvalidOperationException($"SQS message {message.MessageId} does not hold a PhotoUploaded event.");

        var started = Stopwatch.GetTimestamp();

        if (await accounts.IsFamousAsync(photo.OwnerId, cancellationToken))
            await feedWindows.AddToFamousWindowAsync(photo.OwnerId, photo, cancellationToken);
        else {
            var result = await fanOut.ExecuteAsync(photo, cancellationToken);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            LogFannedOut(photo.PhotoId, result.Followers, result.FeedsWritten, elapsedMs);
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Photo {PhotoId} fanned out to {Followers} followers: {FeedsWritten} feeds written in {ElapsedMs:F1} ms")]
    private partial void LogFannedOut(Guid photoId, int followers, int feedsWritten, double elapsedMs);
}
