namespace Instagram.Application.Follows;

public interface IRevertFamousFollowing
{
    Task<RevertResult> ExecuteAsync(BecameNormal message, CancellationToken cancellationToken);
}

/// <param name="Followers">Followers cleaned up.</param>
/// <param name="Stopped">The account is famous again, so nothing was written.</param>
public readonly record struct RevertResult(int Followers, bool Stopped);
