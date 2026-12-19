using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Utilities;
using Avalonia.VisualTree;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>A place in the document: a paragraph, and a character offset within it.</summary>
public readonly record struct DocumentPosition(int Paragraph, int Offset) : IComparable<DocumentPosition>
{
    public int CompareTo(DocumentPosition other) => Paragraph != other.Paragraph ? Paragraph.CompareTo(other.Paragraph) : Offset.CompareTo(other.Offset);

    public static bool operator <(DocumentPosition left, DocumentPosition right) => left.CompareTo(right) < 0;
    public static bool operator >(DocumentPosition left, DocumentPosition right) => left.CompareTo(right) > 0;
    public static bool operator <=(DocumentPosition left, DocumentPosition right) => left.CompareTo(right) <= 0;
    public static bool operator >=(DocumentPosition left, DocumentPosition right) => left.CompareTo(right) >= 0;
}

/// <summary>Where a caret movement key takes the caret.</summary>
public enum CaretMove
{
    Left, Right, WordLeft, WordRight, Up, Down, LineStart, LineEnd,
    ParagraphStart, NextParagraph, DocumentStart, DocumentEnd, PageUp, PageDown
}

/// <summary>
/// The page of text: every paragraph drawn one under another on a single surface, with one caret and one selection
/// that can run across paragraphs, as in Word and Google Docs. It draws and moves the caret; the window makes the edits.
/// </summary>
public sealed class DocumentEditor : Control
{
    private const double DipsPerHalfPoint = 2.0 / 3.0;
    private const double ParagraphSpacing = 8;
    private const double PageBreakHeight = 26;
    private const double MarkerGap = 8;
    private const double MarkMarkWidth = 6;
    private const double LineHeightFactor = 1.3;
    private const double DefaultWidth = 600;
    private const double SelectionOpacity = 0.35;
    private const double AutoScrollStep = 40;
    private const int BlinkMilliseconds = 530;
    private const int AutoScrollMilliseconds = 40;
    private static readonly Color DarkPage = Color.Parse("#1A1A1D");

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<DocumentEditor>();
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<DocumentEditor>();
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<DocumentEditor, IBrush?>(nameof(SelectionBrush), new ImmutableSolidColorBrush(Color.Parse("#2F7DE1")));

    private sealed class Block(ParagraphItem item)
    {
        public ParagraphItem Item { get; } = item;
        public TextLayout? Layout { get; set; }
        public TextLayout? Marker { get; set; }
        public double Top { get; set; }
        public double Height { get; set; }
        public double TextLeft { get; set; }
        public double BreakHeight { get; set; }
        public double TextTop => Top + BreakHeight;
    }

