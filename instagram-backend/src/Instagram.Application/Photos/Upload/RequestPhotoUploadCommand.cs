namespace Instagram.Application.Photos.Upload;

/// <summary>Input of <c>POST /photos</c>. <see cref="OwnerId"/> comes from the caller's identity, never from the body.</summary>
public sealed record RequestPhotoUploadCommand(
    Guid OwnerId,
    string IdempotencyKey,
    string Title,
    string? Description,
    string ContentType,
    long SizeBytes);
