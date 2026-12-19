namespace Instagram.Application.Photos.Upload;

public enum RequestPhotoUploadOutcome
{
    /// <summary>This call created the photo (HTTP 201).</summary>
    Created,

    /// <summary>The key was already used for the same request: same photo, freshly signed URL (HTTP 200).</summary>
    Replayed,

    /// <summary>The owner does not exist (HTTP 404 or 401 once auth exists).</summary>
    OwnerNotFound,

    /// <summary>The key was already used for a DIFFERENT request body (HTTP 422).</summary>
    KeyReusedWithDifferentRequest,
}

/// <summary><see cref="Upload"/> is set only for <see cref="RequestPhotoUploadOutcome.Created"/> and <see cref="RequestPhotoUploadOutcome.Replayed"/>.</summary>
public sealed record RequestPhotoUploadResult(RequestPhotoUploadOutcome Outcome, Guid? PhotoId = null, PresignedUpload? Upload = null);
