using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Instagram.Infrastructure.Persistence;

/// <summary>
/// Used by `dotnet ef`. Migrations connect straight to Postgres, not through PgBouncer:
/// transaction pooling does not suit migration locks and session state.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<InstagramDbContext>
{
    private const string DefaultConnection =
        "Host=localhost;Port=5432;Database=instagram;Username=instagram;Password=instagram";

    public InstagramDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("INSTAGRAM_MIGRATIONS_CONNECTION") ?? DefaultConnection;

        var options = new DbContextOptionsBuilder<InstagramDbContext>()
            .UseNpgsql(connection)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new InstagramDbContext(options);
    }
}
