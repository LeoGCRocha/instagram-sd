using Instagram.Application;
using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Feeds;

/// <summary>Real Postgres + real Redis behind the production registrations, plus seeding helpers.</summary>
public sealed class FeedScenario : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public FeedScenario(PostgresFixture postgres, RedisFixture redis)
    {
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddLogging()
            .AddRedis(redis.ConnectionString)
            .AddFeedPhotoCache()
            .AddFeedReads()
            .BuildServiceProvider();
    }

    public IServiceProvider Services => _services;
    public IGetFeed GetFeed => _services.GetRequiredService<IGetFeed>();
    public IFeedRebuilder Rebuilder => _services.GetRequiredService<IFeedRebuilder>();
    public IDatabase Redis => _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
    public IDbContextFactory<InstagramDbContext> Contexts => _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();

    public async Task<User> UserAsync() => await FollowGraph.AddUserAsync(Contexts);

    public async Task FollowAsync(User follower, User account)
    {
        await using var db = await Contexts.CreateDbContextAsync();
        db.UserFollows.Add(UserFollow.Create(follower.Id, account.Id, TimeProvider.System));
        await db.SaveChangesAsync();
    }

    /// <summary>An Uploaded photo created <paramref name="minutesAgo"/> minutes ago, straight into Postgres.</summary>
    public async Task<Photo> UploadedPhotoAsync(User owner, int minutesAgo)
    {
        var time = new FixedTime(DateTimeOffset.UtcNow.AddMinutes(-minutesAgo));
        var photo = Photo.Create(owner.Id, $"p-{minutesAgo}", null, "image/jpeg", 1_000, time);
        photo.MarkUploaded(time);
        await using var db = await Contexts.CreateDbContextAsync();
        db.Photos.Add(photo);
        await db.SaveChangesAsync();
        return photo;
    }

    public static PhotoUploaded Event(Photo photo) => new(photo.Id, photo.OwnerId, photo.CreatedAt);

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
