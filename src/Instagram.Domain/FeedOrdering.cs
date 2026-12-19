namespace Instagram.Domain;

/// <summary>
/// The one rule that orders photos in every feed structure: the sort score is the creation time in microseconds
/// since the Unix epoch. Postgres stores microseconds and <see cref="Photo.CreatedAt"/> is already truncated to them,
/// so a score maps one-to-one onto the database keyset <c>(created_at, id)</c> used for deep pagination.
/// Redis keeps scores as doubles, which hold integers exactly up to 2^53 (microsecond timestamps stay below that
/// until about the year 2255).
/// </summary>
public static class FeedOrdering
{
    public static long ScoreOf(DateTimeOffset createdAt) =>
        (createdAt.UtcTicks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMicrosecond;

    public static DateTimeOffset CreatedAtOf(long score) =>
        new(DateTime.UnixEpoch.Ticks + (score * TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
}
