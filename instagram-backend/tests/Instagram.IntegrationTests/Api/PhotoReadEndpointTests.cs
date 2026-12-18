using System.Net;
using System.Net.Http.Json;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Api;

/// <summary>HTTP contract of GET /photos?title= (search) and GET /photos/{id}/download (pre-signed GET).</summary>
public sealed class PhotoReadEndpointTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _http;

    public PhotoReadEndpointTests(PostgresFixture postgres)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseSetting("ConnectionStrings:Postgres", postgres.ConnectionString)
            .UseSetting("ConnectionStrings:Redis", "localhost:6379")
            .UseSetting("Aws:PublicServiceUrl", "http://localhost:4566")
            .UseSetting("S3:Bucket", "instagram-photos"));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http.Dispose();
        _factory.Dispose();
    }

    // ---- search ----

    [Fact]
    public async Task Search_finds_uploaded_photos_by_title_substring_newest_first_and_ignores_the_rest()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var owner = await SeedUserAsync();
        var old = await SeedPhotoAsync(owner, $"Sunset {tag} beach", minutesAgo: 30);
        var recent = await SeedPhotoAsync(owner, $"{tag.ToUpperInvariant()} mountain", minutesAgo: 5);
        await SeedPhotoAsync(owner, $"Sunset {tag} pending", minutesAgo: 1, uploaded: false);
        await SeedPhotoAsync(owner, "unrelated", minutesAgo: 2);

        var page = await SearchAsync(tag);

        Assert.Equal([recent.Id, old.Id], page.Items.Select(i => i.PhotoId));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Search_pages_with_the_cursor_without_gaps_or_repeats()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var owner = await SeedUserAsync();
        var expected = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            expected.Add((await SeedPhotoAsync(owner, $"{tag} #{i}", minutesAgo: i)).Id);
        }

        var seen = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await SearchAsync(tag, limit: 2, cursor);
            seen.AddRange(page.Items.Select(i => i.PhotoId));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null);

        Assert.Equal(expected, seen);
        Assert.Equal(3, pages);
    }

    [Fact]
    public async Task Search_treats_like_wildcards_as_plain_text()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var owner = await SeedUserAsync();
        await SeedPhotoAsync(owner, $"{tag} plain", minutesAgo: 3);
        var literal = await SeedPhotoAsync(owner, $"{tag} 100% sure", minutesAgo: 2);

        var page = await SearchAsync("100%");

        Assert.Contains(page.Items, i => i.PhotoId == literal.Id);
        Assert.DoesNotContain(page.Items, i => i.Title == $"{tag} plain");
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")] // under three characters the trigram index cannot help
    public async Task Search_with_a_too_short_title_is_400(string title)
    {
        using var response = await _http.GetAsync($"/photos?title={title}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_with_a_bad_cursor_or_limit_is_400()
    {
        using var badCursor = await _http.GetAsync("/photos?title=sunset&cursor=nope");
        using var badLimit = await _http.GetAsync("/photos?title=sunset&limit=0");

        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);
    }

    // ---- download ----

    [Fact]
    public async Task Download_of_an_uploaded_photo_returns_a_signed_get_url_for_its_object()
    {
        var photo = await SeedPhotoAsync(await SeedUserAsync(), "download me", minutesAgo: 1);

        using var response = await _http.GetAsync($"/photos/{photo.Id}/download");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<DownloadBody>();
        Assert.NotNull(body);
        Assert.StartsWith("http://localhost:4566/instagram-photos/", body.Url.ToString(), StringComparison.Ordinal);
        Assert.Contains(photo.ObjectKey, body.Url.ToString(), StringComparison.Ordinal);
        Assert.Contains("X-Amz-Signature=", body.Url.Query, StringComparison.Ordinal);
        Assert.True(body.ExpiresAt > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Download_of_a_pending_or_unknown_photo_is_404()
    {
        var pending = await SeedPhotoAsync(await SeedUserAsync(), "not yet", minutesAgo: 1, uploaded: false);

        using var notUploaded = await _http.GetAsync($"/photos/{pending.Id}/download");
        using var unknown = await _http.GetAsync($"/photos/{Guid.CreateVersion7()}/download");

        Assert.Equal(HttpStatusCode.NotFound, notUploaded.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private async Task<SearchBody> SearchAsync(string title, int? limit = null, string? cursor = null)
    {
        var url = $"/photos?title={Uri.EscapeDataString(title)}"
            + (limit is null ? "" : $"&limit={limit}")
            + (cursor is null ? "" : $"&cursor={cursor}");
        using var response = await _http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SearchBody>())!;
    }

    private async Task<User> SeedUserAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<Photo> SeedPhotoAsync(User owner, string title, int minutesAgo, bool uploaded = true)
    {
        var time = new FixedTime(DateTimeOffset.UtcNow.AddMinutes(-minutesAgo));
        var photo = Photo.Create(owner.Id, title, null, "image/jpeg", 1_000, time);
        if (uploaded)
        {
            photo.MarkUploaded(time);
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        db.Photos.Add(photo);
        await db.SaveChangesAsync();
        return photo;
    }

    private sealed record SearchBody(List<ItemBody> Items, string? NextCursor);

    private sealed record ItemBody(Guid PhotoId, Guid OwnerId, string Title, string? Description, DateTimeOffset CreatedAt);

    private sealed record DownloadBody(Uri Url, DateTimeOffset ExpiresAt);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
