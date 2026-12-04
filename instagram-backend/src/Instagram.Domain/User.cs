namespace Instagram.Domain;

public sealed class User
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string Email { get; private set; } = null!;

    private User() { } // EF Core

    public static User Create(string name, string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        if (!email.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("Email must contain '@'.", nameof(email));
        }

        return new User
        {
            Id = Guid.CreateVersion7(),
            Name = name.Trim(),
            Email = email.Trim().ToLowerInvariant(),
        };
    }
}
