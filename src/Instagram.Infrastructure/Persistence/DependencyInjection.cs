using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Application.Maintenance;
using Instagram.Application.Photos;
using Instagram.Application.Photos.Search;
using Instagram.Application.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Instagram.Infrastructure.Persistence;

public static class DependencyInjection
{
    /// <param name="connectionString">
    /// App connection, normally through PgBouncer (transaction pooling), which requires
    /// <c>No Reset On Close=true</c> when Npgsql's own pool is on.
    /// </param>
    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(TimeProvider.System); // PhotoRepository and OutboxStore need a clock

        // One data source shared by EF now and by Dapper (keyset feed query) later.
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());

        // The singleton factory serves background workers (each call gets its own short-lived context);
        // the scoped registration below serves request-scoped code such as the API.
        services.AddPooledDbContextFactory<InstagramDbContext>((sp, options) => options
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetServices<IInterceptor>())); // any registered interceptor (telemetry, tests)

        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<InstagramDbContext>>().CreateDbContext());

        services.AddSingleton<IPhotoRepository, PhotoRepository>();
        services.AddSingleton<IFollowerReader, FollowerReader>();
        services.AddSingleton<IFollowRepository, FollowRepository>();
        services.AddSingleton<IUserRepository, UserRepository>();
        services.AddSingleton<IPhotoSearchReader, PhotoSearchReader>();
        services.AddSingleton<IPhotoHousekeeping, PhotoHousekeeping>();
        services.AddSingleton<FamousAccountReader>(); // concrete too, so the flag cache can wrap it
        services.AddSingleton<IFamousAccountReader>(sp => sp.GetRequiredService<FamousAccountReader>());
        services.AddSingleton<IFamousAccountSource>(sp => sp.GetRequiredService<FamousAccountReader>());
        services.AddSingleton<IAccountPhotoReader, AccountPhotoReader>();
        services.AddSingleton<IFamousFollowedReader, FamousFollowedReader>();
        services.AddSingleton<IFamousTransitions, FamousTransitions>();
        services.AddSingleton<FeedPhotoReader>(); // concrete too, so the cache decorator can wrap it
        services.AddSingleton<IFeedPhotoReader>(sp => sp.GetRequiredService<FeedPhotoReader>());

        return services;
    }
}
