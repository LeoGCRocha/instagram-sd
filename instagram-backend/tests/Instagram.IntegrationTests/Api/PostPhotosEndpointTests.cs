using System.Net;
using System.Net.Http.Json;
using Instagram.Api.Http;
using Instagram.Api.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Api;

/// <summary>
/// The HTTP contract of POST /photos over the real host and Postgres. Signing is local, so no emulator is needed:
/// the URL only has to embed the configured public endpoint. Idempotency itself is covered in RequestPhotoUploadTests.
/// </summary>
public sealed class PostPhotosEndpointTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _http;

    public PostPhotosEndpointTests(PostgresFixture postgres)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseSetting("ConnectionStrings:Postgres", postgres.ConnectionString)
            .UseSetting("ConnectionStrings:Redis", "localhost:6379") // required by the host; POST /photos never touches it (lazy connect)
            .UseSetting("Aws:PublicServiceUrl", "http://localhost:4566")
            .UseSetting("S3:Bucket", "instagram-photos"));
        _http = _factory.CreateClient();
    }

    public void Dispose()
    {
        _http.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task First_call_is_201_with_upload_instructions_and_the_retry_is_200_with_the_same_photo()
    {
        var user = await SeedUserAsync();

        using var first = await PostAsync(user, "key-1", ValidBody());
        using var retry = await PostAsync(user, "key-1", ValidBody());

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var created = (await first.Content.ReadFromJsonAsync<CreatePhotoResponse>())!;
        var replayed = (await retry.Content.ReadFromJsonAsync<CreatePhotoResponse>())!;
        Assert.Equal(created.PhotoId, replayed.PhotoId);
        Assert.Equal($"/photos/{created.PhotoId}", first.Headers.Location?.OriginalString);
        Assert.Equal("PUT", created.UploadMethod);
        Assert.Equal("image/jpeg", created.UploadHeaders["Content-Type"]);
        Assert.StartsWith($"http://localhost:4566/instagram-photos/photos/{user}/{created.PhotoId}", created.UploadUrl.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_user_header_is_401()
    {
        using var response = await PostAsync(userId: null, "key-1", ValidBody());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Missing_idempotency_key_is_400()
    {
        using var response = await PostAsync(await SeedUserAsync(), idempotencyKey: null, ValidBody());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_body_is_400()
    {
        using var response = await PostAsync(await SeedUserAsync(), "key-1", ValidBody() with { ContentType = "application/pdf" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_user_is_404()
    {
        using var response = await PostAsync(Guid.CreateVersion7(), "key-1", ValidBody());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Same_key_with_a_different_body_is_422()
    {
        var user = await SeedUserAsync();
        using var first = await PostAsync(user, "key-1", ValidBody());

        using var reused = await PostAsync(user, "key-1", ValidBody() with { SizeBytes = 9_999 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
    }

    private static CreatePhotoBody ValidBody() => new("sunset", null, "image/jpeg", 2_000);

    private async Task<HttpResponseMessage> PostAsync(Guid? userId, string? idempotencyKey, CreatePhotoBody body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/photos") { Content = JsonContent.Create(body) };
        if (userId is not null)
        {
            request.Headers.Add(CurrentUser.HeaderName, userId.ToString());
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add(PhotoEndpoints.IdempotencyKeyHeader, idempotencyKey);
        }

        return await _http.SendAsync(request);
    }

    private async Task<Guid> SeedUserAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
