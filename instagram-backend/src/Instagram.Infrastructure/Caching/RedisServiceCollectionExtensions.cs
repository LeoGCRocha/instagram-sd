using Instagram.Application.Feeds;
using Instagram.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.Infrastructure.Caching;

public static class RedisServiceCollectionExtensions
{
    /// <summary>
    /// Registers one shared <see cref="IConnectionMultiplexer"/> (thread-safe, built to be reused).
    /// Callers take <c>GetDatabase()</c> per use; it is a cheap pass-through, not a connection.
    /// </summary>
    public static IServiceCollection AddRedis(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(connectionString);

            // Keep reconnecting in the background instead of failing host startup if Redis is briefly down.
            options.AbortOnConnectFail = false;

            return ConnectionMultiplexer.Connect(options);
        });

        services.AddSingleton<IFeedWindows, RedisFeedWindows>();
        services.AddSingleton<IFeedWindowReader, RedisFeedWindowReader>();
        services.AddSingleton<IFamousFollowingReader, RedisFamousFollowingReader>();
        services.AddSingleton<IFeedRebuilder, RedisFeedRebuilder>();

        return services;
    }

    /// <summary>
    /// Puts a Redis cache-aside (<c>photo:{id}</c>) in front of the Postgres feed reader's photo bodies.
    /// Call after <c>AddPersistence</c> and <c>AddRedis</c>: it replaces the <see cref="IFeedPhotoReader"/> registration.
    /// </summary>
    public static IServiceCollection AddFeedPhotoCache(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IFeedPhotoReader>(sp => new CachedFeedPhotoReader(
            sp.GetRequiredService<FeedPhotoReader>(),
            sp.GetRequiredService<IConnectionMultiplexer>(),
            sp.GetRequiredService<ILogger<CachedFeedPhotoReader>>()));

        return services;
    }
}
