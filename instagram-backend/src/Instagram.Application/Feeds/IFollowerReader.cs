namespace Instagram.Application.Feeds;

public interface IFollowerReader
{
    /// <summary>
    /// One page of an account's follower ids in ascending id order, strictly after <paramref name="afterFollowerId"/>
    /// (null for the first page). Keyset paging: the cost of a page does not grow with how deep it is.
    /// A page shorter than <paramref name="pageSize"/> is the last one.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetFollowerPageAsync(
        Guid accountId, Guid? afterFollowerId, int pageSize, CancellationToken cancellationToken);
}
