namespace Instagram.Domain;

public sealed class Photo
{
    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public string Title { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>S3 key, derived from ids at creation; never from user input.</summary>
    public string ObjectKey { get; private set; } = null!;

    /// <summary>Declared at upload request; the worker verifies the stored object against both.</summary>
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }

    public PhotoStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? UploadedAt { get; private set; }

    private Photo() { } // EF Core

    public static Photo Create(
        Guid ownerId, string title, string? description, string contentType, long sizeBytes, TimeProvider time)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("Owner is required.", nameof(ownerId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(title.Trim().Length, PhotoLimits.MaxTitleLength, nameof(title));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(description?.Length ?? 0, PhotoLimits.MaxDescriptionLength, nameof(description));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sizeBytes, PhotoLimits.MaxSizeBytes, nameof(sizeBytes));

        if (!PhotoLimits.AllowedContentTypes.Contains(contentType ?? string.Empty))
        {
            throw new ArgumentException($"Content type '{contentType}' is not allowed.", nameof(contentType));
        }

        var id = Guid.CreateVersion7();
        return new Photo
        {
            Id = id,
            OwnerId = ownerId,
            Title = title.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            ObjectKey = $"photos/{ownerId}/{id}",
            ContentType = contentType!.ToLowerInvariant(),
            SizeBytes = sizeBytes,
            Status = PhotoStatus.Pending,
            CreatedAt = Clock.UtcNow(time),
        };
    }

    /// <summary>
    /// Pending to Uploaded. Returns false when the photo already left Pending, so a redelivered
    /// event is a no-op. Persist with a conditional update (WHERE status = 'pending').
    /// </summary>
    public bool MarkUploaded(TimeProvider time)
    {
        if (Status != PhotoStatus.Pending)
        {
            return false;
        }

        Status = PhotoStatus.Uploaded;
        UploadedAt = Clock.UtcNow(time);
        return true;
    }

    /// <summary>Pending to Error, with the reason the worker rejected the object.</summary>
    public bool MarkFailed(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (Status != PhotoStatus.Pending)
        {
            return false;
        }

        Status = PhotoStatus.Error;
        FailureReason = reason.Trim();
        return true;
    }

    /// <summary>Set the photo status based in the invariants.</summary>
    public void SetStatus(PhotoStatus status)
    {
        // @claude add some invariations
        Status = status;
    }
}
