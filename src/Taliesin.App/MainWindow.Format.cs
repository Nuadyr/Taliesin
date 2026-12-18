using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Taliesin.Core;

namespace Taliesin.App;

// Text formatting, paragraph styles, lists and page layout.
public partial class MainWindow
{
    private const int TwipsPerDip = 15;
    private const int SizeStep = 2;
    private const int PaperTolerance = 30;
    private static readonly (int Width, int Height)[] Papers = [(12240, 15840), (11906, 16838), (12240, 20160)];
    private static readonly int[] MarginSizes = [1440, 720, 1080, 2160];
    private const string AutoColour = DocxPackage.AutomaticColour;
    private const int SwatchSize = 16;
    private const int SwatchGap = 8;
    private const string StyleSample = "Aa";
    private const string HeadingPrefix = "Heading";
    private static readonly (string Name, string Hex)[] Colours =
    [
        ("Automatic", AutoColour), ("Black", "000000"), ("Dark grey", "404040"), ("Dark red", "C00000"), ("Dark orange", "9C4A00"),
        ("Dark green", "1E6B2E"), ("Teal", "006666"), ("Blue", "0B4F9C"), ("Dark blue", "1F3864"), ("Purple", "6B2C91")
    ];
    private static readonly string[] FallbackFonts =
        ["DejaVu Sans", "DejaVu Sans Mono", "DejaVu Serif", "Liberation Mono", "Liberation Sans", "Liberation Serif", "Noto Sans", "Noto Serif"];
    private static readonly Lazy<IReadOnlyList<string>> InstalledFonts = new(FindInstalledFonts);
    private bool _updatingPage;
    private bool _syncingBar;
    private bool _rememberedAll;
    private (int Index, int Start, int End)? _remembered;
    private IReadOnlyList<ParagraphFormat> _formats = [];
    private readonly Dictionary<Button, string> _styleNames = [];

    private void OnBold(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Bold);
    private void OnItalic(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Italic);
    private void OnUnderline(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Underline);
    private void OnLarger(object? sender, RoutedEventArgs e) => ChangeSize(SizeStep);
    private void OnSmaller(object? sender, RoutedEventArgs e) => ChangeSize(-SizeStep);
    private void OnAlignLeft(object? sender, RoutedEventArgs e) => Align("left");
    private void OnAlignCenter(object? sender, RoutedEventArgs e) => Align("center");
    private void OnAlignRight(object? sender, RoutedEventArgs e) => Align("right");
    private void OnAlignJustify(object? sender, RoutedEventArgs e) => Align("both");

    private bool InDocument => FocusManager?.GetFocusedElement() is TextBox { DataContext: ParagraphItem };

    /// <summary>True when the whole document is selected, including when that was so just before focus moved to one of the format bar's drop-downs.</summary>
    private bool WholeDocument => _allSelected || (_rememberedAll && !InDocument);

