using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Instagram.IntegrationTests.Feeds;

/// <summary>Seeds an account and its followers straight into Postgres.</summary>
public static class FollowGraph
{
    public sealed record Seeded(Guid AccountId, IReadOnlyList<Guid> FollowerIds);

    public static async Task<Seeded> SeedAsync(IDbContextFactory<InstagramDbContext> contexts, int followerCount)
    {
        await using var db = await contexts.CreateDbContextAsync();

        var account = NewUser();
        var followers = Enumerable.Range(0, followerCount).Select(_ => NewUser()).ToList();
        db.Users.Add(account);
        db.Users.AddRange(followers);
        await db.SaveChangesAsync();

        db.UserFollows.AddRange(followers.Select(f => UserFollow.Create(f.Id, account.Id, TimeProvider.System)));
        await db.SaveChangesAsync();

        return new Seeded(account.Id, followers.Select(f => f.Id).ToList());
    }

    public static async Task<User> AddUserAsync(IDbContextFactory<InstagramDbContext> contexts)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var user = NewUser();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static User NewUser() => User.Create("user", $"u-{Guid.NewGuid():N}@example.com");
}
