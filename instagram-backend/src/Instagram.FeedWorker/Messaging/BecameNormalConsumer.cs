using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Follows;
using Instagram.Infrastructure.Messaging;

namespace Instagram.FeedWorker.Messaging;

/// <summary>
/// docs/flows/05: one message cleans up every follower of the account (at most about 9,000, see
/// <see cref="BecameNormal"/>). Every write is idempotent, so a redelivered message changes nothing.
/// </summary>
public sealed partial class BecameNormalConsumer(
    IAmazonSQS sqs,
    SqsConsumerOptions options,
    ILogger<BecameNormalConsumer> logger,
    IRevertFamousFollowing revert) : SqsConsumer(sqs, options, logger)
{
    private readonly ILogger<BecameNormalConsumer> _log = logger; // the [LoggerMessage] generator needs an ILogger field

    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var became = JsonSerializer.Deserialize(message.Body, BecameNormalJsonContext.Default.BecameNormal)
            ?? throw new InvalidOperationException($"SQS message {message.MessageId} does not hold a BecameNormal event.");

        var result = await revert.ExecuteAsync(became, cancellationToken);

        LogReverted(became.AccountId, result.Followers, result.Stopped);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Revert of account {AccountId}: {Followers} followers, stopped={Stopped}")]
    private partial void LogReverted(Guid accountId, int followers, bool stopped);
}
