using Instagram.Domain;

namespace Instagram.Application.Photos;

/// <summary>
/// Applies an S3 "object created" event to its photo. The rules live in the domain
/// (<see cref="Photo.EvaluateUpload"/>); this class loads the photo and persists the verdict as one
/// conditional update. Confirming also records <see cref="PhotoUploaded"/> in the same transaction (outbox),
/// and a relay publishes it later, so no crash can separate the confirmation from its announcement.
/// Stateless, so one instance is shared by every concurrent handler.
/// </summary>
public sealed class ConfirmPhotoUpload(IPhotoRepository photos, TimeProvider time) : IConfirmPhotoUpload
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
                // False means a concurrent worker or a redelivery won the race. The winner recorded the event.
                var announcement = new PhotoUploaded(photo.Id, photo.OwnerId, photo.CreatedAt);
                return await photos.TryMarkUploadedAsync(photo.Id, time.GetUtcNow(), announcement, cancellationToken)
                    ? ConfirmUploadOutcome.Confirmed
                    : ConfirmUploadOutcome.AlreadyConfirmed;

            case UploadVerdictKind.AlreadyConfirmed:
                return ConfirmUploadOutcome.AlreadyConfirmed; // the confirming call already recorded the event

            case UploadVerdictKind.Reject:
                await photos.TryMarkFailedAsync(photo.Id, verdict.Reason!, cancellationToken);
                return ConfirmUploadOutcome.Rejected;

            default:
                return ConfirmUploadOutcome.Rejected;
        }
    }
}
