namespace Instagram.Application.Follows;

/// <summary>Maintains <c>famousFollowing:{userId}</c>, the SET of famous accounts a user follows. Both calls are idempotent.</summary>
public interface IFamousFollowingWriter
{
    Task AddAsync(Guid userId, Guid accountId, CancellationToken cancellationToken);

    Task RemoveAsync(Guid userId, Guid accountId, CancellationToken cancellationToken);
}
