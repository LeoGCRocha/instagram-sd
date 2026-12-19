using System.Collections.Frozen;

namespace Instagram.Domain;

public static class PhotoLimits
{
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const long MaxSizeBytes = 10 * 1024 * 1024; // average is 2 MB; 10 MB is the hard cap

    public static readonly FrozenSet<string> AllowedContentTypes =
        new[] { "image/jpeg", "image/png", "image/webp" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
