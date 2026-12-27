using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ordoa.Core.Services;

namespace Ordoa.App.Services;

/// <summary>Fast scrollable syntax-highlighted code preview with aligned line numbers and selection.</summary>
public sealed class CodeView : UserControl
{
    public static readonly StyledProperty<CodePreview?> CodeProperty =
        AvaloniaProperty.Register<CodeView, CodePreview?>(nameof(Code));

    public static readonly StyledProperty<bool> WordWrapProperty =
        AvaloniaProperty.Register<CodeView, bool>(nameof(WordWrap));

    public static readonly StyledProperty<bool> ShowLineNumbersProperty =
        AvaloniaProperty.Register<CodeView, bool>(nameof(ShowLineNumbers), defaultValue: true);

    private readonly CodeTextView _text = new();
    private readonly ScrollViewer _scrollViewer;

    public CodeView()
    {
        _text.WordWrap = WordWrap;
        _text.ShowLineNumbers = ShowLineNumbers;
        _scrollViewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Brushes.Transparent,
            Content = _text,
        };
        _scrollViewer.ScrollChanged += (_, _) => _text.InvalidateVisual();
        _scrollViewer.PointerPressed += (_, e) =>
        {
            if (!e.Handled)
                _text.ClearSelection();
        };
        Content = _scrollViewer;
    }

    public CodePreview? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public bool WordWrap
    {
        get => GetValue(WordWrapProperty);
        set => SetValue(WordWrapProperty, value);
    }

    public bool ShowLineNumbers
    {
        get => GetValue(ShowLineNumbersProperty);
        set => SetValue(ShowLineNumbersProperty, value);
    }

    static CodeView()
    {
        CodeProperty.Changed.AddClassHandler<CodeView>((view, _) => view.Render());
        WordWrapProperty.Changed.AddClassHandler<CodeView>((view, _) => view.ApplyWordWrap());
        ShowLineNumbersProperty.Changed.AddClassHandler<CodeView>((view, _) => view.ApplyLineNumbers());
    }

    public void ClearSelection() => _text.ClearSelection();

    private void Render()
    {
        if (Code is not { Lines.Count: > 0 } code)
        {
            _text.SetCode(null);
            _text.IsVisible = false;
            return;
        }

        _text.IsVisible = true;
        _text.SetCode(code);
        _scrollViewer.Offset = default;
    }

    private void ApplyWordWrap()
    {
        _text.WordWrap = WordWrap;
        _scrollViewer.HorizontalScrollBarVisibility = WordWrap
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        if (WordWrap)
            _scrollViewer.Offset = new Vector(0, _scrollViewer.Offset.Y);
    }

    private void ApplyLineNumbers() => _text.ShowLineNumbers = ShowLineNumbers;
}

/// <summary>Scrollable CSV preview table with a sticky-looking header row.</summary>
public sealed class CsvView : UserControl
{
    public static readonly StyledProperty<CsvTable?> TableProperty =
        AvaloniaProperty.Register<CsvView, CsvTable?>(nameof(Table));

    public CsvView()
    {
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10),
        };
    }

    public CsvTable? Table
    {
        get => GetValue(TableProperty);
        set => SetValue(TableProperty, value);
    }

    static CsvView()
    {
        TableProperty.Changed.AddClassHandler<CsvView>((view, _) => view.Render());
    }

    private void Render()
    {
        if (Table is not { Headers.Count: > 0 } table)
        {
            Content = null;
            return;
        }

        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock
        {
            Text = $"{table.TotalRows} × {table.TotalColumns} · {table.DelimiterName}",
            FontSize = 10,
            Foreground = ThemeService.Brush("TextTertiaryBrush", "#8B958F"),
            Margin = new Thickness(1, 0, 0, 2),
        });
        stack.Children.Add(PreviewTableBuilder.Build(table));

        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10),
            Content = stack,
        };
    }
}

/// <summary>
/// Custom-drawn code text control. It lays out monospace text once, caches
/// FormattedText runs, culls off-screen lines while drawing, and keeps
/// selection updates independent of layout so dragging stays responsive.
/// </summary>
internal sealed class CodeTextView : Control
{
    private const double CodeFontSize = 12;
    private const double LineHeight = 20;
    private const double PaddingLeft = 14;
    private const double PaddingTop = 13;
    private const double PaddingRight = 16;
    private const double PaddingBottom = 13;
    private const double NumberGap = 14;
    private const int MaxPieceCharacters = 2048;

