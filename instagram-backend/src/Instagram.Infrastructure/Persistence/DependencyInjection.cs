using Microsoft.EntityFrameworkCore;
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

        services.AddDbContextPool<InstagramDbContext>((sp, options) => options
            .UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>())
            .UseSnakeCaseNamingConvention());

        return services;
    }
}
