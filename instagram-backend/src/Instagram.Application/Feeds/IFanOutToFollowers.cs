using Instagram.Application.Photos;

namespace Instagram.Application.Feeds;

public interface IFanOutToFollowers
{
    Task<FanOutResult> ExecuteAsync(PhotoUploaded photo, CancellationToken cancellationToken);
}
