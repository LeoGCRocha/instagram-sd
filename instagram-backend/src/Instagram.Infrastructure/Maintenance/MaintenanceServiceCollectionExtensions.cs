using Instagram.Application;
using Instagram.Application.Maintenance;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.Infrastructure.Maintenance;

public static class MaintenanceServiceCollectionExtensions
{
    /// <summary>
    /// Runs <see cref="IRunPhotoHousekeeping"/> on a timer inside the host. Needs persistence from the host.
    /// Several replicas may run it: the statements skip rows another replica holds.
    /// </summary>
    public static IServiceCollection AddPhotoHousekeepingJob(
        this IServiceCollection services, PhotoHousekeepingPolicy? policy = null, PhotoHousekeepingJobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddPhotoHousekeeping(policy);
        services.AddSingleton(options ?? new PhotoHousekeepingJobOptions());
        services.AddHostedService<PhotoHousekeepingJob>();

        return services;
    }
}
