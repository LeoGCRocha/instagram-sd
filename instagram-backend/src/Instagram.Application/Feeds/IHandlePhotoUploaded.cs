using Instagram.Application.Photos;

namespace Instagram.Application.Feeds;

public interface IHandlePhotoUploaded
{
    Task<PhotoUploadedOutcome> ExecuteAsync(PhotoUploaded photo, CancellationToken cancellationToken);
}

/// <param name="AccountWasFamous">Which branch ran.</param>
/// <param name="Followers">Followers visited (fan-out branch only).</param>
/// <param name="FeedsWritten">Feeds written (fan-out branch only).</param>
/// <param name="WindowWritten">The famous window existed and got the photo (famous branch only).</param>
public readonly record struct PhotoUploadedOutcome(
    bool AccountWasFamous, int Followers, int FeedsWritten, bool WindowWritten);
