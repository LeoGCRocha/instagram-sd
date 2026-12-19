namespace Instagram.Application.Follows;

/// <summary>
/// Maintains <c>famousFollowing:{userId}</c>, the SET of famous accounts a user follows. Every call is idempotent.
/// Adds are guarded like the feed windows: a set that does not exist is never created by an add, because a set holding
/// one account looks complete. Sets are created only by the per-user rebuild from Postgres (which also writes the
/// "built" marker), so a user without a set simply rebuilds on the next feed read and sees the new account then.
/// </summary>
public interface IFamousFollowingWriter
{
    /// <summary>True when written; false when the user's set does not exist.</summary>
    Task<bool> AddAsync(Guid userId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>One pipelined round trip for a page of users (keep it to about a thousand). Returns how many sets were written.</summary>
    Task<int> AddToManyAsync(IReadOnlyCollection<Guid> userIds, Guid accountId, CancellationToken cancellationToken);

    Task RemoveAsync(Guid userId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>SREM for a page of users in one pipelined round trip. A missing set is a no-op.</summary>
    Task RemoveFromManyAsync(IReadOnlyCollection<Guid> userIds, Guid accountId, CancellationToken cancellationToken);
}
