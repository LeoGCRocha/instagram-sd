using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Follows;
using Instagram.Infrastructure.Messaging;

namespace Instagram.FeedWorker.Messaging;

/// <summary>Reads FollowChanged events (docs/flows/03). A malformed body throws: SQS retries it, then parks it in the DLQ.</summary>
public sealed partial class FollowChangedConsumer(
    IAmazonSQS sqs,
    SqsConsumerOptions options,
    ILogger<FollowChangedConsumer> logger,
    IHandleFollowChanged handler) : SqsConsumer(sqs, options, logger)
{
    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var change = JsonSerializer.Deserialize(message.Body, FollowChangedJsonContext.Default.FollowChanged)
            ?? throw new InvalidOperationException($"SQS message {message.MessageId} does not hold a FollowChanged event.");

        var outcome = await handler.ExecuteAsync(change, cancellationToken);

        LogHandled(change.FollowerId, change.FollowingId, change.Kind, outcome.AccountWasFamous, outcome.BecameFamous);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Follow change {FollowerId} -> {FollowingId} ({Kind}) handled: accountFamous={AccountWasFamous}, becameFamous={BecameFamous}")]
    private partial void LogHandled(Guid followerId, Guid followingId, FollowChangeKind kind, bool accountWasFamous, bool becameFamous);
}
