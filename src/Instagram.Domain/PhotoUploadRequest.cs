namespace Instagram.Domain;

/// <summary>
/// Idempotency record for POST /photos. The unique key (OwnerId, IdempotencyKey) is the arbiter
/// when two identical requests race: the loser of the insert returns the winner's photo.
/// </summary>
public sealed class PhotoUploadRequest
{
    public const int MaxKeyLength = 128;

    public Guid OwnerId { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public Guid PhotoId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private PhotoUploadRequest() { } // EF Core

    public static PhotoUploadRequest Create(Guid ownerId, string idempotencyKey, Guid photoId, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(idempotencyKey.Length, MaxKeyLength, nameof(idempotencyKey));

        if (ownerId == Guid.Empty || photoId == Guid.Empty)
        {
            throw new ArgumentException("Owner and photo ids are required.");
        }

        return new PhotoUploadRequest
        {
            OwnerId = ownerId,
            IdempotencyKey = idempotencyKey,
            PhotoId = photoId,
            CreatedAt = Clock.UtcNow(time),
        };
    }
}
