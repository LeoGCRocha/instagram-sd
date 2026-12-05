using Instagram.Application.Feeds;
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

        return services;
    }
}
