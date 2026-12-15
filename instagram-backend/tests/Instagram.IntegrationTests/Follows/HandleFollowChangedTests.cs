using Instagram.Application.Follows;
using Instagram.Domain;

namespace Instagram.IntegrationTests.Follows;

/// <summary>docs/flows/03 branch table, against fakes: which effect each (famous?, kind) pair triggers.</summary>
public sealed class HandleFollowChangedTests
{
    private static readonly Guid A = Guid.CreateVersion7();
    private static readonly Guid B = Guid.CreateVersion7();
    private readonly Fake _fake = new();

    private Task<FollowChangedOutcome> RunAsync(FollowChangeKind kind, bool famous, bool flips = false)
    {
        _fake.Famous = famous;
        _fake.Flips = flips;
        return new HandleFollowChanged(_fake, _fake, _fake, _fake, _fake).ExecuteAsync(
            new FollowChanged(A, B, kind, DateTimeOffset.UtcNow), CancellationToken.None);
    }

    [Fact]
    public async Task Follow_of_a_famous_account_adds_it_to_famousFollowing_only()
    {
        await RunAsync(FollowChangeKind.Follow, famous: true);

        Assert.Equal(["add"], _fake.Calls.Where(c => c != "flip"));
    }

    [Fact]
    public async Task Unfollow_of_a_famous_account_removes_it_from_famousFollowing_only()
    {
        await RunAsync(FollowChangeKind.Unfollow, famous: true);

        Assert.Equal(["remove"], _fake.Calls.Where(c => c != "flip"));
    }

    [Fact]
    public async Task Follow_of_a_normal_account_merges_its_newest_photos_and_clears_the_empty_marker()
    {
        await RunAsync(FollowChangeKind.Follow, famous: false);

        Assert.Equal(["newest:50", "merge:2", "clear-empty"], _fake.Calls.Where(c => c != "flip"));
    }

    [Fact]
    public async Task Unfollow_of_a_normal_account_drops_the_feed_so_the_next_read_rebuilds_it()
    {
        await RunAsync(FollowChangeKind.Unfollow, famous: false);

        Assert.Equal(["delete-feed"], _fake.Calls.Where(c => c != "flip"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_outcome_reports_the_flip_made_by_this_call(bool flips)
    {
        var outcome = await RunAsync(FollowChangeKind.Follow, famous: false, flips);

        Assert.Equal(flips, outcome.BecameFamous);
        Assert.Contains("flip", _fake.Calls); // the flip is tried after either branch
    }

    private sealed class Fake : IFamousAccountReader, IFamousFollowingWriter, IFeedFollowEffects, IAccountPhotoReader, IFamousTransitions
    {
        public List<string> Calls { get; } = [];
        public bool Famous { get; set; }
        public bool Flips { get; set; }

        public Task<bool> IsFamousAsync(Guid accountId, CancellationToken ct) => Task.FromResult(Famous);
        public async Task<bool> AddAsync(Guid userId, Guid accountId, CancellationToken ct)
        {
            await Log("add");
            return true;
        }

        public Task<int> AddToManyAsync(IReadOnlyCollection<Guid> userIds, Guid accountId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task RemoveAsync(Guid userId, Guid accountId, CancellationToken ct) => Log("remove");
        public Task DeleteFeedAsync(Guid userId, CancellationToken ct) => Log("delete-feed");
        public Task ClearEmptyMarkerAsync(Guid userId, CancellationToken ct) => Log("clear-empty");

        public Task<bool> MergeIntoFeedAsync(Guid userId, IReadOnlyCollection<FeedEntry> entries, CancellationToken ct)
        {
            Calls.Add($"merge:{entries.Count}");
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<FeedEntry>> GetNewestAsync(Guid accountId, int limit, CancellationToken ct)
        {
            Calls.Add($"newest:{limit}");
            return Task.FromResult<IReadOnlyList<FeedEntry>>([new(Guid.CreateVersion7(), 1), new(Guid.CreateVersion7(), 2)]);
        }

        public Task<bool> TryMarkFamousAsync(Guid accountId, CancellationToken ct)
        {
            Calls.Add("flip");
            return Task.FromResult(Flips);
        }

        private Task Log(string call)
        {
            Calls.Add(call);
            return Task.CompletedTask;
        }
    }
}
