using Instagram.Domain;

namespace Instagram.Domain.Tests;

public sealed class DomainTests
{
    private static readonly TimeProvider Time = new FixedTime(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.FromHours(-3)).AddTicks(7));

    [Fact]
    public void User_gets_a_uuidv7_and_normalized_email()
    {
        var user = User.Create(" Ana ", " ANA@Example.com ");

        Assert.Equal(7, user.Id.Version);
        Assert.Equal("Ana", user.Name);
        Assert.Equal("ana@example.com", user.Email);
        Assert.NotEqual(user.Id, User.Create("Bo", "bo@example.com").Id);
    }

    [Fact]
    public void Photo_starts_pending_with_a_derived_key_and_microsecond_utc_timestamp()
    {
        var owner = Guid.CreateVersion7();

        var photo = Photo.Create(owner, " Sunset ", "  ", "IMAGE/JPEG", 2_000_000, Time);

        Assert.Equal(PhotoStatus.Pending, photo.Status);
        Assert.Equal("Sunset", photo.Title);
        Assert.Null(photo.Description);
        Assert.Equal("image/jpeg", photo.ContentType);
        Assert.Equal($"photos/{owner}/{photo.Id}", photo.ObjectKey);
        Assert.Equal(TimeSpan.Zero, photo.CreatedAt.Offset);
        Assert.Equal(0, photo.CreatedAt.Ticks % 10);
    }

    [Theory]
    [InlineData("image/gif", 1000)]
    [InlineData("image/jpeg", 0)]
    [InlineData("image/jpeg", PhotoLimits.MaxSizeBytes + 1)]
    public void Photo_rejects_invalid_content_type_or_size(string contentType, long size) =>
        Assert.ThrowsAny<ArgumentException>(
            () => Photo.Create(Guid.CreateVersion7(), "t", null, contentType, size, Time));

    [Fact]
    public void Photo_transitions_once_and_replays_are_no_ops()
    {
        var photo = Photo.Create(Guid.CreateVersion7(), "t", null, "image/png", 10, Time);

        Assert.True(photo.MarkUploaded(Time));
        Assert.False(photo.MarkUploaded(Time));
        Assert.False(photo.MarkFailed("late failure"));
        Assert.Equal(PhotoStatus.Uploaded, photo.Status);
        Assert.NotNull(photo.UploadedAt);
        Assert.Null(photo.FailureReason);
    }

    [Fact]
    public void Photo_can_fail_with_a_reason_and_then_stays_failed()
    {
        var photo = Photo.Create(Guid.CreateVersion7(), "t", null, "image/png", 10, Time);

        Assert.True(photo.MarkFailed("size mismatch"));
        Assert.False(photo.MarkUploaded(Time));
        Assert.Equal(PhotoStatus.Error, photo.Status);
        Assert.Equal("size mismatch", photo.FailureReason);
    }

    [Fact]
    public void Follow_rejects_self_follow()
    {
        var id = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => UserFollow.Create(id, id, Time));
    }

    [Theory]
    [InlineData(10_000, false)]
    [InlineData(10_001, true)]
    public void Famous_means_more_than_the_threshold(long followers, bool expected) =>
        Assert.Equal(expected, FamousPolicy.IsFamous(followers));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
