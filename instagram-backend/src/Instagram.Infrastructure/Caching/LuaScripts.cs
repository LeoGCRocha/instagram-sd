using System.Reflection;

namespace Instagram.Infrastructure.Caching;

/// <summary>
/// The guarded Redis writes, kept as <c>Scripts/*.lua</c> files (embedded in the assembly) so they read as Lua, not as
/// string literals. Each one replies nil when it skips (the window or set does not exist): see ADR 0002.
/// </summary>
internal static class LuaScripts
{
    /// <summary>Adds one photo to one window and trims it to the newest N. KEYS[1] window; ARGV score, member, max length.</summary>
    public static readonly string AddIfWindowExists = Load(nameof(AddIfWindowExists));

    /// <summary>Merges many photos into one feed and trims it. KEYS[1] feed; ARGV max length, then (score, member) pairs.</summary>
    public static readonly string MergeIfWindowExists = Load(nameof(MergeIfWindowExists));

    /// <summary>Adds a famous account to a user's set, capped. KEYS[1] set; ARGV account, cap.</summary>
    public static readonly string AddIfSetExists = Load(nameof(AddIfSetExists));

    private static string Load(string name)
    {
        var resource = $"{typeof(LuaScripts).Namespace}.Scripts.{name}.lua";
        using var stream = typeof(LuaScripts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded script '{resource}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
