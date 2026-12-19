using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Instagram.Application.Telemetry;

/// <summary>
/// The one <see cref="ActivitySource"/> and <see cref="Meter"/> of the system (traces and metrics use the same name,
/// registered once by <c>AddInstagramTelemetry</c>). Plain BCL types: nothing is recorded unless a listener such as the
/// OpenTelemetry SDK is attached, so using them costs nothing in tests or in a host that exports nothing.
/// </summary>
public static class InstagramTelemetry
{
    public const string Name = "Instagram";

    /// <summary>W3C trace context header name, also used as the SQS message attribute that carries it.</summary>
    public const string TraceParentKey = "traceparent";

    public static readonly ActivitySource Source = new(Name);

    private static readonly Meter Meter = new(Name);

    /// <summary>Messages a consumer finished with; tags: <c>queue</c>, <c>outcome</c> (ok | retry | cancelled).</summary>
    public static readonly Counter<long> MessagesHandled =
        Meter.CreateCounter<long>("instagram.messages.handled", "{message}", "Queue messages handled, by queue and outcome.");

    /// <summary>Time a consumer spent on one message; tag: <c>queue</c>.</summary>
    public static readonly Histogram<double> MessageDuration =
        Meter.CreateHistogram<double>("instagram.messages.duration", "s", "Time to handle one queue message.");

    /// <summary>Outbox rows published to SQS; tag: <c>type</c>.</summary>
    public static readonly Counter<long> OutboxPublished =
        Meter.CreateCounter<long>("instagram.outbox.published", "{message}", "Outbox rows published to a queue.");

    /// <summary>Age of an outbox row when the relay publishes it: the latency the outbox adds; tag: <c>type</c>.</summary>
    public static readonly Histogram<double> OutboxLag =
        Meter.CreateHistogram<double>("instagram.outbox.lag", "s", "Time between an outbox row being written and published.");

    /// <summary>Feed pages served; tag: <c>path</c> (redis | postgres | empty).</summary>
    public static readonly Counter<long> FeedReads =
        Meter.CreateCounter<long>("instagram.feed.reads", "{page}", "Feed pages served, by where the entries came from.");

    /// <summary>Rows the housekeeping job changed; tag: <c>kind</c> (expired_photos | deleted_requests).</summary>
    public static readonly Counter<long> HousekeepingRows =
        Meter.CreateCounter<long>("instagram.housekeeping.rows", "{row}", "Rows changed by the housekeeping job.");

    /// <summary>The current W3C trace context, or <c>null</c> when nothing is tracing (or the id is not W3C).</summary>
    public static string? CurrentTraceParent() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } current ? current.Id : null;
}
