using Instagram.Domain;

namespace Instagram.Application.Users;

/// <summary>Study-project user creation: no credentials, the id goes in the <c>X-User-Id</c> header afterwards.</summary>
public sealed class RegisterUser(IUserRepository users)
{
    /// <summary>Creates a user. Returns <c>null</c> when the email is taken. Throws <see cref="ArgumentException"/> for an invalid name or email.</summary>
    public async Task<User?> ExecuteAsync(string name, string email, CancellationToken cancellationToken)
    {
        var user = User.Create(name, email); // validates and normalizes; nothing is written when it throws

        return await users.TryAddAsync(user, cancellationToken) ? user : null;
    }
}
