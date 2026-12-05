using Instagram.Application.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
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

        return services;
    }
}
