using System.Diagnostics;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Feeds;
using Instagram.Infrastructure.Messaging;

namespace Instagram.FeedWorker.Messaging;

/// <summary>
/// Reads PhotoUploaded events and hands them to <see cref="IHandlePhotoUploaded"/>: a famous account writes its own
/// window, every other account fans out to its followers' feeds in Redis.
/// Delivery is at least once and unordered; both are safe because every feed write is idempotent and ordered by score.
/// </summary>
public sealed partial class FeedAggregatorConsumer(
    IAmazonSQS sqs,
    SqsConsumerOptions options,
    ILogger<FeedAggregatorConsumer> logger,
    IHandlePhotoUploaded handler) : SqsConsumer(sqs, options, logger)
{
    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        // A body that is not a PhotoUploaded throws: SQS retries it, then parks it in the DLQ for inspection.
        var photo = JsonSerializer.Deserialize(message.Body, PhotoUploadedJsonContext.Default.PhotoUploaded)
            ?? throw new InvalidOperationException($"SQS message {message.MessageId} does not hold a PhotoUploaded event.");

        var started = Stopwatch.GetTimestamp();
        var outcome = await handler.ExecuteAsync(photo, cancellationToken);
        var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (outcome.AccountWasFamous)
        {
            LogFamousWindow(photo.PhotoId, outcome.WindowWritten, elapsedMs);
        }
        else
        {
            LogFannedOut(photo.PhotoId, outcome.Followers, outcome.FeedsWritten, elapsedMs);
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Photo {PhotoId} fanned out to {Followers} followers: {FeedsWritten} feeds written in {ElapsedMs:F1} ms")]
    private partial void LogFannedOut(Guid photoId, int followers, int feedsWritten, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Photo {PhotoId} from a famous account: window written={WindowWritten} in {ElapsedMs:F1} ms")]
    private partial void LogFamousWindow(Guid photoId, bool windowWritten, double elapsedMs);
}
