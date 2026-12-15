namespace Instagram.Application.Follows;

public interface IBackfillFamousFollowing
{
    Task<BackfillResult> ExecuteAsync(BecameFamous page, CancellationToken cancellationToken);
}

/// <param name="Followers">Followers on this page.</param>
/// <param name="SetsWritten">How many of them had a built set (the others rebuild on their next read).</param>
/// <param name="Next">The message to publish for the next page, or null when this was the last one.</param>
public readonly record struct BackfillResult(int Followers, int SetsWritten, BecameFamous? Next);
