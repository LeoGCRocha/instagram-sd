namespace Instagram.Infrastructure.Messaging.Outbox;

public sealed record OutboxRelayOptions
{
    /// <summary>Destination queue URL for each outbox message type.</summary>
    public required IReadOnlyDictionary<string, string> QueueUrlsByType { get; init; }

    public int BatchSize { get; init; } = 50;

    /// <summary>Wait between polls when nothing is pending. A full batch is followed by an immediate poll.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan ErrorBackoff { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long processed rows are kept before cleanup.</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(7);

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(QueueUrlsByType);
        ArgumentOutOfRangeException.ThrowIfLessThan(BatchSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(PollInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(ErrorBackoff, TimeSpan.Zero);
    }
}
