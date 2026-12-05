namespace Instagram.Application.Feeds;

/// <param name="Followers">Followers visited.</param>
/// <param name="FeedsWritten">Feeds actually written; the rest belong to inactive users.</param>
public readonly record struct FanOutResult(int Followers, int FeedsWritten);
