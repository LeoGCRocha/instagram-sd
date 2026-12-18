using Instagram.Application.Maintenance;
using Instagram.Application.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Instagram.Infrastructure.Maintenance;

/// <summary>Runs the housekeeping pass on a timer. A failed pass is logged and retried on the next tick.</summary>
public sealed partial class PhotoHousekeepingJob(
    IRunPhotoHousekeeping housekeeping, PhotoHousekeepingJobOptions options, ILogger<PhotoHousekeepingJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // never block host startup

        using var timer = new PeriodicTimer(options.Interval);
        do
        {
            try
            {
                var result = await housekeeping.ExecuteAsync(stoppingToken);
                InstagramTelemetry.HousekeepingRows.Add(result.ExpiredPhotos, new KeyValuePair<string, object?>("kind", "expired_photos"));
                InstagramTelemetry.HousekeepingRows.Add(result.DeletedRequests, new KeyValuePair<string, object?>("kind", "deleted_requests"));
                if (result.ExpiredPhotos > 0 || result.DeletedRequests > 0)
                {
                    LogPassDone(result.ExpiredPhotos, result.DeletedRequests);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPassFailed(ex);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Housekeeping expired {Expired} pending photos and deleted {Deleted} idempotency rows")]
    private partial void LogPassDone(int expired, int deleted);

    [LoggerMessage(Level = LogLevel.Error, Message = "Housekeeping pass failed; retrying on the next tick")]
    private partial void LogPassFailed(Exception exception);
}

public sealed record PhotoHousekeepingJobOptions
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(5);
}
