using Instagram.Domain;

namespace Instagram.Domain.Tests;

public sealed class PhotoSetStatusTests
{
    private static Photo NewPhoto() => Photo.Create(Guid.CreateVersion7(), "t", null, "image/png", 10, TimeProvider.System);

    [Fact]
    public void Uploaded_from_pending_stamps_the_upload_time()
    {
        var photo = NewPhoto();

        photo.SetStatus(PhotoStatus.Uploaded);

        Assert.Equal(PhotoStatus.Uploaded, photo.Status);
        Assert.NotNull(photo.UploadedAt);
    }

    [Fact]
    public void Error_from_pending_requires_a_reason_and_records_it()
    {
        var photo = NewPhoto();

        Assert.ThrowsAny<ArgumentException>(() => photo.SetStatus(PhotoStatus.Error));
        Assert.Equal(PhotoStatus.Pending, photo.Status);

        photo.SetStatus(PhotoStatus.Error, "size mismatch");

        Assert.Equal(PhotoStatus.Error, photo.Status);
        Assert.Equal("size mismatch", photo.FailureReason);
    }

    [Fact]
    public void Pending_is_never_a_valid_target()
    {
        var photo = NewPhoto();

        Assert.Throws<ArgumentOutOfRangeException>(() => photo.SetStatus(PhotoStatus.Pending));
    }

    [Fact]
    public void Repeating_the_same_terminal_status_is_a_no_op()
    {
        var photo = NewPhoto();
        photo.SetStatus(PhotoStatus.Uploaded);
        var stamped = photo.UploadedAt;

        photo.SetStatus(PhotoStatus.Uploaded);

        Assert.Equal(PhotoStatus.Uploaded, photo.Status);
        Assert.Equal(stamped, photo.UploadedAt);
    }

    [Fact]
    public void A_terminal_status_cannot_change_to_a_different_one()
    {
        var photo = NewPhoto();
        photo.SetStatus(PhotoStatus.Uploaded);

        Assert.Throws<InvalidOperationException>(() => photo.SetStatus(PhotoStatus.Error, "late failure"));
        Assert.Equal(PhotoStatus.Uploaded, photo.Status);
        Assert.Null(photo.FailureReason);
    }

    [Fact]
    public void Unknown_status_values_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewPhoto().SetStatus((PhotoStatus)99));
    }
}
