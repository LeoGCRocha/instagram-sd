using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Instagram.IntegrationTests.Api;

/// <summary>Every response names its trace, and an incoming W3C traceparent is continued, so a caller can correlate logs.</summary>
public sealed class TraceHeaderTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
        .UseSetting("ConnectionStrings:Postgres", "Host=localhost;Database=unused")
        .UseSetting("ConnectionStrings:Redis", "localhost:6379")
        .UseSetting("Aws:PublicServiceUrl", "http://localhost:4566")
        .UseSetting("S3:Bucket", "instagram-photos"));

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_response_carries_the_trace_id()
    {
        using var http = _factory.CreateClient();

        using var response = await http.GetAsync("/healthz");

        var traceId = Assert.Single(response.Headers.GetValues("X-Trace-Id"));
        Assert.Matches("^[0-9a-f]{32}$", traceId);
    }

    [Fact]
    public async Task An_incoming_traceparent_is_continued()
    {
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/healthz");
        request.Headers.Add("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");

        using var response = await http.SendAsync(request);

        Assert.Equal("0af7651916cd43dd8448eb211c80319c", Assert.Single(response.Headers.GetValues("X-Trace-Id")));
    }
}
