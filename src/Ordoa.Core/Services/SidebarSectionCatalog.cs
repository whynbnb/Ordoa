using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

/// <summary>
/// Stable identifiers for the sidebar's section groups. The order and
/// visibility are user settings, so ids must not depend on localized titles.
/// </summary>
public static class SidebarSectionCatalog
{
    public const string Places = "places";
    public const string Bookmarks = "bookmarks";
    public const string Volumes = "volumes";
    public const string Network = "network";
    public const string Recent = "recent";
    public const string System = "system";

    public static IReadOnlyList<string> Keys { get; } =
        [Places, Bookmarks, Volumes, Network, Recent, System];

    public static IReadOnlyList<string> DefaultOrder { get; } = Keys;

    public static IReadOnlySet<string> BottomPinnedByDefault { get; } =
        new HashSet<string>(StringComparer.Ordinal) { System };

    public static string Label(string key) => key switch
    {
        Places => L10n.T("位置"),
        Bookmarks => L10n.T("书签"),
        Volumes => L10n.T("磁盘"),
        Network => L10n.T("网络"),
        Recent => L10n.T("最近"),
        System => L10n.T("系统"),
        _ => key,
    };

    /// <summary>Known ids first, in the requested order; missing ids appended.</summary>
    public static List<string> NormalizeOrder(IEnumerable<string>? order)
    {
        var result = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in order ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || !known.Add(key))
                continue;
            if (Keys.Contains(key, StringComparer.Ordinal))
                result.Add(key);
        }

        foreach (var key in Keys)
        {
            if (known.Add(key))
                result.Add(key);
        }

        return result;
    }
}
