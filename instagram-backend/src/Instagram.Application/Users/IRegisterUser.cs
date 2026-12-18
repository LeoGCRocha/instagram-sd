using Instagram.Domain;

namespace Instagram.Application.Users;

public interface IRegisterUser
{
    /// <summary>Creates a user. Returns <c>null</c> when the email is taken. Throws <see cref="ArgumentException"/> for an invalid name or email.</summary>
    Task<User?> ExecuteAsync(string name, string email, CancellationToken cancellationToken);
}
