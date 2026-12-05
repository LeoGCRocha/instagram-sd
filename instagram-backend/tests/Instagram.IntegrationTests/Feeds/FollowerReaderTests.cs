using Instagram.Application.Feeds;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Feeds;

public sealed class FollowerReaderTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private readonly IFollowerReader _reader;

    public FollowerReaderTests(PostgresFixture postgres)
    {
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
        _reader = _services.GetRequiredService<IFollowerReader>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Pages_cover_every_follower_exactly_once_in_database_order()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 10);

        var pages = await ReadAllPagesAsync(seeded.AccountId, pageSize: 3);

        Assert.Equal([3, 3, 3, 1], pages.Select(p => p.Count));
        var all = pages.SelectMany(p => p).ToList();
        Assert.Equal(seeded.FollowerIds.Order(), all.Order());
        Assert.Equal(10, all.Distinct().Count());
        Assert.True(IsStrictlyAscending(all)); // the order Postgres sorts uuids in, which the cursor depends on
    }

    [Fact]
    public async Task An_exact_multiple_of_the_page_size_ends_with_an_empty_page()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 6);

        var pages = await ReadAllPagesAsync(seeded.AccountId, pageSize: 3);

        Assert.Equal([3, 3], pages.Select(p => p.Count));
    }

    [Fact]
    public async Task Only_the_requested_accounts_followers_are_returned()
    {
        var first = await FollowGraph.SeedAsync(_contexts, 4);
        var second = await FollowGraph.SeedAsync(_contexts, 5);

        var page = await _reader.GetFollowerPageAsync(first.AccountId, null, 100, CancellationToken.None);

        Assert.Equal(first.FollowerIds.Order(), page.Order());
        Assert.Empty(page.Intersect(second.FollowerIds));
    }

    [Fact]
    public async Task An_account_without_followers_returns_an_empty_page()
    {
        var loner = await FollowGraph.AddUserAsync(_contexts);

        Assert.Empty(await _reader.GetFollowerPageAsync(loner.Id, null, 10, CancellationToken.None));
    }

    private async Task<List<IReadOnlyList<Guid>>> ReadAllPagesAsync(Guid accountId, int pageSize)
    {
        var pages = new List<IReadOnlyList<Guid>>();
        Guid? cursor = null;
        while (true)
        {
            var page = await _reader.GetFollowerPageAsync(accountId, cursor, pageSize, CancellationToken.None);
            if (page.Count == 0)
            {
                return pages;
            }

            pages.Add(page);
            cursor = page[^1];
            if (page.Count < pageSize)
            {
                return pages;
            }
        }
    }

    // Postgres compares uuids byte by byte, most significant first. .NET's Guid ordering differs, so compare bytes.
    private static bool IsStrictlyAscending(IReadOnlyList<Guid> ids) =>
        ids.Zip(ids.Skip(1), (a, b) => a.ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(b.ToByteArray(bigEndian: true)) < 0)
            .All(ok => ok);
}
