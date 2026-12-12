using System.Text.Json.Serialization;

namespace Instagram.Application.Follows;

[JsonConverter(typeof(JsonStringEnumConverter<FollowChangeKind>))]
public enum FollowChangeKind
{
    Follow,
    Unfollow,
}

/// <summary>
/// Trigger event recorded (outbox) when the follow graph really changed. It says WHO changed, never a count:
/// delivery is at least once and unordered, so consumers recompute from Postgres (see docs/flows/03).
/// </summary>
public sealed record FollowChanged(Guid FollowerId, Guid FollowingId, FollowChangeKind Kind, DateTimeOffset OccurredAt);
