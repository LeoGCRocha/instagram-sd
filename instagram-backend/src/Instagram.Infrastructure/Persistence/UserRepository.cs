using Instagram.Application.Users;
using Instagram.Domain;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>One idempotent-by-email insert: a lost race on the unique index writes nothing instead of throwing.</summary>
public sealed class UserRepository(IDbContextFactory<InstagramDbContext> contexts) : IUserRepository
{
    public async Task<bool> TryAddAsync(User user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO users (id, name, email)
            VALUES ({user.Id}, {user.Name}, {user.Email})
            ON CONFLICT (email) DO NOTHING
            """,
            cancellationToken);

        return inserted == 1;
    }
}
