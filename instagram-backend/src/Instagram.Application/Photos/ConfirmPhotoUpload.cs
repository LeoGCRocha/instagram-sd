using Instagram.Domain;

namespace Instagram.Application.Photos;

/// <summary>
/// Applies an S3 "object created" event to its photo and announces the result. The rules live in the
/// domain (<see cref="Photo.EvaluateUpload"/>); this class loads the photo, persists the verdict as one
/// conditional update, and publishes <see cref="PhotoUploaded"/>.
/// Stateless, so one instance is shared by every concurrent handler.
/// </summary>
public sealed class ConfirmPhotoUpload(IPhotoRepository photos, IPhotoUploadedPublisher publisher, TimeProvider time)
    : IConfirmPhotoUpload
{
    public async Task<ConfirmUploadOutcome> ExecuteAsync(
        string objectKey, long uploadedSizeBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectKey);

        var photo = await photos.FindByObjectKeyAsync(objectKey, cancellationToken);
        if (photo is null)
        {
            return ConfirmUploadOutcome.PhotoNotFound;
        }

        var verdict = photo.EvaluateUpload(uploadedSizeBytes);

        switch (verdict.Kind)
        {
            case UploadVerdictKind.Confirm:
                // False means a concurrent worker or a redelivery won the race: same result, no double work.
                var confirmed = await photos.TryMarkUploadedAsync(photo.Id, time.GetUtcNow(), cancellationToken);
                await PublishAsync(photo, cancellationToken);
                return confirmed ? ConfirmUploadOutcome.Confirmed : ConfirmUploadOutcome.AlreadyConfirmed;

            case UploadVerdictKind.AlreadyConfirmed:
                // Publish again on purpose: the attempt that confirmed the photo may have died before publishing.
                // The event is idempotent downstream, so a duplicate is harmless and a lost event is not.
                await PublishAsync(photo, cancellationToken);
                return ConfirmUploadOutcome.AlreadyConfirmed;

            case UploadVerdictKind.Reject:
                await photos.TryMarkFailedAsync(photo.Id, verdict.Reason!, cancellationToken);
                return ConfirmUploadOutcome.Rejected;

            default:
                return ConfirmUploadOutcome.Rejected;
        }
    }

    private Task PublishAsync(Photo photo, CancellationToken cancellationToken) =>
        publisher.PublishAsync(new PhotoUploaded(photo.Id, photo.OwnerId, photo.CreatedAt), cancellationToken);
}
