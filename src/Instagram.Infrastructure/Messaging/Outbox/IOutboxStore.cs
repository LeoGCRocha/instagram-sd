namespace Instagram.Infrastructure.Messaging.Outbox;

public interface IOutboxStore
{
    /// <summary>
    /// Claims up to <paramref name="batchSize"/> unprocessed messages (rows another dispatcher already holds are
    /// skipped, so several relays can run side by side), hands each to <paramref name="dispatch"/>, and marks the
    /// ones that succeeded as processed. If a dispatch throws, the messages dispatched before it are still marked
    /// processed, the failing one stays pending, and the exception propagates.
    /// </summary>
    /// <returns>How many messages were dispatched.</returns>
    Task<int> DispatchPendingAsync(
        int batchSize, Func<OutboxMessage, CancellationToken, Task> dispatch, CancellationToken cancellationToken);

    /// <summary>Deletes processed messages older than <paramref name="cutoff"/>. Returns how many.</summary>
    Task<int> DeleteProcessedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}
