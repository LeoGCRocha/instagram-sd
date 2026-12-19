namespace Instagram.Application.Follows;

/// <summary>The truth, never a cache: <c>users.is_famous</c> in Postgres. For checks that must not read a stale flag.</summary>
public interface IFamousAccountSource
{
    /// <summary>False for an unknown account.</summary>
    Task<bool> IsFamousAsync(Guid accountId, CancellationToken cancellationToken);
}
