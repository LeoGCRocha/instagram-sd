using Instagram.Application.Follows;
using Instagram.Application.Photos;

namespace Instagram.Application.Feeds;

/// <summary>
/// docs/flows/06: a famous account writes only its own window (followers merge it on read), every other account fans
/// out to its followers' feeds. The famous window write is guarded, so a cold window stays absent until a rebuild.
/// Both paths are idempotent, which makes a redelivered event harmless.
/// </summary>
public sealed class HandlePhotoUploaded(
    IFamousAccountReader accounts,
    IFeedWindows windows,
    FanOutToFollowers fanOut)
{
    public async Task<PhotoUploadedOutcome> ExecuteAsync(PhotoUploaded photo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);

        if (await accounts.IsFamousAsync(photo.OwnerId, cancellationToken))
        {
            var written = await windows.AddToFamousWindowAsync(photo.OwnerId, photo, cancellationToken);
            return new PhotoUploadedOutcome(AccountWasFamous: true, Followers: 0, FeedsWritten: 0, WindowWritten: written);
        }

        var result = await fanOut.ExecuteAsync(photo, cancellationToken);
        return new PhotoUploadedOutcome(
            AccountWasFamous: false, result.Followers, result.FeedsWritten, WindowWritten: false);
    }
}

/// <param name="AccountWasFamous">Which branch ran.</param>
/// <param name="Followers">Followers visited (fan-out branch only).</param>
/// <param name="FeedsWritten">Feeds written (fan-out branch only).</param>
/// <param name="WindowWritten">The famous window existed and got the photo (famous branch only).</param>
public readonly record struct PhotoUploadedOutcome(
    bool AccountWasFamous, int Followers, int FeedsWritten, bool WindowWritten);
