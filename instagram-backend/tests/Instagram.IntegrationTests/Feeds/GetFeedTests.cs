using Instagram.Application.Feeds;
using Instagram.Domain;
using Instagram.Infrastructure.Caching;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Feeds;

/// <summary>
/// Written first (red): the use case behind GET /feed over real Postgres and Redis. The owner makes these pass.
/// Postgres is the truth; Redis holds rebuildable windows, so most cases seed Postgres and let the read path build Redis.
/// </summary>
public sealed class GetFeedTests : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncDisposable
{
    private readonly FeedScenario _s;

    public GetFeedTests(PostgresFixture postgres, RedisFixture redis) => _s = new FeedScenario(postgres, redis);

    public ValueTask DisposeAsync() => _s.DisposeAsync();

    [Fact]
    public async Task Inactive_user_gets_their_feed_newest_first_and_the_window_is_built()
    {
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        var old = await _s.UploadedPhotoAsync(author, minutesAgo: 30);
        var recent = await _s.UploadedPhotoAsync(author, minutesAgo: 5);

        var page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default);

        Assert.Equal([recent.Id, old.Id], page.Items.Select(i => i.PhotoId));
        Assert.True(await _s.Redis.KeyExistsAsync(RedisKeys.Feed(reader.Id)), "reading builds the window");
    }

    [Fact]
    public async Task Pages_follow_the_cursor_with_no_gaps_or_repeats()
    {
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        var photos = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            photos.Add((await _s.UploadedPhotoAsync(author, minutesAgo: i)).Id); // newest first
        }

        var first = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 2), default);
        var second = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, first.Next, 2), default);
        var third = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, second.Next, 2), default);

        Assert.Equal(photos, first.Items.Concat(second.Items).Concat(third.Items).Select(i => i.PhotoId));
        Assert.Null(third.Next);
    }

    [Fact]
    public async Task Famous_accounts_are_merged_in_at_read_time()
    {
        var reader = await _s.UserAsync();
        var normal = await _s.UserAsync();
        var famous = await _s.UserAsync();
        await _s.FollowAsync(reader, normal);
        await _s.FollowAsync(reader, famous);
        var fromNormal = await _s.UploadedPhotoAsync(normal, minutesAgo: 20);
        var fromFamous = await _s.UploadedPhotoAsync(famous, minutesAgo: 10);
        await _s.Redis.SetAddAsync(RedisKeys.FamousFollowing(reader.Id), [famous.Id.ToString(), RedisKeys.FamousFollowingSentinel]);

        var page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default);

        Assert.Equal([fromFamous.Id, fromNormal.Id], page.Items.Select(i => i.PhotoId));
    }

    [Fact]
    public async Task A_cursor_older_than_a_full_window_falls_back_to_postgres()
    {
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        var total = RedisKeys.FeedMaxLength + 10;
        var photos = new List<Guid>();
        for (var i = 1; i <= total; i++)
        {
            photos.Add((await _s.UploadedPhotoAsync(author, minutesAgo: i)).Id);
        }

        var seen = new List<Guid>();
        FeedCursor? cursor = null;
        FeedPage page;
        do
        {
            page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, cursor, 20), default);
            seen.AddRange(page.Items.Select(i => i.PhotoId));
            cursor = page.Next;
        }
        while (cursor is not null);

        Assert.Equal(photos, seen); // the 10 photos past the 50-entry window come from Postgres
    }

    [Fact]
    public async Task A_full_personal_window_cannot_be_skipped_by_famous_entries_older_than_it()
    {
        // Personal window = minutes 1..50 (full); minutes 51..60 exist only in Postgres. The famous window holds
        // minutes 61..90. Past the cursor the merge of both windows is long enough to fill a page, yet it would
        // jump from minute 50 to 61 and silently drop the ten photos in between.
        var reader = await _s.UserAsync();
        var normal = await _s.UserAsync();
        var famous = await _s.UserAsync();
        await _s.FollowAsync(reader, normal);
        await _s.FollowAsync(reader, famous);
        var expected = new List<Guid>();
        for (var minutes = 1; minutes <= 60; minutes++)
        {
            expected.Add((await _s.UploadedPhotoAsync(normal, minutesAgo: minutes)).Id);
        }

        for (var minutes = 61; minutes <= 90; minutes++)
        {
            expected.Add((await _s.UploadedPhotoAsync(famous, minutesAgo: minutes)).Id);
        }

        await _s.Redis.SetAddAsync(RedisKeys.FamousFollowing(reader.Id), [famous.Id.ToString(), RedisKeys.FamousFollowingSentinel]);

        var seen = new List<Guid>();
        FeedCursor? cursor = null;
        do
        {
            var page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, cursor, 20), default);
            seen.AddRange(page.Items.Select(i => i.PhotoId));
            cursor = page.Next;
        }
        while (cursor is not null);

        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task A_user_with_nothing_to_show_gets_an_empty_page_and_a_short_negative_marker()
    {
        var reader = await _s.UserAsync();

        var page = await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default);

        Assert.Empty(page.Items);
        Assert.Null(page.Next);
        Assert.True(await _s.Redis.KeyExistsAsync(RedisKeys.FeedEmpty(reader.Id)));
    }

    [Fact]
    public async Task Reading_refreshes_the_feed_ttl()
    {
        var reader = await _s.UserAsync();
        var author = await _s.UserAsync();
        await _s.FollowAsync(reader, author);
        await _s.UploadedPhotoAsync(author, minutesAgo: 1);
        await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default); // builds
        await _s.Redis.KeyExpireAsync(RedisKeys.Feed(reader.Id), TimeSpan.FromMinutes(1));

        await _s.GetFeed.ExecuteAsync(new GetFeedQuery(reader.Id, null, 10), default);

        var ttl = await _s.Redis.KeyTimeToLiveAsync(RedisKeys.Feed(reader.Id));
        Assert.True(ttl > TimeSpan.FromDays(6));
    }
}