    private List<Block> _blocks = [];
    private double _width = DefaultWidth;
    private double _height;
    private bool _dirty = true;
    private DocumentPosition _anchor;
    private DocumentPosition _caret;
    private double _desiredX = double.NaN;
    private bool _caretOn = true;
    private bool _dragging;
    private Point _lastPointer;
    private TextLayout? _breakLabel;
    private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(BlinkMilliseconds) };
    private readonly DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(AutoScrollMilliseconds) };
    private readonly InputClient _client;
    private EditorPeer? _peer;

    static DocumentEditor()
    {
        FocusableProperty.OverrideDefaultValue<DocumentEditor>(true);
        TextInputMethodClientRequestedEvent.AddClassHandler<DocumentEditor>((editor, e) => e.Client = editor._client);
        AffectsRender<DocumentEditor>(SelectionBrushProperty);
    }

    public DocumentEditor()
    {
        _client = new InputClient(this);
        _blink.Tick += (_, _) =>
        {
            _caretOn = !_caretOn;
            InvalidateVisual();
        };
        _autoScroll.Tick += (_, _) => ScrollWhileDragging();
        ActualThemeVariantChanged += (_, _) => Relayout();
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    /// <summary>Raised whenever the caret or the selection moves, or the text under them changes.</summary>
    public event EventHandler? SelectionChanged;

    // ---- Content ----

    public int Count => _blocks.Count;

    public ParagraphItem this[int index] => _blocks[index].Item;

    public int LengthOf(int paragraph) => _blocks[paragraph].Item.Text.Length;

    /// <summary>Shows these paragraphs. The caret and selection stay where they were, as far as the new text allows.</summary>
    public void SetItems(IReadOnlyList<ParagraphItem> items)
    {
        foreach (var block in _blocks) Dispose(block);
        _blocks = items.Select(item => new Block(item)).ToList();
        _anchor = Clamp(_anchor);
        _caret = Clamp(_caret);
        Relayout();
        Changed(reveal: false);
    }

    /// <summary>Shows one paragraph's new text and look. Nothing else is laid out again.</summary>
    public void Replace(int index, ParagraphItem item)
    {
        Dispose(_blocks[index]);
        _blocks[index] = new Block(item);
        _anchor = Clamp(_anchor);
        _caret = Clamp(_caret);
        _dirty = true;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private static void Dispose(Block block)
    {
        block.Layout?.Dispose();
        block.Marker?.Dispose();
    }

    private void Relayout()
    {
        foreach (var block in _blocks)
        {
            Dispose(block);
            block.Layout = null;
            block.Marker = null;
        }
        _breakLabel?.Dispose();
        _breakLabel = null;
        _dirty = true;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ForegroundProperty || change.Property == FontFamilyProperty) Relayout();
    }

    // ---- Caret and selection ----

    public DocumentPosition Anchor => _anchor;
    public DocumentPosition Caret => _caret;
    public DocumentPosition Start => _anchor <= _caret ? _anchor : _caret;
    public DocumentPosition End => _anchor <= _caret ? _caret : _anchor;
    public bool HasSelection => _anchor != _caret;

    public DocumentPosition Clamp(DocumentPosition position)
    {
        if (_blocks.Count == 0) return default;
        var paragraph = Math.Clamp(position.Paragraph, 0, _blocks.Count - 1);
        return new DocumentPosition(paragraph, Math.Clamp(position.Offset, 0, LengthOf(paragraph)));
    }

    /// <summary>Selects from <paramref name="anchor"/> to <paramref name="caret"/>, the caret being the end that moves.</summary>
    public void Select(DocumentPosition anchor, DocumentPosition caret)
    {
        _anchor = Clamp(anchor);
        _caret = Clamp(caret);
        _desiredX = double.NaN;
        Changed(reveal: true);
    }

    public void SetCaret(DocumentPosition position) => Select(position, position);

    public void SelectAll()
    {
        if (_blocks.Count == 0) return;
        Select(new DocumentPosition(0, 0), new DocumentPosition(_blocks.Count - 1, LengthOf(_blocks.Count - 1)));
    }

    /// <summary>The selected text, with a line break between paragraphs.</summary>
    public string SelectedText => HasSelection ? TextBetween(Start, End) : string.Empty;

    public string TextBetween(DocumentPosition first, DocumentPosition to)
    {
        if (first.Paragraph == to.Paragraph) return this[first.Paragraph].Text[first.Offset..to.Offset];
        var parts = new List<string> { this[first.Paragraph].Text[first.Offset..] };
        for (var i = first.Paragraph + 1; i < to.Paragraph; i++) parts.Add(this[i].Text);
        parts.Add(this[to.Paragraph].Text[..to.Offset]);
        return string.Join('\n', parts);
    }

    private void Changed(bool reveal)
    {
        _caretOn = true;
        if (IsFocused) _blink.Start();
        InvalidateVisual();
        _client.CursorMoved();
        if (reveal && _blocks.Count > 0 && IsEffectivelyVisible) this.BringIntoView(CaretRectangle);
        _peer?.CaretMoved(_caret.Paragraph);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MoveCaretTo(DocumentPosition position, bool extend, bool keepColumn = false)
    {
        if (!keepColumn) _desiredX = double.NaN;
        _caret = Clamp(position);
        if (!extend) _anchor = _caret;
        Changed(reveal: true);
    }

    // ---- Movement ----

    /// <summary>Moves the caret, or with <paramref name="extend"/> (Shift) stretches the selection to the new place.</summary>
    public void Move(CaretMove move, bool extend)
    {
        if (_blocks.Count == 0) return;
        EnsureLayout();
        var keepColumn = false;
        DocumentPosition target;
        switch (move)
        {
            case CaretMove.Left: target = !extend && HasSelection ? Start : Step(_caret, backwards: true, byWord: false); break;
            case CaretMove.Right: target = !extend && HasSelection ? End : Step(_caret, backwards: false, byWord: false); break;
            case CaretMove.WordLeft: target = Step(_caret, backwards: true, byWord: true); break;
            case CaretMove.WordRight: target = Step(_caret, backwards: false, byWord: true); break;
            case CaretMove.Up: target = Vertical(-1); keepColumn = true; break;
            case CaretMove.Down: target = Vertical(1); keepColumn = true; break;
            case CaretMove.LineStart: target = LineEdge(atStart: true); break;
            case CaretMove.LineEnd: target = LineEdge(atStart: false); break;
            case CaretMove.ParagraphStart:
                target = _caret.Offset > 0 || _caret.Paragraph == 0 ? new DocumentPosition(_caret.Paragraph, 0) : new DocumentPosition(_caret.Paragraph - 1, 0);
                break;
            case CaretMove.NextParagraph:
                target = _caret.Paragraph + 1 < _blocks.Count ? new DocumentPosition(_caret.Paragraph + 1, 0) : new DocumentPosition(_caret.Paragraph, LengthOf(_caret.Paragraph));
                break;
            case CaretMove.DocumentStart: target = default; break;
            case CaretMove.DocumentEnd: target = new DocumentPosition(_blocks.Count - 1, LengthOf(_blocks.Count - 1)); break;
            case CaretMove.PageUp: target = Page(-1); keepColumn = true; break;
            default: target = Page(1); keepColumn = true; break;
        }
        MoveCaretTo(target, extend, keepColumn);
    }

    /// <summary>The place one character (or word) before or after, running on into the neighbouring paragraph at an end.</summary>
    public DocumentPosition Step(DocumentPosition origin, bool backwards, bool byWord)
    {
        var text = this[origin.Paragraph].Text;
        if (backwards)
        {
            if (origin.Offset > 0) return origin with { Offset = byWord ? WordStart(text, origin.Offset) : PreviousElement(text, origin.Offset) };
            return origin.Paragraph == 0 ? origin : new DocumentPosition(origin.Paragraph - 1, LengthOf(origin.Paragraph - 1));
        }
        if (origin.Offset < text.Length) return origin with { Offset = byWord ? WordEnd(text, origin.Offset) : NextElement(text, origin.Offset) };
        return origin.Paragraph + 1 < _blocks.Count ? new DocumentPosition(origin.Paragraph + 1, 0) : origin;
    }

    private DocumentPosition Vertical(int direction)
    {
        var rect = CaretRectangle;
        if (double.IsNaN(_desiredX)) _desiredX = rect.X;
        var block = _blocks[_caret.Paragraph];
        var line = block.Layout!.GetLineIndexFromCharacterIndex(_caret.Offset, false);
        double y;
        if (direction < 0)
        {
            if (line > 0) y = rect.Top - 1;
            else if (_caret.Paragraph == 0) return default;
            else
            {
                var previous = _blocks[_caret.Paragraph - 1];
                y = previous.TextTop + previous.Layout!.Height - 1;
            }
        }
        else
        {
            if (line < block.Layout.TextLines.Count - 1) y = rect.Bottom + 1;
            else if (_caret.Paragraph == _blocks.Count - 1) return new DocumentPosition(_caret.Paragraph, LengthOf(_caret.Paragraph));
            else y = _blocks[_caret.Paragraph + 1].TextTop + 1;
        }
        return HitTest(new Point(_desiredX, y));
    }

    private DocumentPosition LineEdge(bool atStart)
    {
        var layout = _blocks[_caret.Paragraph].Layout!;
        var index = layout.GetLineIndexFromCharacterIndex(_caret.Offset, false);
        var line = layout.TextLines[index];
        if (atStart) return _caret with { Offset = line.FirstTextSourceIndex };
        var last = index == layout.TextLines.Count - 1;
        var end = line.FirstTextSourceIndex + line.Length - line.NewLineLength - (last ? 0 : line.TrailingWhitespaceLength);
        return _caret with { Offset = Math.Clamp(end, line.FirstTextSourceIndex, LengthOf(_caret.Paragraph)) };
    }

    private DocumentPosition Page(int direction)
    {
        var scroll = ScrollHost;
        var distance = scroll is { Viewport.Height: > 0 } ? scroll.Viewport.Height : 400;
        var rect = CaretRectangle;
        if (double.IsNaN(_desiredX)) _desiredX = rect.X;
        var y = rect.Top + (direction * distance);
        if (scroll is not null)
        {
            var most = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
            scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(scroll.Offset.Y + (direction * distance), 0, most));
        }
        if (y < 0) return default;
        if (y > _height) return new DocumentPosition(_blocks.Count - 1, LengthOf(_blocks.Count - 1));
        return HitTest(new Point(_desiredX, y));
    }

    private ScrollViewer? ScrollHost => this.FindAncestorOfType<ScrollViewer>();

    // ---- Text boundaries ----

    private static int NextElement(string text, int offset) => offset + StringInfo.GetNextTextElementLength(text.AsSpan(offset));

    private static int PreviousElement(string text, int offset)
    {
        var starts = StringInfo.ParseCombiningCharacters(text);
        var at = Array.BinarySearch(starts, offset);
        if (at < 0) at = ~at;
        return at == 0 ? 0 : starts[at - 1];
    }

    private enum CharKind { Space, Word, Other }

    private static CharKind KindOf(char c) =>
        char.IsWhiteSpace(c) ? CharKind.Space : char.IsLetterOrDigit(c) || c is '_' or '\'' or '’' ? CharKind.Word : CharKind.Other;

    public static int WordStart(string text, int offset)
    {
        var i = offset;
        while (i > 0 && KindOf(text[i - 1]) == CharKind.Space) i--;
        if (i == 0) return 0;
        var kind = KindOf(text[i - 1]);
        while (i > 0 && KindOf(text[i - 1]) == kind) i--;
        return i;
    }

    public static int WordEnd(string text, int offset)
    {
        var i = offset;
        if (i < text.Length && KindOf(text[i]) != CharKind.Space)
        {
            var kind = KindOf(text[i]);
            while (i < text.Length && KindOf(text[i]) == kind) i++;
        }
        while (i < text.Length && KindOf(text[i]) == CharKind.Space) i++;
        return i;
    }

    private void SelectWordAt(DocumentPosition position)
    {
        var text = this[position.Paragraph].Text;
        if (text.Length == 0)
        {
            SetCaret(position);
            return;
        }
        var at = Math.Min(position.Offset, text.Length - 1);
        var kind = KindOf(text[at]);
        var start = at;
        while (start > 0 && KindOf(text[start - 1]) == kind) start--;
        var end = at;
        while (end < text.Length && KindOf(text[end]) == kind) end++;
        Select(position with { Offset = start }, position with { Offset = end });
    }

    private void SelectParagraphAt(DocumentPosition position)
    {
        var next = position.Paragraph + 1 < _blocks.Count
            ? new DocumentPosition(position.Paragraph + 1, 0)
            : new DocumentPosition(position.Paragraph, LengthOf(position.Paragraph));
        Select(new DocumentPosition(position.Paragraph, 0), next);
    }

    // ---- Layout ----

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : DefaultWidth;
        if (!width.Equals(_width))
        {
            _width = width;
            foreach (var block in _blocks) block.Layout = null;
            _dirty = true;
        }
        EnsureLayout();
        return new Size(_width, _height);
    }

    private void EnsureLayout()
    {
        if (!_dirty) return;
        var y = 0.0;
        foreach (var block in _blocks)
        {
            if (block.Layout is null) Build(block);
            block.Top = y;
            y += block.Height;
        }
        _height = y;
        _dirty = false;
    }

    private void Build(Block block)
    {
        var item = block.Item;
        var left = item.Indent.Left + (item.HasMarker ? item.MarkerWidth : 0);
        block.TextLeft = left;
        block.BreakHeight = item.HasPageBreak ? PageBreakHeight : 0;
        var layout = CreateLayout(item, Math.Max(20, _width - left));
        block.Layout = layout;
        block.Marker = item.HasMarker
            ? new TextLayout(item.Marker, new Typeface(item.Font ?? FontFamily, item.Style, item.Weight), item.Size, item.TextBrush ?? Foreground,
                TextAlignment.Right, TextWrapping.NoWrap, maxWidth: Math.Max(1, item.MarkerWidth - MarkerGap))
            : null;
        block.Height = block.BreakHeight + Math.Max(layout.Height, item.Size * LineHeightFactor) + ParagraphSpacing;
    }

    private TextLayout CreateLayout(ParagraphItem item, double width)
    {
        var overrides = new List<ValueSpan<TextRunProperties>>();
        foreach (var span in item.Spans)
        {
            var end = Math.Min(span.Start + span.Length, item.Text.Length);
            if (end > span.Start) overrides.Add(new ValueSpan<TextRunProperties>(span.Start, end - span.Start, Look(span, item)));
        }
        return new TextLayout(item.Text, new Typeface(item.Font ?? FontFamily, item.Style, item.Weight), item.Size, item.TextBrush ?? Foreground,
            item.Align, TextWrapping.Wrap, flowDirection: FlowDirection, maxWidth: width, textStyleOverrides: overrides);
    }

    private GenericTextRunProperties Look(TextSpan span, ParagraphItem item)
    {
        var typeface = new Typeface(
            span.Font.Length > 0 ? new FontFamily(span.Font) : item.Font ?? FontFamily,
            span.Italic ? FontStyle.Italic : FontStyle.Normal,
            span.Bold ? FontWeight.Bold : FontWeight.Normal);
        var highlight = HighlightColour(span.Highlight);
        return new GenericTextRunProperties(
            typeface,
            span.HalfPoints is { } half ? half * DipsPerHalfPoint : item.Size,
            span.Underline ? TextDecorations.Underline : null,
            Ink(span.Colour, highlight, item.TextBrush ?? Foreground),
            highlight is { } back ? new SolidColorBrush(back) : null);
    }

    private IBrush? Ink(string colour, Color? highlight, IBrush? fallback)
    {
        if (!Color.TryParse($"#{colour}", out var ink))
            return highlight is { } back ? (Luminance(back) > 0.18 ? Brushes.Black : Brushes.White) : fallback;
        // In the dark theme, lighten a dark colour until it can be read; the file keeps the saved colour.
        if (highlight is null && ActualThemeVariant == ThemeVariant.Dark)
            for (var i = 0; i < 20 && (Luminance(ink) + 0.05) / (Luminance(DarkPage) + 0.05) < 4.5; i++)
                ink = Color.FromRgb(Lift(ink.R), Lift(ink.G), Lift(ink.B));
        return new SolidColorBrush(ink);
    }

    private static byte Lift(byte value) => (byte)(value + Math.Ceiling((255 - value) * 0.15));

    private static double Luminance(Color c)
    {
        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
        return (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));
    }

    private static Color? HighlightColour(string? name) => name switch
    {
        "yellow" => Color.Parse("#FFFF00"), "green" => Color.Parse("#00FF00"), "cyan" => Color.Parse("#00FFFF"),
        "magenta" => Color.Parse("#FF00FF"), "blue" => Color.Parse("#0000FF"), "red" => Color.Parse("#FF0000"),
        "darkBlue" => Color.Parse("#000080"), "darkCyan" => Color.Parse("#008080"), "darkGreen" => Color.Parse("#008000"),
        "darkMagenta" => Color.Parse("#800080"), "darkRed" => Color.Parse("#800000"), "darkYellow" => Color.Parse("#808000"),
        "darkGray" => Color.Parse("#808080"), "lightGray" => Color.Parse("#C0C0C0"), "black" => Colors.Black, "white" => Colors.White,
        _ => null
    };

    // ---- Where things are ----

    /// <summary>The caret as a thin rectangle in this control's coordinates.</summary>
    public Rect CaretRectangle => CaretRect(_caret);

    public Rect CaretRect(DocumentPosition position)
    {
        EnsureLayout();
        if (_blocks.Count == 0) return default;
        var block = _blocks[Math.Clamp(position.Paragraph, 0, _blocks.Count - 1)];
        var rect = block.Layout!.HitTestTextPosition(Math.Clamp(position.Offset, 0, block.Item.Text.Length));
        return new Rect(block.TextLeft + rect.X, block.TextTop + rect.Y, 0, rect.Height > 0 ? rect.Height : block.Item.Size * LineHeightFactor);
    }

    /// <summary>The place in the text nearest a point in this control's coordinates.</summary>
    public DocumentPosition HitTest(Point point)
    {
        EnsureLayout();
        if (_blocks.Count == 0) return default;
        var index = BlockAt(point.Y);
        var block = _blocks[index];
        var local = new Point(point.X - block.TextLeft, Math.Clamp(point.Y - block.TextTop, 0, Math.Max(0, block.Layout!.Height - 1)));
        var hit = block.Layout.HitTestPoint(local).CharacterHit;
        return new DocumentPosition(index, Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength, 0, block.Item.Text.Length));
    }

    private int BlockAt(double y)
    {
        int low = 0, high = _blocks.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_blocks[middle].Top <= y) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    // ---- Drawing ----

    public override void Render(DrawingContext context)
    {
        EnsureLayout();
        // A fill, so that clicks anywhere on the page land here.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var (top, bottom) = VisibleRange();
        var selection = SelectionBrush;
        for (var i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];
            if (block.Top + block.Height < top) continue;
            if (block.Top > bottom) break;
            if (block.Item.HasPageBreak) DrawPageBreak(context, block);
            block.Marker?.Draw(context, new Point(block.Item.Indent.Left, block.TextTop));
            block.Layout!.Draw(context, new Point(block.TextLeft, block.TextTop));
            if (selection is not null && HasSelection && i >= Start.Paragraph && i <= End.Paragraph)
            {
                using (context.PushOpacity(SelectionOpacity))
                    foreach (var rect in SelectionRectangles(i, block)) context.FillRectangle(selection, rect);
            }
        }
        if (!HasSelection && IsFocused && _caretOn && _blocks.Count > 0)
        {
            var caret = CaretRectangle;
            context.FillRectangle(Foreground ?? Brushes.Black, new Rect(caret.X, caret.Y, 1, caret.Height));
        }
    }

    private (double Top, double Bottom) VisibleRange()
    {
        if (ScrollHost is not { Viewport.Height: > 0 } scroll) return (double.NegativeInfinity, double.PositiveInfinity);
        return (scroll.Offset.Y, scroll.Offset.Y + scroll.Viewport.Height);
    }

    private IEnumerable<Rect> SelectionRectangles(int index, Block block)
    {
        var from = index == Start.Paragraph ? Start.Offset : 0;
        var to = index == End.Paragraph ? End.Offset : block.Item.Text.Length;
        var origin = new Vector(block.TextLeft, block.TextTop);
        if (to > from)
            foreach (var rect in block.Layout!.HitTestTextRange(from, to - from)) yield return rect.Translate(origin);
        // The paragraph's end is selected too when the selection goes on into the next one.
        if (index < End.Paragraph)
        {
            var end = block.Layout!.HitTestTextPosition(block.Item.Text.Length);
            yield return new Rect(origin.X + end.X, origin.Y + end.Y, MarkMarkWidth, end.Height > 0 ? end.Height : block.Item.Size * LineHeightFactor);
        }
    }

    private void DrawPageBreak(DrawingContext context, Block block)
    {
        var rule = Resource("Outline", Brushes.Gray);
        var ink = Resource("OnSurfaceVariant", Brushes.Gray);
        _breakLabel ??= new TextLayout("Page break", new Typeface(FontFamily), 12, ink, TextAlignment.Left, TextWrapping.NoWrap);
        var middle = block.Top + (PageBreakHeight / 2);
        var labelLeft = (_width - _breakLabel.Width) / 2;
        var pen = new Pen(rule, 1);
        context.DrawLine(pen, new Point(0, middle), new Point(Math.Max(0, labelLeft - MarkerGap), middle));
        context.DrawLine(pen, new Point(labelLeft + _breakLabel.Width + MarkerGap, middle), new Point(_width, middle));
        _breakLabel.Draw(context, new Point(labelLeft, middle - (_breakLabel.Height / 2)));
    }

    private IBrush Resource(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : fallback;

    // ---- Focus ----

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _caretOn = true;
        _blink.Start();
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _blink.Stop();
        InvalidateVisual();
    }

    // ---- Mouse ----

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        Focus(NavigationMethod.Pointer);
        if (_blocks.Count == 0) return;
        var position = HitTest(point.Position);
        if (point.Properties.IsRightButtonPressed)
        {
            // A right-click inside the selection keeps it for the menu; anywhere else it moves the caret first.
            if (!HasSelection || position < Start || position > End) SetCaret(position);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        switch ((e.ClickCount - 1) % 3)
        {
            case 0:
                _desiredX = double.NaN;
                _caret = position;
                if ((e.KeyModifiers & KeyModifiers.Shift) == 0) _anchor = position;
                Changed(reveal: false);
                _dragging = true;
                _lastPointer = point.Position;
                _autoScroll.Start();
                e.Pointer.Capture(this);
                break;
            case 1: SelectWordAt(position); break;
            default: SelectParagraphAt(position); break;
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        _lastPointer = e.GetPosition(this);
        MoveCaretTo(HitTest(_lastPointer), extend: true);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        _autoScroll.Stop();
        e.Pointer.Capture(null);
    }

    /// <summary>While the button is held down outside the window's text area, keeps scrolling and stretching the selection.</summary>
    private void ScrollWhileDragging()
    {
        if (!_dragging || ScrollHost is not { } scroll || this.TranslatePoint(_lastPointer, scroll) is not { } inView) return;
        var height = scroll.Viewport.Height;
        var delta = inView.Y < 0
            ? Math.Max(-AutoScrollStep, (inView.Y / 2) - 2)
            : inView.Y > height ? Math.Min(AutoScrollStep, ((inView.Y - height) / 2) + 2) : 0;
        if (delta == 0) return;
        var most = Math.Max(0, scroll.Extent.Height - height);
        var before = scroll.Offset.Y;
        var after = Math.Clamp(before + delta, 0, most);
        if (after == before) return;
        scroll.Offset = new Vector(scroll.Offset.X, after);
        _lastPointer = new Point(_lastPointer.X, _lastPointer.Y + (after - before));
        MoveCaretTo(HitTest(_lastPointer), extend: true);
    }

    // ---- Input method and screen readers ----

    /// <summary>What a screen reader says for the paragraph the caret is in.</summary>
    public string CurrentLabel => _blocks.Count == 0 ? "Document" : this[_caret.Paragraph].Label;

    public string CurrentText => _blocks.Count == 0 ? string.Empty : this[_caret.Paragraph].Text;

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new EditorPeer(this);

    private sealed class EditorPeer(DocumentEditor owner) : ControlAutomationPeer(owner), IValueProvider
    {
        private int _paragraph = -1;

        public bool IsReadOnly => false;

        public string? Value => owner.CurrentText;

        public void SetValue(string? value)
        {
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

        protected override string? GetNameCore() => owner.CurrentLabel;

        public void CaretMoved(int paragraph)
        {
            if (paragraph == _paragraph) return;
            _paragraph = paragraph;
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, null, Value);
        }
    }

    private sealed class InputClient(DocumentEditor owner) : TextInputMethodClient
    {
        public override Visual TextViewVisual => owner;

        public override bool SupportsPreedit => false;

        public override bool SupportsSurroundingText => false;

        public override string SurroundingText => string.Empty;

        public override Rect CursorRectangle => owner.CaretRectangle;

        public override TextSelection Selection
        {
            get => default;
            set { }
        }

        public void CursorMoved() => RaiseCursorRectangleChanged();
    }
}
