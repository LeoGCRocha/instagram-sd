using Testcontainers.Redis;

namespace Instagram.IntegrationTests.Caching;

/// <summary>One real Redis shared by every test in a class.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();

    public string ConnectionString => _redis.GetConnectionString();

    public Task InitializeAsync() => _redis.StartAsync();

    public async Task DisposeAsync() => await _redis.DisposeAsync();
}
