namespace Instagram.Application.Feeds;

/// <summary>Famous accounts a user follows (<c>famousFollowing:{userId}</c>, a SET).</summary>
public interface IFamousFollowingReader
{
    /// <summary>
    /// <c>SMEMBERS</c>. Empty when the user follows no famous account or the set is not built yet; the follow/famous
    /// flows (TODO step 4) own writing it, and on a miss they rebuild it from Postgres.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetAsync(Guid userId, CancellationToken cancellationToken);
}
