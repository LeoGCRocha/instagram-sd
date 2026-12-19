namespace Instagram.Domain;

internal static class Clock
{
    /// <summary>UTC now truncated to microseconds, the precision Postgres stores, so cursors round-trip exactly.</summary>
    public static DateTimeOffset UtcNow(TimeProvider time)
    {
        var now = time.GetUtcNow();
        return new DateTimeOffset(now.Ticks - (now.Ticks % 10), TimeSpan.Zero);
    }
}
