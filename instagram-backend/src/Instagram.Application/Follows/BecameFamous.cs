namespace Instagram.Application.Follows;

/// <summary>Outbox event recorded in the same statement that flips <c>users.is_famous</c> (docs/flows/04 consumes it).</summary>
public sealed record BecameFamous(Guid AccountId);
