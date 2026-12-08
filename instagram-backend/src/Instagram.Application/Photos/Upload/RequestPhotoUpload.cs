using Instagram.Domain;

namespace Instagram.Application.Photos.Upload;

public sealed class RequestPhotoUpload(IPhotoRepository photos, IUploadUrlSigner signer, TimeProvider time) : IRequestPhotoUpload
{
    public async Task<RequestPhotoUploadResult> ExecuteAsync(RequestPhotoUploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var photo = Photo.Create(command.OwnerId, command.Title, command.Description, command.ContentType, command.SizeBytes, time);
        var request = PhotoUploadRequest.Create(command.OwnerId, command.IdempotencyKey, photo.Id, time);

        var result = await photos.CreatePendingAsync(photo, request, cancellationToken);

        return result.Status switch
        {
            CreatePendingStatus.Created => Issued(RequestPhotoUploadOutcome.Created, photo),
            CreatePendingStatus.OwnerNotFound => new RequestPhotoUploadResult(RequestPhotoUploadOutcome.OwnerNotFound),
            CreatePendingStatus.KeyAlreadyUsed when SameRequest(result.Photo!, photo) =>
                Issued(RequestPhotoUploadOutcome.Replayed, result.Photo!),
            CreatePendingStatus.KeyAlreadyUsed => new RequestPhotoUploadResult(RequestPhotoUploadOutcome.KeyReusedWithDifferentRequest),
            _ => throw new InvalidOperationException($"Unexpected status {result.Status}."),
        };
    }

    private RequestPhotoUploadResult Issued(RequestPhotoUploadOutcome outcome, Photo photo) =>
        new(outcome, photo.Id, signer.SignPut(photo));

    private static bool SameRequest(Photo stored, Photo asked) =>
        stored.Title == asked.Title
        && stored.Description == asked.Description
        && stored.ContentType == asked.ContentType
        && stored.SizeBytes == asked.SizeBytes;
}
