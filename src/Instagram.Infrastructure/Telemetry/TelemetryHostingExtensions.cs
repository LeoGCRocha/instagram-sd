using System.Diagnostics;
using Instagram.Application.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Instagram.Infrastructure.Telemetry;

public static class TelemetryHostingExtensions
{
    /// <summary>
    /// Logs, traces and metrics for one host. Logs go to the console as JSON, one object per line, each with the trace
    /// and span id of the work that wrote it (find every line of one request or message by its trace id). Traces and
    /// metrics from <see cref="InstagramTelemetry"/> and the .NET runtime are exported over OTLP only when
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (any OpenTelemetry collector, Jaeger, Grafana...); without it they are
    /// still produced and cost nothing. Returns the builder so a host can add its own instrumentation.
    /// </summary>
    public static OpenTelemetryBuilder AddInstagramTelemetry(this IHostApplicationBuilder builder, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        builder.Logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
        });
        builder.Logging.Configure(options =>
            options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId | ActivityTrackingOptions.ParentId);

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing.AddSource(InstagramTelemetry.Name))
            .WithMetrics(metrics => metrics.AddMeter(InstagramTelemetry.Name).AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return telemetry;
    }
}
