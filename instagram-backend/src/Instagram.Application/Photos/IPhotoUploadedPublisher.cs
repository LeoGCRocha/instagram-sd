namespace Instagram.Application.Photos;

public interface IPhotoUploadedPublisher
{
    /// <summary>Publishes the event. A failure throws, so the caller's message is retried rather than lost.</summary>
    Task PublishAsync(PhotoUploaded message, CancellationToken cancellationToken);
}
