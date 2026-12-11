using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.Application.Photos.Upload;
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

    /// <summary>Registers <c>POST /photos</c>. Needs persistence and an <see cref="IUploadUrlSigner"/> from the host.</summary>
    public static IServiceCollection AddPhotoUploadRequests(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IRequestPhotoUpload, RequestPhotoUpload>();

        return services;
    }

    /// <summary>
    /// Registers <c>GET /feed</c>. Needs the feed ports from the host: <c>AddRedis</c> (window, famous-following
    /// readers, rebuilder) and <c>AddPersistence</c> (<c>IFeedPhotoReader</c>).
    /// </summary>
    public static IServiceCollection AddFeedReads(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IGetFeed, GetFeed>();

        return services;
    }
}
