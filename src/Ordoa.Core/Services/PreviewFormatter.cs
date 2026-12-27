using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Ordoa.Core.Services;

/// <summary>
/// Read-only formatting helpers for previews. Formatters never touch the
/// source file; callers only show the returned text in the preview view.
/// </summary>
public static class PreviewFormatter
{
    /// <summary>Preview formatting is skipped for large inputs to avoid UI stalls.</summary>
    public const int MaxFormatCharacters = 64 * 1024;

    public static bool CanFormat(string? extension)
    {
        var ext = Normalize(extension);
        return ext is "json" or "jsonc" or "xml" or "xaml" or "axaml" or "svg";
    }

    public static bool TryFormat(string? text, string? extension, out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxFormatCharacters)
            return false;

        var ext = Normalize(extension);
        try
        {
            if (ext is "json" or "jsonc")
                return TryFormatJson(text, out formatted);
            if (ext is "xml" or "xaml" or "axaml" or "svg")
                return TryFormatXml(text, out formatted);
        }
        catch
        {
            // Invalid input keeps the original preview.
        }
        return false;
    }

    private static bool TryFormatJson(string text, out string formatted)
    {
        formatted = string.Empty;
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            document.RootElement.WriteTo(writer);
            writer.Flush();
        }

        var result = Encoding.UTF8.GetString(stream.ToArray());
        if (result.Length == 0 || result.Length > 4_000_000)
            return false;
        formatted = result + "\n";
        return true;
    }

    private static bool TryFormatXml(string text, out string formatted)
    {
        formatted = string.Empty;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            IgnoreComments = false,
            IgnoreWhitespace = true,
        };
        XDocument document;
        using (var reader = XmlReader.Create(new StringReader(text), settings))
            document = XDocument.Load(reader, LoadOptions.None);
        if (document.Root is null)
            return false;

        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        using (var xml = XmlWriter.Create(writer, new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = document.Declaration is null,
        }))
        {
            document.Save(xml);
            xml.Flush();
        }

        var result = writer.ToString().TrimEnd();
        if (result.Length == 0 || result.Length > 4_000_000)
            return false;
        formatted = result + "\n";
        return true;
    }

    private static string Normalize(string? extension)
        => (extension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
}
