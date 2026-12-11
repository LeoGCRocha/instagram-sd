using System.Buffers.Text;
using System.Globalization;

namespace Instagram.Domain;

/// <summary>
/// Position in a feed: the last entry the client saw. The next page holds entries strictly older than it, in the
/// order <c>(Score, PhotoId)</c> descending. It maps one to one onto the Postgres keyset <c>(created_at, id)</c>,
/// so the same cursor works on the Redis windows and on the database fallback.
/// The wire form is opaque to clients (base64url of <c>score:photoId</c>); never document its shape.
/// </summary>
public readonly record struct FeedCursor(long Score, Guid PhotoId)
{
    public static FeedCursor After(FeedEntry entry) => new(entry.Score, entry.PhotoId);

    /// <summary>True when <paramref name="entry"/> is strictly older than this cursor, i.e. belongs on a later page.</summary>
    public bool IsBefore(FeedEntry entry) =>
        entry.Score < Score || (entry.Score == Score && entry.PhotoId.CompareTo(PhotoId) < 0);

    public string Encode() =>
        Base64Url.EncodeToString(System.Text.Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{Score}:{PhotoId:N}")));

    public static bool TryParse(string? value, out FeedCursor cursor)
    {
        cursor = default;
        if (string.IsNullOrEmpty(value) || value.Length > 128 || !Base64Url.IsValid(value))
        {
            return false;
        }

        var parts = System.Text.Encoding.ASCII.GetString(Base64Url.DecodeFromChars(value)).Split(':');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var score)
            || !Guid.TryParseExact(parts[1], "N", out var photoId))
        {
            return false;
        }

        cursor = new FeedCursor(score, photoId);
        return true;
    }
}
