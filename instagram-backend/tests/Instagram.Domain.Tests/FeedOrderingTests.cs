using Instagram.Domain;

namespace Instagram.Domain.Tests;

public sealed class FeedOrderingTests
{
    [Fact]
    public void Score_is_microseconds_since_the_unix_epoch()
    {
        Assert.Equal(0, FeedOrdering.ScoreOf(DateTimeOffset.UnixEpoch));
        Assert.Equal(1_000_000, FeedOrdering.ScoreOf(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        Assert.Equal(1, FeedOrdering.ScoreOf(DateTimeOffset.UnixEpoch.AddTicks(10))); // one microsecond
    }

    [Fact]
    public void Score_ignores_the_offset_it_was_written_with()
    {
        var utc = new DateTimeOffset(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);
        var local = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.FromHours(-3));

        Assert.Equal(FeedOrdering.ScoreOf(utc), FeedOrdering.ScoreOf(local));
    }

    [Fact]
    public void Score_round_trips_to_the_same_microsecond()
    {
        var createdAt = new DateTimeOffset(2026, 12, 5, 14, 9, 31, TimeSpan.Zero).AddTicks(7_207_460);

        Assert.Equal(createdAt, FeedOrdering.CreatedAtOf(FeedOrdering.ScoreOf(createdAt)));
    }

    [Fact]
    public void Score_is_exact_in_a_double_which_is_how_redis_stores_it()
    {
        var farFuture = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(10);

        var score = FeedOrdering.ScoreOf(farFuture);

        Assert.Equal(score, (long)(double)score);
    }

    [Fact]
    public void Later_photos_always_score_higher()
    {
        var first = FeedOrdering.ScoreOf(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        var second = FeedOrdering.ScoreOf(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero).AddTicks(10));

        Assert.True(second > first);
    }
}
