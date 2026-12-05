namespace Instagram.Infrastructure.Messaging;

public sealed record SqsConsumerOptions
{
    /// <summary>Queue to consume. Its redrive policy (DLQ, maxReceiveCount) lives on the queue, not here.</summary>
    public required string QueueUrl { get; init; }

    /// <summary>Messages per ReceiveMessage call (SQS allows 1 to 10) and the size of one processing batch.</summary>
    public int MaxMessages { get; init; } = 10;

    /// <summary>Long polling wait (SQS allows 0 to 20). Keep it below the SDK's HTTP timeout (100 s by default).</summary>
    public int WaitTimeSeconds { get; init; } = 20;

    /// <summary>Parallel receive loops in this process. Throughput scales with pollers x MaxMessages.</summary>
    public int Pollers { get; init; } = 1;

    public TimeSpan ReceiveErrorBackoff { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>After a handler failure the message is hidden for base * 2^(receives - 1), capped, with jitter.</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromMinutes(5);

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(QueueUrl);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxMessages, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxMessages, 10);
        ArgumentOutOfRangeException.ThrowIfLessThan(WaitTimeSeconds, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(WaitTimeSeconds, 20);
        ArgumentOutOfRangeException.ThrowIfLessThan(Pollers, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryBaseDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryMaxDelay, RetryBaseDelay);
    }
}
