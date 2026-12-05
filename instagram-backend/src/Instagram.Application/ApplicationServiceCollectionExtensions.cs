using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Instagram.Application;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IConfirmPhotoUpload, ConfirmPhotoUpload>();

        return services;
    }

    /// <summary>
    /// Registers feed fan-out. Needs persistence (<c>IFollowerReader</c>) and Redis (<c>IFeedWindows</c>) from the host.
    /// Separate from <see cref="AddApplication"/> so a host that does not fan out needs no Redis.
    /// </summary>
    public static IServiceCollection AddFeedFanOut(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IFanOutToFollowers, FanOutToFollowers>();

        return services;
    }
}
