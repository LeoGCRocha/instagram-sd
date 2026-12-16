namespace Instagram.Application.Follows;

/// <summary>
/// Outbox event recorded in the same statement that flips <c>users.is_famous</c> back to false (docs/flows/05).
/// It carries no cursor: the flip only happens below <see cref="Instagram.Domain.FamousPolicy.ReturnToNormalThreshold"/>
/// followers, so one message walks every follower page.
/// </summary>
public sealed record BecameNormal(Guid AccountId);
