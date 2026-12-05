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

    /// <summary>
    /// Moves the photo to <paramref name="status"/>, enforcing the lifecycle invariants:
    /// <list type="bullet">
    /// <item>Pending is the start state and never a target.</item>
    /// <item>Pending moves to Uploaded or Error; both are terminal and cannot change afterwards.</item>
    /// <item>Repeating the terminal state the photo is already in is a no-op, so replayed events are safe.</item>
    /// <item>Uploaded stamps <see cref="UploadedAt"/>; Error needs a <paramref name="failureReason"/>.</item>
    /// </list>
    /// Prefer <see cref="MarkUploaded"/> and <see cref="MarkFailed"/> when the outcome is known at the call site.
    /// </summary>
    /// <exception cref="InvalidOperationException">The photo already reached a different terminal state.</exception>
    public void SetStatus(PhotoStatus status, string? failureReason = null, TimeProvider? time = null)
    {
        switch (status)
        {
            case PhotoStatus.Pending:
                throw new ArgumentOutOfRangeException(nameof(status), status, "A photo cannot go back to Pending.");
            case PhotoStatus.Uploaded or PhotoStatus.Error when status == Status:
                return;
            case PhotoStatus.Uploaded or PhotoStatus.Error:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown photo status.");
        }

        if (Status != PhotoStatus.Pending)
        {
            throw new InvalidOperationException($"Photo {Id} is {Status}; a terminal status cannot change to {status}.");
        }

        if (status == PhotoStatus.Uploaded)
        {
            MarkUploaded(time ?? TimeProvider.System);
        }
        else
        {
            MarkFailed(failureReason!); // MarkFailed rejects null and blank reasons
        }
    }
}