    private readonly Typeface _typeface;
    private readonly double _referenceHeight;
    private readonly double _referenceBaseline;
    private readonly List<VisualLine> _visualLines = [];
    private readonly Dictionary<(string Text, IBrush Brush), FormattedText> _renderCache = new();
    private CodePreview? _code;
    private CodePreview? _layoutCode;
    private bool _layoutWrap;
    private bool _wordWrap;
    private ScrollViewer? _scrollViewer;
    private double _gutterWidth = 30;
    private double _contentWidth;
    private double _contentHeight;
    private double _layoutWidth;
    private bool _showLineNumbers = true;
    private TextPosition? _selectionAnchor;
    private TextPosition? _selectionFocus;
    private bool _selecting;

    public CodeTextView()
    {
        Focusable = true;
        ClipToBounds = true;
        var font = Application.Current?.FindResource("MonoFontFamily") as FontFamily ??
                   new FontFamily("JetBrains Mono, Noto Sans Mono, monospace");
        _typeface = new Typeface(font);
        var metrics = CreateFormatted("Ag", Brushes.Black);
        _referenceHeight = metrics.Height;
        _referenceBaseline = metrics.Baseline;
    }

    public bool WordWrap
    {
        get => _wordWrap;
        set
        {
            if (_wordWrap == value)
                return;
            _wordWrap = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set
        {
            if (_showLineNumbers == value)
                return;
            _showLineNumbers = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public void SetCode(CodePreview? code)
    {
        _code = code;
        _layoutCode = null;
        _selectionAnchor = null;
        _selectionFocus = null;
        _selecting = false;
        _visualLines.Clear();
        _renderCache.Clear();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        if (_selectionAnchor is null && _selectionFocus is null)
            return;
        _selectionAnchor = null;
        _selectionFocus = null;
        _selecting = false;
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scrollViewer = this.FindAncestorOfType<ScrollViewer>();
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged += OnScrollChanged;
        if (_code is not null)
            InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged -= OnScrollChanged;
        _scrollViewer = null;
        _visualLines.Clear();
        _renderCache.Clear();
        _layoutCode = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_code is not { Lines.Count: > 0 } code)
            return default;

        if (_wordWrap && !double.IsInfinity(availableSize.Width) && availableSize.Width > 0)
        {
            if (!ReferenceEquals(_layoutCode, code) || !_layoutWrap ||
                Math.Abs(_layoutWidth - availableSize.Width) > 0.5)
                BuildLayout(code, availableSize.Width, wrap: true);
            return new Size(availableSize.Width, _contentHeight);
        }

        if (!ReferenceEquals(_layoutCode, code) || _layoutWrap || _layoutWidth != 0)
            BuildLayout(code, 0, wrap: false);
        return new Size(_contentWidth, _contentHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_wordWrap && _code is { Lines.Count: > 0 } code &&
            Math.Abs(finalSize.Width - _layoutWidth) > 0.5)
            BuildLayout(code, finalSize.Width, wrap: true);
        return finalSize;
    }

    private void BuildLayout(CodePreview code, double availableWidth, bool wrap)
    {
        _visualLines.Clear();
        var standardBrush = ThemeService.Brush("TextPrimaryBrush", "#1C2320");
        var numberBrush = ThemeService.Brush("TextTertiaryBrush", "#8B958F");
        var measureCache = new Dictionary<string, double>(StringComparer.Ordinal);
        var charWidths = new Dictionary<char, double>();

        double MeasureWidth(string text)
        {
            if (text.Length == 0)
                return 0;
            if (measureCache.TryGetValue(text, out var cached))
                return cached;
            var width = CreateFormatted(text, standardBrush).WidthIncludingTrailingWhitespace;
            measureCache[text] = width;
            return width;
        }

        double CharacterWidth(char ch)
        {
            if (charWidths.TryGetValue(ch, out var width))
                return width;
            width = CreateFormatted(ch.ToString(), standardBrush).WidthIncludingTrailingWhitespace;
            charWidths[ch] = width;
            return width;
        }

        double EstimateWidth(string text)
        {
            double width = 0;
            foreach (var ch in text)
                width += CharacterWidth(ch);
            return width;
        }

        int FitCharactersByEstimate(string text, double maxWidth)
        {
            double width = 0;
            var count = 0;
            foreach (var ch in text)
            {
                var next = width + CharacterWidth(ch);
                if (count > 0 && next > maxWidth)
                    break;
                width = next;
                count++;
                if (width > maxWidth && count > 1)
                    break;
            }
            return count;
        }

        if (_showLineNumbers)
        {
            var maxNumber = code.Lines[^1].Number.ToString(CultureInfo.InvariantCulture);
            _gutterWidth = Math.Max(30, MeasureWidth(maxNumber) + NumberGap);
        }
        else
        {
            _gutterWidth = 0;
        }
        var codeLimit = wrap ? Math.Max(48, availableWidth - PaddingLeft - _gutterWidth - PaddingRight) : 0;
        var layoutWidth = wrap ? availableWidth : 0;
        double maxLineWidth = 0;

        for (var lineIndex = 0; lineIndex < code.Lines.Count; lineIndex++)
        {
            var line = code.Lines[lineIndex];
            var tokens = BuildTokens(line, standardBrush);
            var isFirstVisual = true;
            var current = NewVisualLine(lineIndex, isFirstVisual);
            double x = 0;
            var hasContent = false;

            void Flush(bool force = false)
            {
                if (!force && !hasContent)
                    return;
                current.Width = x;
                maxLineWidth = Math.Max(maxLineWidth, x);
                _visualLines.Add(current);
                isFirstVisual = false;
                x = 0;
                hasContent = false;
            }

            if (!wrap)
            {
                foreach (var token in tokens)
                {
                    if (token.Text.Length == 0)
                        continue;
                    var width = MeasureWidth(token.Text);
                    current.Pieces.Add(new VisualPiece(token.Text, token.Offset, x, width, token.Brush));
                    x += width;
                    hasContent = true;
                }
                Flush(force: tokens.Count == 0 || line.Raw.Length == 0);
                if (current.Pieces.Count == 0 && _visualLines.Count > 0 &&
                    _visualLines[^1].LogicalLine != lineIndex)
                    _visualLines.Add(current);
                continue;
            }

            foreach (var token in tokens)
            {
                var text = token.Text;
                var offset = token.Offset;
                while (text.Length > 0)
                {
                    var remaining = codeLimit - x;
                    if (remaining <= 0.5 && hasContent)
                    {
                        Flush();
                        current = NewVisualLine(lineIndex, isFirstVisual: false);
                        remaining = codeLimit;
                    }

                    var useEstimate = text.Length > 256;
                    var width = useEstimate ? EstimateWidth(text) : MeasureWidth(text);
                    if (width <= remaining || (!hasContent && remaining > 0.5 && text.Length == 1))
                    {
                        current.Pieces.Add(new VisualPiece(text, offset, x, width, token.Brush));
                        x += width;
                        hasContent = true;
                        break;
                    }

                    var fit = useEstimate
                        ? FitCharactersByEstimate(text, Math.Max(1, remaining))
                        : FitCharacters(text, Math.Max(1, remaining), MeasureWidth);
                    if (fit <= 0)
                    {
                        if (hasContent)
                        {
                            Flush();
                            current = NewVisualLine(lineIndex, isFirstVisual: false);
                            continue;
                        }
                        fit = 1;
                    }

                    var part = text[..fit];
                    var partWidth = MeasureWidth(part);
                    current.Pieces.Add(new VisualPiece(part, offset, x, partWidth, token.Brush));
                    x += partWidth;
                    hasContent = true;
                    offset += fit;
                    text = text[fit..];
                    if (text.Length > 0)
                    {
                        Flush();
                        current = NewVisualLine(lineIndex, isFirstVisual: false);
                    }
                }
            }

            if (hasContent)
                Flush();
            else if (isFirstVisual)
                Flush(force: true);
        }

        if (_showLineNumbers)
        {
            var digitWidth = CharacterWidth('0');
            for (var i = 0; i < _visualLines.Count; i++)
            {
                var visual = _visualLines[i];
                if (i > 0 && _visualLines[i - 1].LogicalLine == visual.LogicalLine)
                    continue;
                visual.NumberWidth = DigitCount(code.Lines[visual.LogicalLine].Number) * digitWidth;
            }
        }

        _layoutCode = code;
        _layoutWrap = wrap;
        _layoutWidth = layoutWidth;
        _contentWidth = wrap
            ? layoutWidth
            : PaddingLeft + _gutterWidth + maxLineWidth + PaddingRight;
        _contentHeight = PaddingTop + _visualLines.Count * LineHeight + PaddingBottom;
    }

    private static VisualLine NewVisualLine(int logicalLine, bool isFirstVisual) => new(logicalLine) { IsFirst = isFirstVisual };

    private List<TokenPiece> BuildTokens(CodeLine line, IBrush standardBrush)
    {
        var tokens = new List<TokenPiece>();
        var offset = 0;

        void AddChunks(int startOffset, string text, IBrush brush)
        {
            for (var start = 0; start < text.Length; start += MaxPieceCharacters)
            {
                var length = Math.Min(MaxPieceCharacters, text.Length - start);
                tokens.Add(new TokenPiece(startOffset + start, text.Substring(start, length), brush));
            }
        }

        foreach (var span in line.Spans)
        {
            if (span.Text.Length == 0)
                continue;
            AddChunks(offset, span.Text, CodeBlockBuilder.TokenBrush(span.Kind));
            offset += span.Text.Length;
        }
        if (offset < line.Raw.Length)
            AddChunks(offset, line.Raw[offset..], standardBrush);
        if (tokens.Count == 0 && line.Raw.Length > 0)
            AddChunks(0, line.Raw, standardBrush);
        return tokens;
    }

    private static int FitCharacters(string text, double maxWidth, Func<string, double> measure)
    {
        if (maxWidth <= 0)
            return 0;
        if (measure(text) <= maxWidth)
            return text.Length;
        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (measure(text[..mid]) <= maxWidth)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    private static int DigitCount(int value)
    {
        var digits = 1;
        while (value >= 10)
        {
            value /= 10;
            digits++;
        }
        return digits;
    }

    private FormattedText CreateFormatted(string text, IBrush brush)
        => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            _typeface, CodeFontSize, brush);

    private FormattedText GetFormatted(string text, IBrush brush)
    {
        var key = (text, brush);
        if (_renderCache.TryGetValue(key, out var formatted))
            return formatted;
        if (_renderCache.Count >= 512)
            _renderCache.Clear();
        formatted = CreateFormatted(text, brush);
        _renderCache[key] = formatted;
        return formatted;
    }

    public override void Render(DrawingContext context)
    {
        if (_code is not { } code || _visualLines.Count == 0)
            return;

        var selectionBrush = ThemeService.Brush("SelectionBrush", "#DCEEE9");
        var numberBrush = ThemeService.Brush("TextTertiaryBrush", "#8B958F");
        var selection = NormalizedSelection();
        var contentStart = PaddingLeft + _gutterWidth;
        var viewTop = -PaddingTop;
        var viewBottom = Bounds.Height + PaddingTop;
        if (_scrollViewer is not null && _scrollViewer.Viewport.Height > 0)
        {
            viewTop = _scrollViewer.Offset.Y;
            viewBottom = viewTop + _scrollViewer.Viewport.Height;
        }

        var first = Math.Max(0, (int)Math.Floor((viewTop - PaddingTop) / LineHeight) - 1);
        var last = Math.Min(_visualLines.Count - 1,
            (int)Math.Ceiling((viewBottom - PaddingTop) / LineHeight) + 1);

        for (var i = first; i <= last; i++)
        {
            var line = _visualLines[i];
            var y = PaddingTop + i * LineHeight;
            if (selection is { } range)
                DrawSelection(context, line, y, contentStart, selectionBrush, range);

            var baselineY = y + (LineHeight - _referenceHeight) / 2 + _referenceBaseline;
            if (_showLineNumbers)
            {
                var numberText = code.Lines[line.LogicalLine].Number
                    .ToString(CultureInfo.InvariantCulture);
                var number = GetFormatted(numberText, numberBrush);
                var numberX = PaddingLeft + _gutterWidth - NumberGap - line.NumberWidth;
                context.DrawText(number, new Point(numberX, baselineY - number.Baseline));
            }

            foreach (var piece in line.Pieces)
            {
                var formatted = GetFormatted(piece.Text, piece.Brush);
                context.DrawText(formatted, new Point(contentStart + piece.X,
                    baselineY - formatted.Baseline));
            }
        }
    }

    private void DrawSelection(DrawingContext context, VisualLine line, double y,
        double contentStart, IBrush brush, (TextPosition Start, TextPosition End) range)
    {
        if (line.LogicalLine < range.Start.Line || line.LogicalLine > range.End.Line)
            return;
        var selectedStart = line.LogicalLine == range.Start.Line ? range.Start.Offset : 0;
        var selectedEnd = line.LogicalLine == range.End.Line ? range.End.Offset : int.MaxValue;
        if (selectedEnd <= selectedStart)
            return;

        foreach (var piece in line.Pieces)
        {
            var pieceStart = piece.Offset;
            var pieceEnd = piece.Offset + piece.Text.Length;
            var from = Math.Max(selectedStart, pieceStart);
            var to = Math.Min(selectedEnd, pieceEnd);
            if (to <= from)
                continue;
            var x1 = piece.X + OffsetInPiece(piece, from - piece.Offset);
            var x2 = piece.X + OffsetInPiece(piece, to - piece.Offset);
            if (x2 <= x1)
                continue;
            context.DrawRectangle(brush, null,
                new Rect(contentStart + x1, y + 2, x2 - x1, LineHeight - 4));
        }
    }

    private double OffsetInPiece(VisualPiece piece, int localOffset)
    {
        if (localOffset <= 0)
            return 0;
        if (localOffset >= piece.Text.Length)
            return piece.Width;
        return CreateFormatted(piece.Text[..localOffset], Brushes.Black)
            .WidthIncludingTrailingWhitespace;
    }

    private (TextPosition Start, TextPosition End)? NormalizedSelection()
    {
        if (_selectionAnchor is not { } anchor || _selectionFocus is not { } focus || anchor == focus)
            return null;
        if (Compare(anchor, focus) <= 0)
            return (anchor, focus);
        return (focus, anchor);
    }

    private static int Compare(TextPosition left, TextPosition right)
    {
        var line = left.Line.CompareTo(right.Line);
        return line != 0 ? line : left.Offset.CompareTo(right.Offset);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var point = e.GetPosition(this);
            if (!TryHitTest(point, out var position))
            {
                ClearSelection();
                e.Handled = true;
                return;
            }

            Focus();
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _selectionFocus is not null)
                _selectionFocus = position;
            else
            {
                _selectionAnchor = position;
                _selectionFocus = position;
            }
            _selecting = true;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_selecting && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            AutoScrollDuringSelection(e.GetPosition(this));
            var position = HitTestClamped(e.GetPosition(this));
            if (position is { } pos && _selectionFocus != pos)
            {
                _selectionFocus = pos;
                InvalidateVisual();
            }
            e.Handled = true;
        }
        base.OnPointerMoved(e);
    }

