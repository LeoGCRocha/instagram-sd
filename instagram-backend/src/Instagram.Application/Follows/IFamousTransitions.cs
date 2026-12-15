namespace Instagram.Application.Follows;

/// <summary>Postgres side of the famous flag (<c>users.is_famous</c> is the source of truth).</summary>
public interface IFamousTransitions
{
    /// <summary>
    /// Flips the account to famous when it qualifies and is not famous yet, and records the 'became-famous' outbox
    /// event, atomically. docs/flows/03 (box V) defines when it qualifies.
    /// </summary>
    /// <returns>True only for the single call that flipped it; false for everyone else (not enough followers, already famous, unknown account).</returns>
    Task<bool> TryMarkFamousAsync(Guid accountId, CancellationToken cancellationToken);
}
