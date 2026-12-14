using Ordoa.Core.Localization;

namespace Ordoa.Core.Services;

/// <summary>
/// Stable ids for context-menu entries that live in the Advanced submenu by
/// default and can be promoted to the top level by the user.
/// </summary>
public static class ContextMenuAdvancedCatalog
{
    public const string PasteLink = "pasteLink";
    public const string BatchRename = "batchRename";
    public const string Tags = "tags";
    public const string Links = "links";
    public const string Tools = "tools";
    public const string Compare = "compare";
    public const string ImageConvert = "imageConvert";
    public const string Admin = "admin";
    public const string Properties = "properties";

    public static IReadOnlyList<string> Keys { get; } =
    [
        PasteLink,
        BatchRename,
        Tags,
        Links,
        Tools,
        Compare,
        ImageConvert,
        Admin,
        Properties,
    ];

    public static string Label(string key) => key switch
    {
        PasteLink => L10n.T("粘贴为符号链接"),
        BatchRename => L10n.T("批量重命名"),
        Tags => L10n.T("标签与颜色"),
        Links => L10n.T("创建链接"),
        Tools => L10n.T("工具（校验和、文件夹大小、分析、Git 状态）"),
        Compare => L10n.T("比较"),
        ImageConvert => L10n.T("批量转换图片"),
        Admin => L10n.T("管理员操作"),
        Properties => L10n.T("批量权限与属性"),
        _ => key,
    };

    public static List<string> Normalize(IEnumerable<string>? keys)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys ?? [])
        {
            if (!string.IsNullOrWhiteSpace(key) &&
                Keys.Contains(key, StringComparer.Ordinal) &&
                seen.Add(key))
            {
                result.Add(key);
            }
        }
        return result;
    }
}
