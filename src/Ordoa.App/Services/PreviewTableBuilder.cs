using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;

using Ordoa.Core.Services;

namespace Ordoa.App.Services;

/// <summary>Builds lightweight table controls for Markdown and CSV previews.</summary>
public static class PreviewTableBuilder
{
    private const int MaxColumns = 64;
    private const int MaxRows = 200;

    public static Control Build(MarkdownTable table)
        => Build(table.Headers, table.Rows, headerRow: true);

    public static Control Build(CsvTable table)
        => Build(table.Headers, table.Rows, headerRow: true);

    private static Control Build(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows,
        bool headerRow)
    {
        var rowCount = Math.Min(rows.Count, MaxRows);
        var columns = Math.Min(MaxColumns,
            Math.Max(headers.Count, rowCount == 0 ? 0 : rows.Take(rowCount).Max(row => row.Count)));
        if (columns == 0)
            return new TextBlock { Text = "—" };
        return new PreviewTableView(headers, rows, rowCount, columns, headerRow);
    }
}

/// <summary>
/// Lightweight table view that draws only visible cells with cached text runs.
/// Building one control per cell made wide CSV/Markdown tables hold thousands
/// of controls and text layouts in memory.
/// </summary>
internal sealed class PreviewTableView : Control
{
    private const double RowHeight = 26;
    private const double CellPadding = 8;
    private const double MinColumnWidth = 76;
    private const double MaxColumnWidth = 280;
    private const double FontSize = 11.5;

    private readonly IReadOnlyList<string> _headers;
    private readonly IReadOnlyList<IReadOnlyList<string>> _rows;
    private readonly int _rowCount;
    private readonly int _columnCount;
    private readonly bool _headerRow;
    private readonly double[] _columnWidths;
    private readonly double[] _columnLefts;
    private readonly double _totalWidth;
    private readonly double _totalHeight;
    private readonly Typeface _bodyTypeface = new(FontFamily.Default);
    private readonly Typeface _headerTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private readonly Dictionary<(string Text, bool Header), FormattedText> _textCache = new();
    private IBrush? _cachedPrimaryBrush;
    private IBrush? _cachedSecondaryBrush;
    private ScrollViewer? _scrollViewer;

    public PreviewTableView(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows,
        int rowCount, int columnCount, bool headerRow)
    {
        _headers = headers;
        _rows = rows;
        _rowCount = rowCount;
        _columnCount = columnCount;
        _headerRow = headerRow;
        _columnWidths = new double[columnCount];
        _columnLefts = new double[columnCount + 1];

        for (var column = 0; column < columnCount; column++)
        {
            double maxUnits = 0;
            var header = column < headers.Count ? headers[column] : string.Empty;
            maxUnits = Math.Max(maxUnits, VisualUnits(header));
            for (var row = 0; row < rowCount; row++)
            {
                var values = rows[row];
                if (column < values.Count)
                    maxUnits = Math.Max(maxUnits, VisualUnits(values[column]));
            }
            var width = Math.Clamp(maxUnits * 7.2 + CellPadding * 2, MinColumnWidth, MaxColumnWidth);
            _columnWidths[column] = width;
            _columnLefts[column + 1] = _columnLefts[column] + width;
        }

        _totalWidth = _columnLefts[columnCount];
        _totalHeight = ((headerRow ? 1 : 0) + rowCount) * RowHeight;
        ClipToBounds = true;
    }

    private static double VisualUnits(string text)
    {
        double units = 0;
        foreach (var ch in text)
            units += ch >= 0x2E80 ? 1.7 : 1;
        return units;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scrollViewer = this.FindAncestorOfType<ScrollViewer>();
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged += OnScrollChanged;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged -= OnScrollChanged;
        _scrollViewer = null;
        _textCache.Clear();
       base.OnDetachedFromVisualTree(e);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
        => new(_totalWidth, _totalHeight);

    private string CellText(int rowIndex, int column)
    {
        if (_headerRow && rowIndex == 0)
            return column < _headers.Count ? _headers[column] : string.Empty;
        var row = _rows[rowIndex - (_headerRow ? 1 : 0)];
        return column < row.Count ? row[column] : string.Empty;
    }

    private FormattedText GetFormatted(string text, bool header, IBrush brush)
    {
        var key = (text, header);
        if (_textCache.TryGetValue(key, out var cached))
            return cached;
        if (_textCache.Count >= 512)
            _textCache.Clear();
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            header ? _headerTypeface : _bodyTypeface, FontSize, brush);
        _textCache[key] = formatted;
        return formatted;
    }

