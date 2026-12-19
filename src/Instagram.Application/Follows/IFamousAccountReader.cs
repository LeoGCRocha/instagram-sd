namespace Instagram.Application.Follows;

/// <summary>"Is this account famous?" Cache (<c>famousFlag:{id}</c>) first, <c>users.is_famous</c> on a miss.</summary>
public interface IFamousAccountReader
{
    /// <summary>False for an unknown account.</summary>
    Task<bool> IsFamousAsync(Guid accountId, CancellationToken cancellationToken);
}
