namespace Instagram.Application.Follows;

/// <summary>Postgres side of <c>famousFollowing</c>: the source for the per-user rebuild.</summary>
public interface IFamousFollowedReader
{
    /// <summary>Famous accounts the user follows, at most <paramref name="limit"/>. Read the PRIMARY (it feeds a rebuild).</summary>
    Task<IReadOnlyList<Guid>> GetAsync(Guid userId, int limit, CancellationToken cancellationToken);
}
