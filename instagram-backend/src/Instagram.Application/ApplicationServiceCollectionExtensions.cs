using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Application.Maintenance;
using Instagram.Application.Photos;
using Instagram.Application.Photos.Download;
using Instagram.Application.Photos.Search;
using Instagram.Application.Photos.Upload;
using Instagram.Application.Users;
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
        services.AddSingleton<IHandlePhotoUploaded, HandlePhotoUploaded>();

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
    /// Registers the <c>follow-changed</c> consumer logic (docs/flows/03). Needs persistence and Redis from the host.
    /// </summary>
    public static IServiceCollection AddFollowChangedHandler(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IHandleFollowChanged, HandleFollowChanged>();

        return services;
    }

    /// <summary>Registers the <c>became-famous</c> backfill (docs/flows/04). Needs persistence and Redis from the host.</summary>
    public static IServiceCollection AddFamousBackfill(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IBackfillFamousFollowing, BackfillFamousFollowing>();

        return services;
    }

    /// <summary>Registers the <c>became-normal</c> cleanup (docs/flows/05). Needs persistence and Redis from the host.</summary>
    public static IServiceCollection AddFamousRevert(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IRevertFamousFollowing, RevertFamousFollowing>();

        return services;
    }

    /// <summary>
    /// Registers <c>GET /photos?title=</c> and <c>GET /photos/{id}/download</c>. Needs persistence (<c>IPhotoSearchReader</c>,
    /// <c>IPhotoRepository</c>) and an <see cref="IDownloadUrlSigner"/> from the host.
    /// </summary>
    public static IServiceCollection AddPhotoReads(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ISearchPhotos, SearchPhotos>();
        services.AddSingleton<IGetPhotoDownload, GetPhotoDownload>();

        return services;
    }

    /// <summary>Registers the photo housekeeping pass (expire abandoned uploads, drop old idempotency rows). Needs persistence from the host.</summary>
    public static IServiceCollection AddPhotoHousekeeping(this IServiceCollection services, PhotoHousekeepingPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(policy ?? new PhotoHousekeepingPolicy());
        services.AddSingleton<IRunPhotoHousekeeping, RunPhotoHousekeeping>();

        return services;
    }

    /// <summary>Registers <c>POST /users</c>. Needs persistence (<c>IUserRepository</c>) from the host.</summary>
    public static IServiceCollection AddUserRegistration(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IRegisterUser, RegisterUser>();

        return services;
    }

    /// <summary>Registers <c>POST /users/{id}/follow</c> and <c>POST /users/{id}/unfollow</c>. Needs persistence (<c>IFollowRepository</c>) from the host.</summary>
    public static IServiceCollection AddFollows(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IFollowUser, FollowUser>();
        services.AddSingleton<IUnfollowUser, UnfollowUser>();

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
