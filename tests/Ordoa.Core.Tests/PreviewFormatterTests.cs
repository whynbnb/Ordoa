using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class PreviewFormatterTests
{
    [Fact]
    public void Json_IsFormattedWithoutChangingUnicode()
    {
        var input = "{\"name\":\"翻译\",\"items\":[1,2]}";

        Assert.True(PreviewFormatter.TryFormat(input, "json", out var formatted));

        Assert.Contains("\n", formatted);
        Assert.Contains("  \"name\": \"翻译\"", formatted);
        Assert.Contains("\"items\": [", formatted);
        Assert.Contains("    1,", formatted);
    }

    [Fact]
    public void InvalidJson_ReturnsFalseAndLeavesPreviewUnchanged()
    {
        Assert.False(PreviewFormatter.TryFormat("{broken", "json", out var formatted));
        Assert.Equal(string.Empty, formatted);
    }

    [Fact]
    public void Xml_IsFormattedWhenExtensionIsSupported()
    {
        Assert.True(PreviewFormatter.TryFormat("<root><item>1</item></root>", "xml", out var formatted));
        Assert.Contains("\n  <item>1</item>", formatted);
    }

    [Fact]
    public void UnsupportedExtension_ReturnsFalse()
    {
        Assert.False(PreviewFormatter.CanFormat("txt"));
        Assert.False(PreviewFormatter.TryFormat("hello", "txt", out _));
    }

    [Fact]
    public void LargeJson_IsNeverFormatted()
    {
        var input = "{\"items\":[" + string.Join(",", Enumerable.Range(0, 30000).Select(i => i)) + "]}";
        Assert.True(input.Length > PreviewFormatter.MaxFormatCharacters);

        Assert.False(PreviewFormatter.TryFormat(input, "json", out var formatted));
        Assert.Equal(string.Empty, formatted);
    }

    [Fact]
    public void LargeCode_SkipsSyntaxTokenization()
    {
        var input = "{\"items\":[" + string.Join(",", Enumerable.Range(0, 30000).Select(i => i)) + "]}";
        var preview = SyntaxHighlighter.Highlight(input, "json");
        Assert.Single(preview.Lines);
        Assert.Single(preview.Lines[0].Spans);
        Assert.Equal(CodeTokenKind.Text, preview.Lines[0].Spans[0].Kind);
    }
}
