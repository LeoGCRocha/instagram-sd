namespace Instagram.Application.Maintenance;

public sealed record HousekeepingResult(int ExpiredPhotos, int DeletedRequests);

public interface IRunPhotoHousekeeping
{
    /// <summary>One full pass: every batch until nothing old is left. Safe to run in several replicas and to repeat.</summary>
    Task<HousekeepingResult> ExecuteAsync(CancellationToken cancellationToken);
}
