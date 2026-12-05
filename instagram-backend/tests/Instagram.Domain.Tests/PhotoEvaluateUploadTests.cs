using Instagram.Domain;

namespace Instagram.Domain.Tests;

public sealed class PhotoEvaluateUploadTests
{
    private static Photo NewPhoto(long size = 2_000) =>
        Photo.Create(Guid.CreateVersion7(), "t", null, "image/png", size, TimeProvider.System);

    [Fact]
    public void Pending_photo_with_the_declared_size_is_confirmed()
    {
        Assert.Equal(UploadVerdictKind.Confirm, NewPhoto().EvaluateUpload(2_000).Kind);
    }

    [Fact]
    public void Pending_photo_with_another_size_is_rejected_with_both_sizes_in_the_reason()
    {
        var verdict = NewPhoto().EvaluateUpload(9_999);

        Assert.Equal(UploadVerdictKind.Reject, verdict.Kind);
        Assert.Contains("9999", verdict.Reason, StringComparison.Ordinal);
        Assert.Contains("2000", verdict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Uploaded_photo_reports_a_replay_whatever_the_size()
    {
        var photo = NewPhoto();
        photo.MarkUploaded(TimeProvider.System);

        Assert.Equal(UploadVerdictKind.AlreadyConfirmed, photo.EvaluateUpload(2_000).Kind);
        Assert.Equal(UploadVerdictKind.AlreadyConfirmed, photo.EvaluateUpload(1).Kind);
    }

    [Fact]
    public void Failed_photo_stays_rejected()
    {
        var photo = NewPhoto();
        photo.MarkFailed("size mismatch");

        Assert.Equal(UploadVerdictKind.AlreadyRejected, photo.EvaluateUpload(2_000).Kind);
    }

    [Fact]
    public void Evaluating_never_changes_the_photo()
    {
        var photo = NewPhoto();

        photo.EvaluateUpload(9_999);
        photo.EvaluateUpload(2_000);

        Assert.Equal(PhotoStatus.Pending, photo.Status);
        Assert.Null(photo.UploadedAt);
        Assert.Null(photo.FailureReason);
    }
}
