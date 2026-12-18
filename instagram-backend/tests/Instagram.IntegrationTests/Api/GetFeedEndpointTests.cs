using System.Net;
using Instagram.Api.Http;
using Instagram.Api.Photos;
using Instagram.Application.Feeds;
using Instagram.Domain;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Instagram.IntegrationTests.Api;

/// <summary>HTTP contract of GET /feed. Validation happens before the use case, so these need no feed logic.</summary>
public sealed class GetFeedEndpointTests : IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _http;

    public GetFeedEndpointTests(PostgresFixture postgres, RedisFixture redis)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseSetting("ConnectionStrings:Postgres", postgres.ConnectionString)
            .UseSetting("ConnectionStrings:Redis", redis.ConnectionString)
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
    public async Task Missing_user_header_is_401()
    {
        using var response = await GetAsync("/feed", userId: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/feed?cursor=garbage")]
    [InlineData("/feed?limit=0")]
    [InlineData("/feed?limit=51")]
    public async Task Invalid_cursor_or_limit_is_400(string url)
    {
        using var response = await GetAsync(url, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_valid_request_is_200_with_the_feed_page()
    {
        var cursor = new FeedCursor(1, Guid.CreateVersion7()).Encode();

        using var response = await GetAsync($"/feed?limit={FeedLimits.DefaultPageSize}&cursor={cursor}", Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // red until GetFeed exists
    }

    private async Task<HttpResponseMessage> GetAsync(string url, Guid? userId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (userId is not null)
        {
            request.Headers.Add(CurrentUser.HeaderName, userId.ToString());
        }

        return await _http.SendAsync(request);
    }
}
