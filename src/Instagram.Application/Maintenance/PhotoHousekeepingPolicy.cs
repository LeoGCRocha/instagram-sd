namespace Instagram.Application.Maintenance;

public sealed record PhotoHousekeepingPolicy
{
    /// <summary>
    /// How long a photo may stay Pending before the client is assumed to have abandoned the upload. Well above the
    /// pre-signed PUT lifetime (10 minutes), so a slow but valid upload is never closed under the client.
    /// </summary>
    public TimeSpan PendingExpiry { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long an idempotency key is remembered. A retry with the same key after this long is treated as a new request.
    /// </summary>
    public TimeSpan RequestRetention { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Rows per statement: keeps each transaction short and lock time small.</summary>
    public int BatchSize { get; init; } = 500;
}
