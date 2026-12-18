using Instagram.Application.Telemetry;

namespace Instagram.Infrastructure.Messaging.Outbox;

/// <summary>An event waiting to be published, written in the same transaction as the change that caused it.</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; private set; }

    /// <summary>Selects the destination queue (see <see cref="OutboxMessageTypes"/>).</summary>
    public string Type { get; private set; } = null!;

    /// <summary>The JSON body published as is.</summary>
    public string Payload { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// W3C <c>traceparent</c> of whatever was running when the row was written (an HTTP request, a queue handler).
    /// The relay sends it along, so the consumer's span continues the same trace. Null when nothing was tracing.
    /// </summary>
    public string? TraceParent { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    private OutboxMessage() { } // EF Core

    public static OutboxMessage Create(string type, string payload, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        return new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Type = type,
            Payload = payload,
            CreatedAt = createdAt,
            TraceParent = InstagramTelemetry.CurrentTraceParent(),
        };
    }

    public void MarkProcessed(DateTimeOffset at) => ProcessedAt = at;
}
