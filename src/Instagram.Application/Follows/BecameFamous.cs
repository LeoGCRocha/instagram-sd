namespace Instagram.Application.Follows;

/// <summary>
/// Outbox event recorded in the same statement that flips <c>users.is_famous</c> (the first page of the backfill,
/// docs/flows/04). The backfill chains itself: each page publishes the same event with <see cref="After"/> set to the
/// last follower it handled.
/// </summary>
/// <param name="AccountId">The account that became famous.</param>
/// <param name="After">Keyset cursor: followers strictly after this id. Null for the first page.</param>
public sealed record BecameFamous(Guid AccountId, Guid? After = null);
