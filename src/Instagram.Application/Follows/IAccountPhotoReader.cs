using Instagram.Domain;

namespace Instagram.Application.Follows;

public interface IAccountPhotoReader
{
    /// <summary>Newest Uploaded photos of one account, newest first, at most <paramref name="limit"/>. Served by the (owner_id, created_at DESC, id DESC) partial index.</summary>
    Task<IReadOnlyList<FeedEntry>> GetNewestAsync(Guid accountId, int limit, CancellationToken cancellationToken);
}
