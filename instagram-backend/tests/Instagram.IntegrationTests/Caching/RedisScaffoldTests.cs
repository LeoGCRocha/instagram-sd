using Instagram.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Caching;

public sealed class RedisScaffoldTests : IClassFixture<RedisFixture>
{
    private readonly RedisFixture _redis;

    public RedisScaffoldTests(RedisFixture redis) => _redis = redis;

    [Fact]
    public async Task AddRedis_registers_one_shared_connected_multiplexer()
    {
        await using var services = new ServiceCollection().AddRedis(_redis.ConnectionString).BuildServiceProvider();

        var first = services.GetRequiredService<IConnectionMultiplexer>();
        var second = services.GetRequiredService<IConnectionMultiplexer>();

        Assert.Same(first, second);
        Assert.True(first.IsConnected);
        Assert.True(await first.GetDatabase().PingAsync() >= TimeSpan.Zero);
    }

    [Fact]
    public async Task Keys_from_the_design_round_trip_through_real_redis()
    {
        await using var services = new ServiceCollection().AddRedis(_redis.ConnectionString).BuildServiceProvider();
        var db = services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var user = Guid.CreateVersion7();

        await db.SetAddAsync(RedisKeys.FamousFollowing(user), "account-1");
        await db.StringSetAsync(RedisKeys.FamousFlag(user), "1", RedisKeys.FamousPostsTtl);

        Assert.True(await db.SetContainsAsync($"famousFollowing:{user}", "account-1"));
        Assert.Equal("1", await db.StringGetAsync($"famousFlag:{user}"));
    }

    [Fact]
    public void Keys_follow_the_formats_in_the_design()
    {
        var id = Guid.Parse("0197a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");

        Assert.Equal($"feed:{id}", RedisKeys.Feed(id));
        Assert.Equal($"famousFollowing:{id}", RedisKeys.FamousFollowing(id));
        Assert.Equal($"famousPosts:{id}", RedisKeys.FamousPosts(id));
        Assert.Equal($"famousFlag:{id}", RedisKeys.FamousFlag(id));
        Assert.Equal(50, RedisKeys.FeedMaxLength);
        Assert.Equal(TimeSpan.FromHours(24), RedisKeys.FamousPostsTtl);
        Assert.Equal(TimeSpan.FromDays(1), RedisKeys.FamousFlagTtl);
        Assert.Equal(50, RedisKeys.FamousPostsMaxLength);
    }
}
