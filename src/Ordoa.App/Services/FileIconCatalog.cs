using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ordoa.Core.Models;

namespace Ordoa.App.Services;

public enum FileVisualKind
{
    Folder,
    Application,
    File,
    Image,
    Audio,
    Video,
    Archive,
    Code,
    Text,
    Pdf,
    Document,
    Sheet,
    Slide,
}

public readonly record struct FileVisual(Geometry Geometry, IBrush Brush);

public static class FileIconCatalog
{
    private static readonly Dictionary<FileVisualKind, FileVisual> Cache = new();

    private static readonly Dictionary<FileVisualKind, (string IconKey, string Color)> Definitions = new()
    {
        [FileVisualKind.Folder] = ("IconFolder", "#E0A63C"),
        [FileVisualKind.Application] = ("IconApps", "#4D8FD6"),
        [FileVisualKind.File] = ("IconFile", "#87918B"),
        [FileVisualKind.Image] = ("IconImage", "#2FAE9B"),
        [FileVisualKind.Audio] = ("IconAudio", "#D969A7"),
        [FileVisualKind.Video] = ("IconVideo", "#5E8BDE"),
        [FileVisualKind.Archive] = ("IconArchive", "#A17BE0"),
        [FileVisualKind.Code] = ("IconFileCode", "#4FAF6E"),
        [FileVisualKind.Text] = ("IconText", "#7D8794"),
        [FileVisualKind.Pdf] = ("IconPdf", "#E05D5D"),
        [FileVisualKind.Document] = ("IconDocument", "#4E84D8"),
        [FileVisualKind.Sheet] = ("IconSheet", "#4B9C6B"),
        [FileVisualKind.Slide] = ("IconSlide", "#DD7A45"),
    };

    private static FileVisual Create(FileVisualKind kind)
    {
        var (iconKey, color) = Definitions[kind];
        var geometry = Resource(iconKey)
            ?? throw new InvalidOperationException($"Missing icon resource: {iconKey}");
        return new FileVisual(geometry, new SolidColorBrush(Color.Parse(color)));
    }

    public static FileVisual For(FileEntry entry, bool isApplication = false)
    {
        var kind = isApplication ? FileVisualKind.Application : Classify(entry);
        if (Cache.TryGetValue(kind, out var visual))
            return visual;

        visual = Create(kind);
        Cache[kind] = visual;
        return visual;
    }

    public static FileVisual ForKind(FileVisualKind kind)
    {
        if (Cache.TryGetValue(kind, out var visual))
            return visual;
        visual = Create(kind);
        Cache[kind] = visual;
        return visual;
    }

    public static FileVisualKind Classify(FileEntry entry)
    {
        if (entry.IsDirectory)
            return FileVisualKind.Folder;

        var extension = entry.Extension;
        if (MimeTypes.IsImage(extension))
            return FileVisualKind.Image;
        if (MimeTypes.IsArchive(extension))
            return FileVisualKind.Archive;

        return extension switch
        {
            "mp3" or "flac" or "ogg" or "oga" or "opus" or "wav" or "m4a" or "aac" or "wma" or "mid" or "midi" => FileVisualKind.Audio,
            "mp4" or "mkv" or "webm" or "avi" or "mov" or "wmv" or "flv" or "m4v" or "mpg" or "mpeg" => FileVisualKind.Video,
            "pdf" => FileVisualKind.Pdf,
            "doc" or "docx" or "odt" or "rtf" or "epub" => FileVisualKind.Document,
            "xls" or "xlsx" or "ods" or "csv" or "tsv" => FileVisualKind.Sheet,
            "ppt" or "pptx" or "odp" => FileVisualKind.Slide,
            "txt" or "md" or "log" or "ini" or "conf" or "cfg" or "json" or "yaml" or "yml" or "toml" or "xml" => FileVisualKind.Text,
            "js" or "mjs" or "ts" or "tsx" or "jsx" or "py" or "rb" or "go" or "rs" or "java" or "kt" or "c" or "h" or "cc" or "cpp" or "hpp" or "cs" or "fs" or "vb" or "php" or "sh" or "bash" or "zsh" or "fish" or "lua" or "swift" or "sql" or "html" or "htm" or "css" or "scss" => FileVisualKind.Code,
            _ => FileVisualKind.File,
        };
    }

    public static Geometry? Resource(string key)
    {
        if (Application.Current?.TryFindResource(key, out var value) == true && value is Geometry geometry)
            return geometry;
        return null;
    }
}
