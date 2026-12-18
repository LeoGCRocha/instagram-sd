using Instagram.Application;
using Instagram.Application.Maintenance;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Maintenance;

/// <summary>
/// Housekeeping against real Postgres: photos whose client never uploaded are closed as Error, and old idempotency
/// rows are deleted. Both are conditional and batched, so a replay or a second replica changes nothing.
/// </summary>
public sealed class PhotoHousekeepingTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly PhotoHousekeepingPolicy Policy = new()
    {
        PendingExpiry = TimeSpan.FromHours(1),
        RequestRetention = TimeSpan.FromDays(7),
        BatchSize = 3,
    };

    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;

    public PhotoHousekeepingTests(PostgresFixture postgres)
    {
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddPhotoHousekeeping(Policy)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    private IRunPhotoHousekeeping Job => _services.GetRequiredService<IRunPhotoHousekeeping>();

    [Fact]
    public async Task A_pending_photo_past_the_expiry_becomes_Error_and_everything_else_is_untouched()
    {
        var owner = await SeedUserAsync();
        var stale = await SeedPhotoAsync(owner, Age.Hours(2), PhotoStatus.Pending);
        var fresh = await SeedPhotoAsync(owner, Age.Minutes(10), PhotoStatus.Pending);
        var uploaded = await SeedPhotoAsync(owner, Age.Hours(2), PhotoStatus.Uploaded);
        var failed = await SeedPhotoAsync(owner, Age.Hours(2), PhotoStatus.Error);

        await Job.ExecuteAsync(CancellationToken.None);

        var (status, reason) = await StatusOfAsync(stale);
        Assert.Equal(PhotoStatus.Error, status);
        Assert.Equal("upload expired", reason);
        Assert.Equal(PhotoStatus.Pending, (await StatusOfAsync(fresh)).Status);
        Assert.Equal(PhotoStatus.Uploaded, (await StatusOfAsync(uploaded)).Status);
        Assert.Equal("seeded failure", (await StatusOfAsync(failed)).Reason); // an existing reason is never overwritten
    }

    [Fact]
    public async Task More_stale_photos_than_one_batch_are_all_expired_by_one_run_and_a_replay_does_nothing()
    {
        var owner = await SeedUserAsync();
        var stale = new List<Guid>();
        for (var i = 0; i < 7; i++) // batch size is 3
        {
            stale.Add(await SeedPhotoAsync(owner, Age.Hours(3), PhotoStatus.Pending));
        }

        var first = await Job.ExecuteAsync(CancellationToken.None);
        var replay = await Job.ExecuteAsync(CancellationToken.None);

        Assert.True(first.ExpiredPhotos >= 7);
        Assert.Equal(0, replay.ExpiredPhotos);
        foreach (var id in stale)
        {
            Assert.Equal(PhotoStatus.Error, (await StatusOfAsync(id)).Status);
        }
    }

    [Fact]
    public async Task Idempotency_rows_older_than_the_retention_are_deleted_and_recent_ones_kept()
    {
        var owner = await SeedUserAsync();
        var oldPhoto = await SeedPhotoAsync(owner, Age.Days(10), PhotoStatus.Uploaded);
        var recentPhoto = await SeedPhotoAsync(owner, Age.Days(1), PhotoStatus.Uploaded);
        await SeedRequestAsync(owner, "old-key", oldPhoto, Age.Days(10));
        await SeedRequestAsync(owner, "recent-key", recentPhoto, Age.Days(1));

        var result = await Job.ExecuteAsync(CancellationToken.None);

        Assert.True(result.DeletedRequests >= 1);
        Assert.False(await RequestExistsAsync(owner, "old-key"));
        Assert.True(await RequestExistsAsync(owner, "recent-key"));
        Assert.Equal(PhotoStatus.Uploaded, (await StatusOfAsync(oldPhoto)).Status); // the photo stays
    }

    private static class Age
    {
        public static DateTimeOffset Minutes(int n) => DateTimeOffset.UtcNow.AddMinutes(-n);

        public static DateTimeOffset Hours(int n) => DateTimeOffset.UtcNow.AddHours(-n);

        public static DateTimeOffset Days(int n) => DateTimeOffset.UtcNow.AddDays(-n);
    }

    private async Task<Guid> SeedUserAsync()
    {
        await using var db = await _contexts.CreateDbContextAsync();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<Guid> SeedPhotoAsync(Guid ownerId, DateTimeOffset createdAt, PhotoStatus status)
    {
        var time = new FixedTime(createdAt);
        var photo = Photo.Create(ownerId, "photo", null, "image/jpeg", 1_000, time);
        switch (status)
        {
            case PhotoStatus.Uploaded:
                photo.MarkUploaded(time);
                break;
            case PhotoStatus.Error:
                photo.MarkFailed("seeded failure");
                break;
        }

        await using var db = await _contexts.CreateDbContextAsync();
        db.Photos.Add(photo);
        await db.SaveChangesAsync();
        return photo.Id;
    }

    private async Task SeedRequestAsync(Guid ownerId, string key, Guid photoId, DateTimeOffset createdAt)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        db.Set<PhotoUploadRequest>().Add(PhotoUploadRequest.Create(ownerId, key, photoId, new FixedTime(createdAt)));
        await db.SaveChangesAsync();
    }

    private async Task<(PhotoStatus Status, string? Reason)> StatusOfAsync(Guid photoId)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        var photo = await db.Photos.AsNoTracking().SingleAsync(p => p.Id == photoId);
        return (photo.Status, photo.FailureReason);
    }

    private async Task<bool> RequestExistsAsync(Guid ownerId, string key)
    {
        await using var db = await _contexts.CreateDbContextAsync();
        return await db.Set<PhotoUploadRequest>().AnyAsync(r => r.OwnerId == ownerId && r.IdempotencyKey == key);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
