using Instagram.Domain;

namespace Instagram.Domain.Tests;

public sealed class FeedCursorTests
{
    [Fact]
    public void Encode_then_parse_round_trips()
    {
        var cursor = new FeedCursor(1_796_000_000_123_456, Guid.CreateVersion7());

        Assert.True(FeedCursor.TryParse(cursor.Encode(), out var parsed));
        Assert.Equal(cursor, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64 !!")]
    [InlineData("aGVsbG8")] // "hello": valid base64url, wrong shape
    public void Garbage_is_rejected(string? value)
    {
        Assert.False(FeedCursor.TryParse(value, out _));
    }

    [Fact]
    public void A_negative_score_is_rejected()
    {
        var forged = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"-1:{Guid.NewGuid():N}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        Assert.False(FeedCursor.TryParse(forged, out _));
    }

    [Fact]
    public void IsBefore_orders_by_score_then_photo_id()
    {
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var high = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var cursor = new FeedCursor(10, high);

        Assert.True(cursor.IsBefore(new FeedEntry(Guid.NewGuid(), 9)));
        Assert.True(cursor.IsBefore(new FeedEntry(low, 10)));
        Assert.False(cursor.IsBefore(new FeedEntry(high, 10))); // the cursor itself is not on the next page
        Assert.False(cursor.IsBefore(new FeedEntry(Guid.NewGuid(), 11)));
    }
}
