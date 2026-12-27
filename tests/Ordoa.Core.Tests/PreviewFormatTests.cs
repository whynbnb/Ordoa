using System.Text;
using Ordoa.Core.Services;

namespace Ordoa.Core.Tests;

public sealed class PreviewFormatTests
{
    [Fact]
    public void MarkdownParser_ProducesHeadingsListsCodeAndTables()
    {
        const string markdown = """
            # Title

            Paragraph with **bold** and `code`.

            - one
            - two

            ```cs
            var value = 42;
            ```

            | Name | Size |
            | --- | ---: |
            | a.txt | 12 |
            """;

        var blocks = MarkdownPreviewParser.Parse(markdown);

        Assert.Contains(blocks, block => block.Kind == MarkdownBlockKind.Heading && block.Level == 1);
        Assert.Contains(blocks, block => block.Kind == MarkdownBlockKind.List &&
                                         block.Children is { Count: 2 });
        Assert.Contains(blocks, block => block.Kind == MarkdownBlockKind.Code &&
                                         block.Language == "cs" &&
                                         block.Text!.Contains("var value"));
        var table = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Table).Table;
        Assert.NotNull(table);
        Assert.Equal(["Name", "Size"], table!.Headers);
        Assert.Single(table.Rows);
        Assert.Equal(["a.txt", "12"], table.Rows[0]);
    }

    [Fact]
    public void MarkdownParser_KeepsInlineFormatting()
    {
        var blocks = MarkdownPreviewParser.Parse("**bold** and *italic* and [link](https://example.com)");
        var paragraph = Assert.Single(blocks);
        Assert.Contains(paragraph.Inlines!, inline => inline.Bold && inline.Text == "bold");
        Assert.Contains(paragraph.Inlines!, inline => inline.Italic && inline.Text == "italic");
        Assert.Contains(paragraph.Inlines!, inline => inline.Link == "https://example.com");
    }

    [Fact]
    public void CsvParser_HandlesQuotesAndDetectsHeader()
    {
        const string csv = """
            name,note,size
            "a, b",hello,10
            c,"line 1
            line 2",20
            """;

        var table = CsvPreviewParser.Parse(csv, "csv");

        Assert.True(table.HasHeader);
        Assert.Equal(["name", "note", "size"], table.Headers);
        Assert.Equal("a, b", table.Rows[0][0]);
        Assert.Equal("line 1 line 2", table.Rows[1][1]);
        Assert.Equal(3, table.TotalColumns);
    }

    [Fact]
    public void CsvParser_UsesTabsForTsv()
    {
        var table = CsvPreviewParser.Parse("a\tb\n1\t2", "tsv");
        Assert.Equal("TAB", table.DelimiterName);
        Assert.Equal(["a", "b"], table.Headers);
        Assert.Equal("2", table.Rows[0][1]);
    }

    [Fact]
    public void CsvParser_BoundsWideRowsButReportsAllColumns()
    {
        var header = string.Join(',', Enumerable.Range(1, 100).Select(index => $"c{index}"));
        var row = string.Join(',', Enumerable.Range(1, 100).Select(index => $"v{index}"));
        var table = CsvPreviewParser.Parse(header + "\n" + row + "\n", "csv");

        Assert.Equal(100, table.TotalColumns);
        Assert.Equal(64, table.Headers.Count);
        Assert.Equal(64, table.Rows[0].Count);
    }

    [Fact]
    public void CsvParser_ReportsTotalRowsBeyondPreviewLimit()
    {
        var lines = Enumerable.Range(0, 300).Select(index => $"row-{index},value-{index}");
        var table = CsvPreviewParser.Parse(string.Join('\n', lines), "csv");

        Assert.Equal(300, table.TotalRows);
        Assert.Equal(200, table.Rows.Count);
    }

    [Fact]
    public void SyntaxHighlighter_PreservesTextAndFindsTokens()
    {
        var code = SyntaxHighlighter.Highlight("public int Value = 42; // note", "cs");
        var line = Assert.Single(code.Lines);
        Assert.Equal("public int Value = 42; // note", line.Raw);
        Assert.Contains(line.Spans, span => span.Kind == CodeTokenKind.Keyword && span.Text == "public");
        Assert.Contains(line.Spans, span => span.Kind == CodeTokenKind.Number && span.Text == "42");
        Assert.Contains(line.Spans, span => span.Kind == CodeTokenKind.Comment);
        Assert.Equal("C#", code.Language);
    }

    [Fact]
    public void SyntaxHighlighter_HandlesBlockCommentsAcrossLines()
    {
        var code = SyntaxHighlighter.Highlight("/* first\nsecond */ int x;", "js");
        Assert.Equal(CodeTokenKind.Comment, code.Lines[0].Spans.Last().Kind);
        Assert.Contains(code.Lines[1].Spans, span => span.Kind == CodeTokenKind.Comment);
        Assert.Contains(code.Lines[1].Spans, span => span.Kind == CodeTokenKind.Type);
    }
    [Fact]
    public void MarkdownParser_BoundsBlocksAndHugeInput()
    {
        var paragraphs = Enumerable.Range(0, 2000)
            .Select(index => new string('a', 80) + index)
            .ToArray();
        var markdown = string.Join("\n\n", paragraphs);
        Assert.True(markdown.Length > MarkdownPreviewParser.MaxPreviewCharacters);

        var blocks = MarkdownPreviewParser.Parse(markdown);
        Assert.InRange(blocks.Count, 1, 500);
    }

    [Fact]
    public void MarkdownParser_BoundsTableDimensions()
    {
        var headers = string.Join(" | ", Enumerable.Range(1, 100).Select(index => $"c{index}"));
        var divider = string.Join(" | ", Enumerable.Range(1, 100).Select(_ => "---"));
        var row = string.Join(" | ", Enumerable.Range(1, 100).Select(index => $"v{index}"));
        var markdown = new StringBuilder()
            .Append(headers).Append('\n')
            .Append(divider).Append('\n')
            .Append(string.Join('\n', Enumerable.Repeat(row, 300)))
            .ToString();

        var blocks = MarkdownPreviewParser.Parse(markdown);
        var table = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Table).Table;
        Assert.NotNull(table);
        Assert.True(table!.Headers.Count <= 64);
        Assert.True(table.Rows.Count <= 200);
    }

    [Fact]
    public void SyntaxHighlighter_LargePlainPreviewReusesSourceText()
    {
        var input = new string('x', 70 * 1024);
        var preview = SyntaxHighlighter.Highlight(input, "json");
        Assert.Same(input, preview.PlainText);
    }

}
