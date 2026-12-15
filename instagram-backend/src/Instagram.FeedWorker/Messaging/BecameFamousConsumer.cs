using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Application.Follows;
using Instagram.Infrastructure.Messaging;

namespace Instagram.FeedWorker.Messaging;

/// <summary>
/// docs/flows/04: one backfill page per message. The next page is published BEFORE this message is acknowledged, so a
/// crash in between redelivers this page and publishes the next one again: the chain can fork, every page after that is
/// done twice, and the result stays correct because every write is idempotent (accepted cost, see the flow doc).
/// </summary>
public sealed partial class BecameFamousConsumer : SqsConsumer
{
    private readonly IAmazonSQS _queue;
    private readonly string _queueUrl;
    private readonly ILogger<BecameFamousConsumer> _log; // the [LoggerMessage] generator needs an ILogger field
    private readonly IBackfillFamousFollowing _backfill;

    public BecameFamousConsumer(
        IAmazonSQS sqs,
        SqsConsumerOptions options,
        ILogger<BecameFamousConsumer> logger,
        IBackfillFamousFollowing backfill) : base(sqs, options, logger)
    {
        (_queue, _queueUrl, _log, _backfill) = (sqs, options.QueueUrl, logger, backfill);
    }

    protected override async Task HandleAsync(Message message, CancellationToken cancellationToken)
    {
        var page = JsonSerializer.Deserialize(message.Body, BecameFamousJsonContext.Default.BecameFamous)
            ?? throw new InvalidOperationException($"SQS message {message.MessageId} does not hold a BecameFamous event.");

        var result = await _backfill.ExecuteAsync(page, cancellationToken);

        if (result.Next is { } next)
        {
            await _queue.SendMessageAsync(
                new SendMessageRequest
                {
                    QueueUrl = _queueUrl,
                    MessageBody = JsonSerializer.Serialize(next, BecameFamousJsonContext.Default.BecameFamous),
                },
                cancellationToken);
        }

        LogPage(page.AccountId, page.After, result.Followers, result.SetsWritten, result.Next is null);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Backfill of famous account {AccountId} after {After}: {Followers} followers, {SetsWritten} sets written, last={Last}")]
    private partial void LogPage(Guid accountId, Guid? after, int followers, int setsWritten, bool last);
}
