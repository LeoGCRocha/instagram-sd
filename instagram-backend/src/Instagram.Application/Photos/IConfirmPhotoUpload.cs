namespace Instagram.Application.Photos;

/// <summary>Applies an S3 "object created" event to its photo. Callers depend on this, not on the implementation.</summary>
public interface IConfirmPhotoUpload
{
    Task<ConfirmUploadOutcome> ExecuteAsync(string objectKey, long uploadedSizeBytes, CancellationToken cancellationToken);
}