    /// <summary>
    /// Notes what is selected in the paragraph that has focus. A drop-down in the format bar takes focus away and a text box
    /// forgets its selection when that happens, so this is called just before focus can move.
    /// </summary>
    private void RememberSelection()
    {
        if (FocusManager?.GetFocusedElement() is not TextBox { DataContext: ParagraphItem item } box) return;
        _rememberedAll = _allSelected;
        _remembered = (item.Index, Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd));
    }

    /// <summary>The ranges to format: every paragraph when the whole document is selected, else the selection, else the current paragraph.</summary>
    private List<(int Index, int Start, int End, bool Selected)> FormatTargets()
    {
        var texts = _document!.Paragraphs();
        if (WholeDocument) return texts.Select((text, at) => (at, 0, text.Length, false)).ToList();
        var index = Clamped(_current);
        var length = texts[index].Length;
        var box = Boxes().ElementAtOrDefault(index);
        if (box is not null && box.SelectionStart != box.SelectionEnd)
        {
            var start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), default, length);
            var end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), start, length);
            return [(index, start, end, true)];
        }
        if (!InDocument && _remembered is { } kept && kept.Index == index)
        {
            var start = Math.Clamp(kept.Start, default, length);
            var end = Math.Clamp(kept.End, start, length);
            if (end > start) return [(index, start, end, true)];
        }
        return [(index, 0, length, false)];
    }

    /// <summary>
    /// What character formatting applies to, as in Word: the selection, or the word the caret is inside.
    /// Empty when there is neither, and the change then waits for what is typed next.
    /// </summary>
    private List<(int Index, int Start, int End, bool Selected)> CharacterTargets()
    {
        var targets = FormatTargets();
        if (WholeDocument || targets[0].Selected) return targets.Where(t => t.End > t.Start).ToList();
        var index = targets[0].Index;
        var box = Boxes().ElementAtOrDefault(index);
        return box is not null && WordAt(_document!.Paragraphs()[index], box.CaretIndex) is { } word
            ? [(index, word.Start, word.End, false)]
            : [];
    }

    private static (int Start, int End)? WordAt(string text, int caret)
    {
        static bool InWord(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '_';
        if (caret <= 0 || caret >= text.Length || !InWord(text[caret - 1]) || !InWord(text[caret])) return null;
        var start = caret;
        while (start > 0 && InWord(text[start - 1])) start--;
        var end = caret;
        while (end < text.Length && InWord(text[end])) end++;
        return (start, end);
    }

    /// <summary>Formatting chosen with nothing to apply it to, waiting for text typed at this place.</summary>
    private sealed class PendingFormat(int index, int caret)
    {
        public int Index => index;
        public int Caret => caret;
        public Dictionary<RunFormat, bool> Toggles { get; } = [];
        public Dictionary<string, Action<int, int, int>> Changes { get; } = [];
        public int SizeDelta { get; set; }
    }

    private PendingFormat? _pending;

    private PendingFormat NextTyped()
    {
        var index = Clamped(_current);
        var box = Boxes().ElementAtOrDefault(index);
        var caret = box?.CaretIndex ?? 0;
        if (_pending is null || _pending.Index != index || _pending.Caret != caret) _pending = new PendingFormat(index, caret);
        // Back to the text, ready to type.
        box?.Focus();
        return _pending;
    }

    private void TypeFormatted(TextBox box, string text, PendingFormat next)
    {
        var index = next.Index;
        var (start, selected) = SelectionOf(box);
        _document!.ReplaceText(index, start, selected, text);
        var end = start + text.Length;
        foreach (var (kind, on) in next.Toggles) _document.SetFormat(index, start, end, kind, on);
        foreach (var change in next.Changes.Values) change(index, start, end);
        if (next.SizeDelta != 0) _document.ChangeFontSize(index, start, end, next.SizeDelta);
        StructureChanged();
        ShowParagraphs(index, end);
    }

    /// <summary>Re-draws after a formatting change, keeping the caret and selection the person had.</summary>
    private void AfterFormatting(List<(int Index, int Start, int End, bool Selected)> targets, string message)
    {
        var all = WholeDocument;
        var index = Clamped(_current);
        var caret = Boxes().ElementAtOrDefault(index)?.CaretIndex ?? 0;
        var first = targets[0];
        StructureChanged();
        ShowParagraphs(index, caret);
        if (all) SelectDocument(true);
        else if (first.Selected) Boxes().ElementAtOrDefault(first.Index)?.Select(first.Start, first.End);
        Status.Text = message;
    }

    private string Scope(List<(int Index, int Start, int End, bool Selected)> targets) =>
        WholeDocument || targets.Count > 1 ? "the whole document" : targets[0].Selected ? "the selection" : "the word";

    public void ToggleFormat(RunFormat kind)
    {
        if (_document is null) return;
        var targets = CharacterTargets();
        if (targets.Count == 0)
        {
            var next = NextTyped();
            // What typing here would give now: the choice already waiting, else the look of the character before the caret.
            var length = _document.Paragraphs()[next.Index].Length;
            var from = Math.Max(0, next.Caret - 1);
            var now = next.Toggles.TryGetValue(kind, out var chosen) ? chosen : length > 0 && _document.IsFormatted(next.Index, from, from + 1, kind);
            next.Toggles[kind] = !now;
            Status.Text = $"{kind} {(now ? "off" : "on")} for what you type next.";
            return;
        }
        var on = !targets.All(t => _document.IsFormatted(t.Index, t.Start, t.End, kind));
        foreach (var t in targets) _document.SetFormat(t.Index, t.Start, t.End, kind, on);
        AfterFormatting(targets, $"{kind} {(on ? "on" : "off")} for {Scope(targets)}.");
    }

    public void ChangeSize(int deltaHalfPoints)
    {
        if (_document is null) return;
        var word = deltaHalfPoints > default(int) ? "larger" : "smaller";
        var targets = CharacterTargets();
        if (targets.Count == 0)
        {
            NextTyped().SizeDelta += deltaHalfPoints;
            Status.Text = $"Text {word} for what you type next.";
            return;
        }
        foreach (var t in targets) _document.ChangeFontSize(t.Index, t.Start, t.End, deltaHalfPoints);
        AfterFormatting(targets, $"Text {word} for {Scope(targets)}.");
    }

    public void Align(string align)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        foreach (var t in targets) _document.SetAlignment(t.Index, align);
        AfterFormatting(targets, $"Aligned {(align == "both" ? "justified" : align)}.");
    }

    // ---- Paragraph styles, fonts, colours ----

    private void OnFontChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingBar || _document is null || FontBox.SelectedItem is not ComboBoxItem { Tag: string name }) return;
        ApplyFont(name.Length == default ? null : name);
    }

    private void OnColourChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingBar || _document is null || ColourBox.SelectedItem is not ComboBoxItem { Tag: string colour }) return;
        ApplyColour(colour);
    }

    private void ApplyNamedStyle(string name)
    {
        if (_document?.AvailableStyles().FirstOrDefault(s => s.Name == name) is { } style) ApplyStyle(style.Id);
    }

    /// <summary>Gives the paragraph (or every paragraph, when the whole document is selected) a style. <paramref name="id"/> is one of the ids the style drop-down holds.</summary>
    public void ApplyStyle(string id)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        var name = _document.AvailableStyles().FirstOrDefault(s => s.Id == id)?.Name ?? id;
        foreach (var t in targets)
        {
            if (_document.SetParagraphStyle(t.Index, id)) continue;
            Status.Text = $"This document can't take the {name} style.";
            SyncBar(_current);
            return;
        }
        AfterFormatting(targets, $"{name} style for {(targets.Count > 1 ? "the whole document" : "the paragraph")}.");
    }

    /// <summary>Sets the font of the selection, word or whole document. A null name goes back to the font the paragraph's style gives.</summary>
    public void ApplyFont(string? name) =>
        FormatCharacters("font", (index, start, end) => _document!.SetFont(index, start, end, name), name ?? "Default font");

    /// <summary>Sets the text colour of the selection, word or whole document: six hex digits, or "auto".</summary>
    public void ApplyColour(string colour) =>
        FormatCharacters("colour", (index, start, end) => _document!.SetColour(index, start, end, colour),
            $"{Colours.FirstOrDefault(c => c.Hex == colour).Name ?? colour} text");

    private void FormatCharacters(string kind, Action<int, int, int> apply, string done)
    {
        if (_document is null) return;
        var targets = CharacterTargets();
        if (targets.Count > 0)
        {
            foreach (var t in targets) apply(t.Index, t.Start, t.End);
            AfterFormatting(targets, $"{done} for {Scope(targets)}.");
        }
        else if (WholeDocument)
        {
            Status.Text = "There is no text to format here.";
            SyncBar(_current);
        }
        else
        {
            NextTyped().Changes[kind] = apply;
            Status.Text = $"{done} for what you type next.";
        }
    }

    private void OnHighlightChanged(object? sender, SelectionChangedEventArgs e) =>
        ApplyFrom(HighlightBox, (t, value) => _document!.SetHighlight(t.Index, t.Start, t.End, value), "Highlight changed");

    private void OnCharacterStyleChanged(object? sender, SelectionChangedEventArgs e) =>
        ApplyFrom(CharacterStyleBox, (t, value) => _document!.SetCharacterStyle(t.Index, t.Start, t.End, value), "Text style changed");

    /// <summary>Applies a drop-down choice, then clears the drop-down so the same choice can be made again.</summary>
    private void ApplyFrom(ComboBox box, Action<(int Index, int Start, int End), string?> apply, string done)
    {
        if (_syncingBar || _document is null || box.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var value = tag.Length == 0 ? null : tag;
        box.SelectedIndex = -1;
        FormatCharacters(done, (index, start, end) => apply((index, start, end), value), done);
    }

    private static IReadOnlyList<string> FindInstalledFonts()
    {
        try
        {
            var names = FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            return names.Count > default(int) ? names : FallbackFonts;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return FallbackFonts;
        }
    }

    private static ComboBoxItem ColourItem(string name, string hex)
    {
        var swatch = new Border
        {
            Width = SwatchSize, Height = SwatchSize, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
            Background = hex == AutoColour ? Brushes.Transparent : new SolidColorBrush(Color.Parse($"#{hex}"))
        };
        var item = new ComboBoxItem
        {
            Tag = hex,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = SwatchGap,
                Children = { swatch, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center } }
            }
        };
        AutomationProperties.SetName(item, name);
        return item;
    }

    private Button StyleButton(string id, string name)
    {
        var caption = new TextBlock
        {
            Text = name, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = name.StartsWith(HeadingPrefix, StringComparison.Ordinal) || name == "Title" ? FontWeight.Bold : FontWeight.Normal
        };
        caption.Bind(TextBlock.FontSizeProperty, caption.GetResourceObservable("RibbonCaption"));
        var button = new Button { Tag = id, Content = caption };
        button.Classes.Add("ribbon");
        button.Classes.Add("style");
        button.Click += (_, _) => ApplyStyle(id);
        var level = name == "Normal" ? "0" : name.StartsWith(HeadingPrefix + " ", StringComparison.Ordinal) ? name[(HeadingPrefix.Length + 1)..] : null;
        ToolTip.SetTip(button, level is ['0'] or [>= '1' and <= '6'] ? $"{name} (Ctrl+Alt+{level})" : name);
        AutomationProperties.SetName(button, $"{name} style");
        _styleNames[button] = name;
        return button;
    }

    /// <summary>Highlights the paragraph's style in the gallery, and says so to screen readers.</summary>
    private void MarkStyle(string? id)
    {
        foreach (var button in StyleGallery.Children.OfType<Button>())
        {
            var current = string.Equals(button.Tag as string, id, StringComparison.OrdinalIgnoreCase);
            button.Classes.Set("current", current);
            AutomationProperties.SetName(button, $"{_styleNames.GetValueOrDefault(button)} style{(current ? ", current" : string.Empty)}");
        }
    }

    /// <summary>Fills the style, font and colour drop-downs for the document that was just opened.</summary>
    private void BuildFormatBar()
    {
        if (_document is null) return;
        _syncingBar = true;
        try
        {
            StyleGallery.Children.Clear();
            _styleNames.Clear();
            foreach (var style in _document.AvailableStyles()) StyleGallery.Children.Add(StyleButton(style.Id, style.Name));
            HighlightBox.Items.Clear();
            foreach (var (label, value) in new[] { ("No highlight", ""), ("Yellow", "yellow"), ("Green", "green"), ("Cyan", "cyan"), ("Magenta", "magenta"), ("Red", "red"), ("Grey", "lightGray") })
                HighlightBox.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            CharacterStyleBox.Items.Clear();
            CharacterStyleBox.Items.Add(new ComboBoxItem { Content = "No text style", Tag = "" });
            foreach (var style in _document.CharacterStyles()) CharacterStyleBox.Items.Add(new ComboBoxItem { Content = style.Name, Tag = style.Id });
            FontBox.Items.Clear();
            FontBox.Items.Add(new ComboBoxItem { Content = "Default font", Tag = string.Empty });
            var fonts = InstalledFonts.Value.Concat(_document.FontsInUse()).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase);
            foreach (var font in fonts) FontBox.Items.Add(new ComboBoxItem { Content = font, Tag = font });
            if (ColourBox.Items.Count == default)
                foreach (var (name, hex) in Colours) ColourBox.Items.Add(ColourItem(name, hex));
        }
        finally
        {
            _syncingBar = false;
        }
    }

    /// <summary>Shows the style, font and colour of a paragraph in the format bar's drop-downs.</summary>
    private void SyncBar(int index)
    {
        if (_formats.Count == default) return;
        var format = _formats[Math.Clamp(index, default, _formats.Count - 1)];
        _syncingBar = true;
        try
        {
            MarkStyle(format.StyleId);
            FontBox.SelectedItem = Pick(FontBox, format.Font);
            ColourBox.SelectedItem = Pick(ColourBox, format.Colour);
            // The bar under the "A" shows the colour in use; automatic or mixed follows the theme.
            if (Color.TryParse($"#{format.Colour}", out var used)) ColourBar.Background = new SolidColorBrush(used);
            else ColourBar.Bind(Border.BackgroundProperty, ColourBar.GetResourceObservable("OnSurface"));
        }
        finally
        {
            _syncingBar = false;
        }
    }

    private static ComboBoxItem? Pick(ComboBox box, string? tag) =>
        tag is null ? null : box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gives the drawn paragraphs the font and colour their text has. Paragraphs with neither keep the editor's own look.</summary>
    private void ApplyLooks()
    {
        foreach (var box in Boxes())
        {
            if (box.DataContext is not ParagraphItem item) continue;
            if (item.Font is { } font) box.FontFamily = font;
            if (item.TextBrush is { } brush) box.Foreground = brush;
        }
        foreach (var box in Boxes()) box.ContextFlyout = DocumentMenu(box);
    }

    // ---- Lists ----

    private void OnBullets(object? sender, RoutedEventArgs e) => ToggleList(ListKind.Bullet);
    private void OnNumbers(object? sender, RoutedEventArgs e) => ToggleList(ListKind.Number);
    private void OnListIn(object? sender, RoutedEventArgs e) => MoveInList(1);
    private void OnListOut(object? sender, RoutedEventArgs e) => MoveInList(-1);

    /// <summary>Puts the paragraph (or paragraphs) in a list of this kind, or takes it out when it already is in one.</summary>
    public void ToggleList(ListKind kind)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        var formats = _document.Formats();
        var indices = targets.Select(t => t.Index).ToList();
        var next = indices.All(i => formats[i].List?.Kind == kind) ? ListKind.None : kind;
        if (!_document.SetList(indices, next))
        {
            Status.Text = "This document can't hold a list.";
            return;
        }
        AfterFormatting(targets, next switch
        {
            ListKind.Bullet => "Bulleted list.",
            ListKind.Number => "Numbered list.",
            _ => "Taken out of the list."
        });
    }

    /// <summary>Moves list items in (positive) or out (negative) one level.</summary>
    public void MoveInList(int delta)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        if (!_document.ChangeListLevel(targets.Select(t => t.Index).ToList(), delta))
        {
            Status.Text = "Nothing to move. Only list items move, and not past the first level or the ninth.";
            return;
        }
        AfterFormatting(targets, delta > default(int) ? "Moved in one level." : "Moved out one level.");
    }

    /// <summary>
    /// Enter: splits the paragraph. On an empty list item it moves out a level, or ends the list from the first level.
    /// At the end of a heading the new paragraph gets the style that follows it.
    /// </summary>
    private void SplitAtCaret(ParagraphItem item, TextBox box)
    {
        if ((box.Text?.Length ?? 0) == 0 && _formats.ElementAtOrDefault(item.Index)?.List is { } list)
        {
            if (list.Level > 0) _document!.ChangeListLevel([item.Index], -1);
            else _document!.SetList([item.Index], ListKind.None);
            StructureChanged();
            ShowParagraphs(item.Index);
            Status.Text = list.Level > 0 ? "Moved out one level." : "List ended.";
            return;
        }
        SplitAt(item, box);
        StructureChanged();
        ShowParagraphs(item.Index + 1);
        Status.Text = "New paragraph.";
    }

    // ---- Page layout ----

    /// <summary>Sizes the on-screen page and fills in the page setup choices from the document.</summary>
    private void RefreshPage()
    {
        if (_document is null) return;
        var page = _document.GetPage();
        PageBorder.MaxWidth = Math.Max(TwipsPerDip, page.Width) / (double)TwipsPerDip;
        PageBorder.Padding = new Thickness(
            Math.Max(0, page.Left) / (double)TwipsPerDip, Math.Max(0, page.Top) / (double)TwipsPerDip,
            Math.Max(0, page.Right) / (double)TwipsPerDip, Math.Max(0, page.Bottom) / (double)TwipsPerDip);
        _updatingPage = true;
        try
        {
            var shortSide = Math.Min(page.Width, page.Height);
            var longSide = Math.Max(page.Width, page.Height);
            PaperBox.SelectedIndex = Array.FindIndex(Papers, p => Math.Abs(p.Width - shortSide) <= PaperTolerance && Math.Abs(p.Height - longSide) <= PaperTolerance);
            OrientationBox.SelectedIndex = page.Landscape ? 1 : 0;
            MarginBox.SelectedIndex = Array.FindIndex(MarginSizes, m =>
                Math.Abs(m - page.Top) <= PaperTolerance && Math.Abs(m - page.Right) <= PaperTolerance &&
                Math.Abs(m - page.Bottom) <= PaperTolerance && Math.Abs(m - page.Left) <= PaperTolerance);
        }
        finally
        {
            _updatingPage = false;
        }
    }

    private void OnPageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingPage || _document is null) return;
        var current = _document.GetPage();
        var paper = PaperBox.SelectedIndex;
        var (width, height) = paper >= default(int) ? Papers[paper] : (Math.Min(current.Width, current.Height), Math.Max(current.Width, current.Height));
        var landscape = OrientationBox.SelectedIndex < default(int) ? current.Landscape : OrientationBox.SelectedIndex == 1;
        int? margin = MarginBox.SelectedIndex >= default(int) ? MarginSizes[MarginBox.SelectedIndex] : null;
        var next = new PageSetup(
            landscape ? height : width, landscape ? width : height,
            margin ?? current.Top, margin ?? current.Right, margin ?? current.Bottom, margin ?? current.Left);
        if (next == current) return;
        _document.SetPage(next);
        StructureChanged();
        RefreshPage();
        Status.Text = "Page layout changed.";
    }
}
