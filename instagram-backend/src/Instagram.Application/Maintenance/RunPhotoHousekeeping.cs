namespace Instagram.Application.Maintenance;

public sealed class RunPhotoHousekeeping(IPhotoHousekeeping housekeeping, PhotoHousekeepingPolicy policy, TimeProvider time)
    : IRunPhotoHousekeeping
{
    public const string ExpiredReason = "upload expired";

    public async Task<HousekeepingResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var expired = await DrainAsync(
            ct => housekeeping.ExpirePendingPhotosAsync(now - policy.PendingExpiry, ExpiredReason, policy.BatchSize, ct),
            cancellationToken);
        var deleted = await DrainAsync(
            ct => housekeeping.DeleteUploadRequestsAsync(now - policy.RequestRetention, policy.BatchSize, ct),
            cancellationToken);

        return new HousekeepingResult(expired, deleted);
    }

    /// <summary>Repeats a batch until it comes back short, i.e. until nothing old is left.</summary>
    private async Task<int> DrainAsync(Func<CancellationToken, Task<int>> batch, CancellationToken cancellationToken)
    {
        var total = 0;
        int changed;
        do
        {
            changed = await batch(cancellationToken);
            total += changed;
        }
        while (changed >= policy.BatchSize);

        return total;
    }
}