    public override void Render(DrawingContext context)
    {
        if (_rowCount <= 0 && !_headerRow)
            return;

        var borderBrush = ThemeService.Brush("BorderBrush", "#E3E7E4");
        var headerBackground = ThemeService.Brush("SurfaceAltBrush", "#F0F2F1");
        var primaryBrush = ThemeService.Brush("TextPrimaryBrush", "#1C2320");
        var secondaryBrush = ThemeService.Brush("TextSecondaryBrush", "#5E6A64");
        if (!ReferenceEquals(_cachedPrimaryBrush, primaryBrush) ||
            !ReferenceEquals(_cachedSecondaryBrush, secondaryBrush))
        {
            _textCache.Clear();
            _cachedPrimaryBrush = primaryBrush;
            _cachedSecondaryBrush = secondaryBrush;
        }

        var viewLeft = 0d;
        var viewTop = 0d;
        var viewWidth = Bounds.Width;
        var viewHeight = Bounds.Height;
        if (_scrollViewer is not null && _scrollViewer.Viewport.Width > 0 && _scrollViewer.Viewport.Height > 0)
        {
            viewLeft = _scrollViewer.Offset.X;
            viewTop = _scrollViewer.Offset.Y;
            viewWidth = _scrollViewer.Viewport.Width;
            viewHeight = _scrollViewer.Viewport.Height;
        }

        var headerCount = _headerRow ? 1 : 0;
        var totalRows = headerCount + _rowCount;
        var firstRow = Math.Max(0, (int)Math.Floor(viewTop / RowHeight) - 1);
        var lastRow = Math.Min(totalRows - 1, (int)Math.Ceiling((viewTop + viewHeight) / RowHeight) + 1);
        var firstColumn = 0;
        while (firstColumn < _columnCount - 1 && _columnLefts[firstColumn + 1] < viewLeft)
            firstColumn++;
        var lastColumn = firstColumn;
        while (lastColumn < _columnCount && _columnLefts[lastColumn] < viewLeft + viewWidth)
            lastColumn++;
        lastColumn = Math.Min(_columnCount - 1, lastColumn);

        var pen = new Pen(borderBrush, 1);
        if (viewTop <= 0.5)
            context.DrawLine(pen, new Point(0, 0), new Point(_totalWidth, 0));
        if (viewLeft <= 0.5)
            context.DrawLine(pen, new Point(0, 0), new Point(0, _totalHeight));

        for (var row = firstRow; row <= lastRow; row++)
        {
            var y = row * RowHeight;
            var isHeader = row == 0 && _headerRow;
            for (var column = firstColumn; column <= lastColumn; column++)
            {
                var x = _columnLefts[column];
                var width = _columnWidths[column];
                if (isHeader)
                    context.FillRectangle(headerBackground, new Rect(x, y, width, RowHeight));

                var text = CellText(row, column);
                if (text.Length > 0)
                {
                    if (text.IndexOfAny(['\r', '\n']) >= 0)
                        text = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
                    var formatted = GetFormatted(text, isHeader, isHeader ? primaryBrush : secondaryBrush);
                    using (context.PushClip(new Rect(x + 1, y, Math.Max(0, width - 1), RowHeight)))
                    {
                        context.DrawText(formatted,
                            new Point(x + CellPadding, y + (RowHeight - formatted.Height) / 2));
                    }
                }

                context.DrawLine(pen, new Point(x + width, y), new Point(x + width, y + RowHeight));
                context.DrawLine(pen, new Point(x, y + RowHeight), new Point(x + width, y + RowHeight));
            }
        }
    }
}

public static class CodeBlockBuilder
{
    public static Control Build(CodePreview code, bool lineNumbers)
    {
        var monoFont = Application.Current?.FindResource("MonoFontFamily") as FontFamily ??
                       new FontFamily("JetBrains Mono, Noto Sans Mono, monospace");
        const double codeFontSize = 11.5;
        const double codeLineHeight = 18;
        var text = new SelectableTextBlock
        {
            FontFamily = monoFont,
            FontSize = codeFontSize,
            LineHeight = codeLineHeight,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var inlines = new InlineCollection();
        for (var lineIndex = 0; lineIndex < code.Lines.Count; lineIndex++)
        {
            var line = code.Lines[lineIndex];
            foreach (var span in line.Spans)
            {
                var run = new Run(span.Text)
                {
                    Foreground = TokenBrush(span.Kind),
                    FontWeight = span.Kind == CodeTokenKind.Keyword ? FontWeight.SemiBold : FontWeight.Normal,
                };
                inlines.Add(run);
            }

            if (lineIndex < code.Lines.Count - 1)
                inlines.Add(new LineBreak());
        }
        text.Inlines = inlines;

        if (!lineNumbers)
            return text;

        var numbers = new SelectableTextBlock
        {
            Text = string.Join('\n', code.Lines.Select(line => line.Number)),
            FontFamily = monoFont,
            FontSize = codeFontSize,
            LineHeight = codeLineHeight,
            Foreground = ThemeService.Brush("TextTertiaryBrush", "#8B958F"),
            TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        grid.Children.Add(numbers);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        return new Border
        {
            Background = ThemeService.Brush("SurfaceAltBrush", "#F0F2F1"),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 8),
            Child = grid,
        };
    }

    internal static IBrush TokenBrush(CodeTokenKind kind) => kind switch
    {
        CodeTokenKind.Keyword => ThemeService.Brush("AccentBrush", "#17937F"),
        CodeTokenKind.String => ThemeService.Brush("SuccessBrush", "#2E8B61"),
        CodeTokenKind.Number => ThemeService.Brush("WarningBrush", "#A9741C"),
        CodeTokenKind.Comment => ThemeService.Brush("TextTertiaryBrush", "#8B958F"),
        CodeTokenKind.Type => ThemeService.Brush("DocumentIconBrush", "#4E84D8"),
        CodeTokenKind.Function => ThemeService.Brush("ImageIconBrush", "#2FAE9B"),
        CodeTokenKind.Operator => ThemeService.Brush("TextSecondaryBrush", "#5E6A64"),
        CodeTokenKind.Punctuation => ThemeService.Brush("TextSecondaryBrush", "#5E6A64"),
        CodeTokenKind.Preprocessor => ThemeService.Brush("ArchiveIconBrush", "#A17BE0"),
        _ => ThemeService.Brush("TextPrimaryBrush", "#1C2320"),
    };
}
