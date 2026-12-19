using System.Net;
using System.Net.Http.Json;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Api;

/// <summary>HTTP contract of POST /users (study project: no auth, the caller just creates an identity to put in X-User-Id).</summary>
public sealed class PostUsersEndpointTests : IClassFixture<PostgresFixture>, IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _http;

    public PostUsersEndpointTests(PostgresFixture postgres)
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

    [Fact]
    public async Task Creates_the_user_and_returns_its_id()
    {
        var email = $"ana-{Guid.NewGuid():N}@example.com";

        using var response = await _http.PostAsJsonAsync("/users", new { name = " Ana ", email = email.ToUpperInvariant() });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<UserBody>();
        Assert.NotNull(body);
        Assert.Equal($"/users/{body.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal("Ana", body.Name);
        Assert.Equal(email, body.Email); // normalized by the domain

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        Assert.True(await db.Users.AnyAsync(u => u.Id == body.Id));
    }

    [Fact]
    public async Task Same_email_twice_is_409_and_writes_nothing_new()
    {
        var email = $"dup-{Guid.NewGuid():N}@example.com";
        using var first = await _http.PostAsJsonAsync("/users", new { name = "Ana", email });

        using var second = await _http.PostAsJsonAsync("/users", new { name = "Other", email });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    [Theory]
    [InlineData("", "a@example.com")]
    [InlineData("Ana", "")]
    [InlineData("Ana", "not-an-email")]
    public async Task Invalid_body_is_400(string name, string email)
    {
        using var response = await _http.PostAsJsonAsync("/users", new { name, email });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record UserBody(Guid Id, string Name, string Email);
}
