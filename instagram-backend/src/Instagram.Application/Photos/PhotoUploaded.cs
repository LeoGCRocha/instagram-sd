namespace Instagram.Application.Photos;

/// <summary>
/// Event published once a photo's upload is confirmed. Delivery is at least once and may repeat,
/// so consumers must be idempotent. It carries what feed building needs and nothing else.
/// </summary>
public sealed record PhotoUploaded(Guid PhotoId, Guid OwnerId, DateTimeOffset CreatedAt);
