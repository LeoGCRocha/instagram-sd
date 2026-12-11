namespace Instagram.Application.Feeds;

/// <summary>
/// Creates a user's feed window from Postgres (the only way a window comes to exist). Protocol, order matters:
/// short single-flight lock (SET NX PX) -> create the key with a sentinel member FIRST -> read the newest 50 from the
/// PRIMARY -> ZADD them (idempotent) -> drop the sentinel. See TODO.md "Rebuild protocol".
/// </summary>
public interface IFeedRebuilder
{
    /// <returns>True when this call rebuilt the window; false when another caller holds the lock (read Postgres instead).</returns>
    Task<bool> RebuildAsync(Guid userId, CancellationToken cancellationToken);
}
