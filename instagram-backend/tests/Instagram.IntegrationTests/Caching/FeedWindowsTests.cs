using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Caching;

public sealed class FeedWindowsTests : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;
    private readonly IFeedWindows _windows;
    private readonly IDatabase _db;

    public FeedWindowsTests(RedisFixture redis)
    {
        _services = new ServiceCollection().AddRedis(redis.ConnectionString).BuildServiceProvider();
        _windows = _services.GetRequiredService<IFeedWindows>();
        _db = _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task A_feed_that_does_not_exist_is_never_created()
    {
        var active = Guid.CreateVersion7();
        var inactive = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(active));
        var photo = PhotoAt(1);

        var written = await _windows.AddToFeedsAsync([active, inactive], photo, CancellationToken.None);

        Assert.Equal(1, written);
        Assert.Contains(photo.PhotoId.ToString(), await MembersAsync(RedisKeys.Feed(active)));
        Assert.False(await _db.KeyExistsAsync(RedisKeys.Feed(inactive)));
    }

    [Fact]
    public async Task Writing_to_only_inactive_users_writes_nothing_and_creates_nothing()
    {
        var users = Enumerable.Range(0, 5).Select(_ => Guid.CreateVersion7()).ToArray();

        var written = await _windows.AddToFeedsAsync(users, PhotoAt(1), CancellationToken.None);

        Assert.Equal(0, written);
        foreach (var user in users)
        {
            Assert.False(await _db.KeyExistsAsync(RedisKeys.Feed(user)));
        }
    }

    [Fact]
    public async Task An_empty_batch_is_a_no_op()
    {
        Assert.Equal(0, await _windows.AddToFeedsAsync([], PhotoAt(1), CancellationToken.None));
    }

    [Fact]
    public async Task Writing_the_same_photo_twice_changes_nothing()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        var photo = PhotoAt(1);

        await _windows.AddToFeedsAsync([user], photo, CancellationToken.None);
        var afterFirst = await _db.SortedSetLengthAsync(RedisKeys.Feed(user));
        await _windows.AddToFeedsAsync([user], photo, CancellationToken.None);

        Assert.Equal(afterFirst, await _db.SortedSetLengthAsync(RedisKeys.Feed(user)));
    }

    [Fact]
    public async Task The_window_keeps_only_the_newest_photos()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        var photos = Enumerable.Range(1, 60).Select(PhotoAt).ToArray();

        foreach (var photo in photos)
        {
            await _windows.AddToFeedsAsync([user], photo, CancellationToken.None);
        }

        var kept = await MembersAsync(RedisKeys.Feed(user));
        Assert.Equal(RedisKeys.FeedMaxLength, kept.Length);
        Assert.Equal(photos.Skip(10).Select(p => p.PhotoId.ToString()).Order(), kept.Order()); // the 50 newest of 60
    }

    [Fact]
    public async Task A_late_older_photo_does_not_displace_newer_ones_in_a_full_window()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        foreach (var photo in Enumerable.Range(10, 50).Select(PhotoAt))
        {
            await _windows.AddToFeedsAsync([user], photo, CancellationToken.None);
        }

        var late = PhotoAt(1); // created long before everything in the window, arriving last
        await _windows.AddToFeedsAsync([user], late, CancellationToken.None);

        Assert.Equal(RedisKeys.FeedMaxLength, await _db.SortedSetLengthAsync(RedisKeys.Feed(user)));
        Assert.DoesNotContain(late.PhotoId.ToString(), await MembersAsync(RedisKeys.Feed(user)));
    }

    [Fact]
    public async Task Order_follows_creation_time_not_arrival_order()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        var older = PhotoAt(5);
        var newer = PhotoAt(9);

        await _windows.AddToFeedsAsync([user], newer, CancellationToken.None);
        await _windows.AddToFeedsAsync([user], older, CancellationToken.None);

        var newestFirst = await _db.SortedSetRangeByRankAsync(RedisKeys.Feed(user), 0, 1, Order.Descending);
        Assert.Equal([newer.PhotoId.ToString(), older.PhotoId.ToString()], newestFirst.Select(v => (string?)v));
    }

    [Fact]
    public async Task The_score_is_the_exact_creation_time_in_microseconds()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        var createdAt = Start.AddTicks(7_207_460); // sub-millisecond precision on purpose
        var photo = new PhotoUploaded(Guid.CreateVersion7(), Guid.CreateVersion7(), createdAt);

        await _windows.AddToFeedsAsync([user], photo, CancellationToken.None);

        var score = await _db.SortedSetScoreAsync(RedisKeys.Feed(user), photo.PhotoId.ToString());
        Assert.Equal(FeedOrdering.ScoreOf(createdAt), (long)score!.Value);
        Assert.Equal(createdAt, FeedOrdering.CreatedAtOf((long)score.Value));
    }

    [Fact]
    public async Task Writes_leave_the_ttl_alone()
    {
        var user = Guid.CreateVersion7();
        await SeedAsync(RedisKeys.Feed(user));
        await _db.KeyExpireAsync(RedisKeys.Feed(user), TimeSpan.FromSeconds(30));

        await _windows.AddToFeedsAsync([user], PhotoAt(1), CancellationToken.None);

        var ttl = await _db.KeyTimeToLiveAsync(RedisKeys.Feed(user));
        Assert.NotNull(ttl);
        Assert.True(ttl <= TimeSpan.FromSeconds(30)); // a write that refreshed it would show far more
    }

    [Fact]
    public async Task A_large_mixed_batch_writes_only_the_active_feeds()
    {
        var users = Enumerable.Range(0, 500).Select(_ => Guid.CreateVersion7()).ToArray();
        foreach (var user in users.Where((_, i) => i % 5 == 0))
        {
            await SeedAsync(RedisKeys.Feed(user));
        }

        var written = await _windows.AddToFeedsAsync(users, PhotoAt(1), CancellationToken.None);

        Assert.Equal(100, written);
    }

    [Fact]
    public async Task The_famous_window_is_guarded_and_trimmed_like_a_feed()
    {
        var account = Guid.CreateVersion7();
        Assert.False(await _windows.AddToFamousWindowAsync(account, PhotoAt(1), CancellationToken.None));
        Assert.False(await _db.KeyExistsAsync(RedisKeys.FamousPosts(account)));

        await SeedAsync(RedisKeys.FamousPosts(account));
        foreach (var photo in Enumerable.Range(1, 60).Select(PhotoAt))
        {
            Assert.True(await _windows.AddToFamousWindowAsync(account, photo, CancellationToken.None));
        }

        Assert.Equal(RedisKeys.FamousPostsMaxLength, await _db.SortedSetLengthAsync(RedisKeys.FamousPosts(account)));
    }

    private static PhotoUploaded PhotoAt(int secondsAfterStart) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), Start.AddSeconds(secondsAfterStart));

    /// <summary>Stands in for a window created by a rebuild: one old member with the lowest possible score.</summary>
    private async Task SeedAsync(string key) => await _db.SortedSetAddAsync(key, "seed", 0);

    private async Task<string[]> MembersAsync(string key) =>
        (await _db.SortedSetRangeByRankAsync(key)).Select(v => (string)v!).Where(m => m != "seed").ToArray();
}