    private void AutoScrollDuringSelection(Point point)
    {
        if (_scrollViewer is null || _scrollViewer.Viewport.Height <= 0)
            return;
        var offset = _scrollViewer.Offset;
        var viewportHeight = _scrollViewer.Viewport.Height;
        var viewTop = offset.Y;
        var viewBottom = viewTop + viewportHeight;
        const double edge = 26;
        double delta = 0;
        if (point.Y < viewTop + edge)
            delta = -Math.Min(64, (viewTop + edge - point.Y) * 0.6 + 10);
        else if (point.Y > viewBottom - edge)
            delta = Math.Min(64, (point.Y - (viewBottom - edge)) * 0.6 + 10);
        if (delta == 0)
            return;
        var maxOffset = Math.Max(0, _scrollViewer.Extent.Height - viewportHeight);
        var next = Math.Clamp(offset.Y + delta, 0, maxOffset);
        if (Math.Abs(next - offset.Y) > 0.01)
            _scrollViewer.Offset = new Vector(offset.X, next);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_selecting)
        {
            _selecting = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
        base.OnPointerReleased(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            if (e.Key == Key.C)
            {
                CopySelection();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.A && _code is { Lines.Count: > 0 })
            {
                _selectionAnchor = new TextPosition(0, 0);
                _selectionFocus = new TextPosition(_code.Lines.Count - 1, _code.Lines[^1].Raw.Length);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }
        if (e.Key == Key.Escape && NormalizedSelection() is not null)
        {
            ClearSelection();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void CopySelection()
    {
        if (NormalizedSelection() is not { } range || _code is null)
            return;
        var builder = new StringBuilder();
        for (var lineIndex = range.Start.Line; lineIndex <= range.End.Line; lineIndex++)
        {
            var raw = _code.Lines[lineIndex].Raw;
            var start = lineIndex == range.Start.Line ? Math.Clamp(range.Start.Offset, 0, raw.Length) : 0;
            var end = lineIndex == range.End.Line ? Math.Clamp(range.End.Offset, 0, raw.Length) : raw.Length;
            if (end > start)
                builder.Append(raw, start, end - start);
            if (lineIndex < range.End.Line)
                builder.Append('\n');
        }
        var text = builder.ToString();
        if (text.Length == 0)
            return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(text));
        _ = clipboard.SetDataAsync(transfer);
    }

    private bool TryHitTest(Point point, out TextPosition position)
    {
        position = default;
        if (_visualLines.Count == 0)
            return false;
        var contentX = point.X - PaddingLeft - _gutterWidth;
        var relativeY = point.Y - PaddingTop;
        if (relativeY < 0)
            return false;
        var index = (int)(relativeY / LineHeight);
        if (index < 0 || index >= _visualLines.Count)
            return false;
        var line = _visualLines[index];
        if (contentX < -6 || contentX > line.Width + 6)
            return false;
        position = PositionAt(line, Math.Clamp(contentX, 0, line.Width));
        return true;
    }

    private TextPosition? HitTestClamped(Point point)
    {
        if (_visualLines.Count == 0)
            return null;
        var relativeY = Math.Clamp(point.Y - PaddingTop, 0,
            Math.Max(0, _visualLines.Count * LineHeight - 0.01));
        var index = Math.Clamp((int)(relativeY / LineHeight), 0, _visualLines.Count - 1);
        var line = _visualLines[index];
        var contentX = point.X - PaddingLeft - _gutterWidth;
        return PositionAt(line, Math.Clamp(contentX, 0, line.Width));
    }

    private TextPosition PositionAt(VisualLine line, double x)
    {
        if (line.Pieces.Count == 0)
            return new TextPosition(line.LogicalLine, 0);
        for (var i = 0; i < line.Pieces.Count; i++)
        {
            var piece = line.Pieces[i];
            var isLast = i == line.Pieces.Count - 1;
            if (x <= piece.X + piece.Width || isLast)
            {
                var localX = Math.Clamp(x - piece.X, 0, piece.Width);
                var offset = piece.Offset + CharOffsetAtWidth(piece, localX);
                return new TextPosition(line.LogicalLine, offset);
            }
        }
        var last = line.Pieces[^1];
        return new TextPosition(line.LogicalLine, last.Offset + last.Text.Length);
    }

    private int CharOffsetAtWidth(VisualPiece piece, double width)
    {
        if (width <= 0 || piece.Text.Length == 0)
            return 0;
        if (width >= piece.Width)
            return piece.Text.Length;
        var low = 0;
        var high = piece.Text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            var current = CreateFormatted(piece.Text[..mid], Brushes.Black)
                .WidthIncludingTrailingWhitespace;
            if (current <= width)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    private readonly record struct TextPosition(int Line, int Offset);
    private sealed record TokenPiece(int Offset, string Text, IBrush Brush);

    private sealed class VisualPiece(string text, int offset, double x, double width, IBrush brush)
    {
        public string Text { get; } = text;
        public int Offset { get; } = offset;
        public double X { get; } = x;
        public double Width { get; } = width;
        public IBrush Brush { get; } = brush;
    }

    private sealed class VisualLine(int logicalLine)
    {
        public int LogicalLine { get; } = logicalLine;
        public bool IsFirst { get; set; }
        public double Width { get; set; }
        public List<VisualPiece> Pieces { get; } = [];
        public double NumberWidth { get; set; }
    }
}
