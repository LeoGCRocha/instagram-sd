using System.Net;
using Instagram.Api.Http;
using Instagram.Api.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Api;

/// <summary>HTTP contract of POST /users/{id}/follow. The write semantics are covered in FollowUserTests.</summary>
public sealed class FollowEndpointTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _http;

    public FollowEndpointTests(PostgresFixture postgres)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseSetting("ConnectionStrings:Postgres", postgres.ConnectionString)
            .UseSetting("ConnectionStrings:Redis", "localhost:6379") // required by the host; follow never touches it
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
    public async Task Follow_and_repeat_are_both_204()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());

        using var first = await FollowAsync(a, b);
        using var repeat = await FollowAsync(a, b);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeat.StatusCode);
    }

    [Fact]
    public async Task Missing_user_header_is_401()
    {
        using var response = await FollowAsync(null, await SeedUserAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Self_follow_is_400()
    {
        var a = await SeedUserAsync();

        using var response = await FollowAsync(a, a);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_account_is_404()
    {
        using var response = await FollowAsync(await SeedUserAsync(), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unfollow_repeat_and_unknown_account_are_all_204()
    {
        var (a, b) = (await SeedUserAsync(), await SeedUserAsync());
        using var follow = await FollowAsync(a, b);

        using var first = await UnfollowAsync(a, b);
        using var repeat = await UnfollowAsync(a, b);
        using var unknown = await UnfollowAsync(a, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeat.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, unknown.StatusCode);
    }

    [Fact]
    public async Task Unfollow_without_user_header_is_401()
    {
        using var response = await UnfollowAsync(null, await SeedUserAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Self_unfollow_is_400()
    {
        var a = await SeedUserAsync();

        using var response = await UnfollowAsync(a, a);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private Task<HttpResponseMessage> FollowAsync(Guid? userId, Guid target) => SendAsync(userId, $"/users/{target}/follow");

    private Task<HttpResponseMessage> UnfollowAsync(Guid? userId, Guid target) => SendAsync(userId, $"/users/{target}/unfollow");

    private async Task<HttpResponseMessage> SendAsync(Guid? userId, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (userId is not null)
        {
            request.Headers.Add(CurrentUser.HeaderName, userId.ToString());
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
