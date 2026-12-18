using Instagram.Domain;

namespace Instagram.Application.Users;

public interface IUserRepository
{
    /// <summary>Inserts the user; <c>false</c> when the email is already taken (nothing is written).</summary>
    Task<bool> TryAddAsync(User user, CancellationToken cancellationToken);
}
