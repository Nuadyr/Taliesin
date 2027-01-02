using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Taliesin.Core;

namespace Taliesin.App;

// Text formatting, paragraph styles, lists and page layout.
public partial class MainWindow
{
    private const int TwipsPerDip = 15;
    private const int SizeStep = 2;
    // Offered in the size list, in points; any other size in range can be typed.
    private static readonly int[] SizeChoices = [8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];
    private const string CustomColour = "custom";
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
    private IReadOnlyList<ParagraphFormat> _formats = [];
    private readonly Dictionary<Button, string> _styleNames = [];

    /// <summary>
    /// The ranges to format: each paragraph the selection touches, from where it starts to where it ends, else the whole
    /// paragraph the caret is in. A selection that ends at the very start of a paragraph leaves that paragraph out.
    /// </summary>
    private List<(int Index, int Start, int End, bool Selected)> FormatTargets()
    {
        var start = Editor.Start;
        var end = Editor.End;
        if (Editor.HasSelection)
        {
            var last = end.Offset == 0 && end.Paragraph > start.Paragraph ? end.Paragraph - 1 : end.Paragraph;
            var targets = new List<(int Index, int Start, int End, bool Selected)>();
            for (var at = start.Paragraph; at <= last; at++)
                targets.Add((at, at == start.Paragraph ? start.Offset : 0, at == end.Paragraph ? end.Offset : Editor.LengthOf(at), true));
            return targets;
        }
        var index = Clamped(CurrentParagraph);
        return [(index, 0, Editor.LengthOf(index), false)];
    }

    /// <summary>
    /// What character formatting applies to, as in Word: the selection, or the word the caret is inside.
    /// Empty when there is neither, and the change then waits for what is typed next.
    /// </summary>
    private List<(int Index, int Start, int End, bool Selected)> CharacterTargets()
    {
        var targets = FormatTargets();
        if (targets[0].Selected) return targets.Where(t => t.End > t.Start).ToList();
        var index = targets[0].Index;
        return WordAt(Editor[index].Text, Editor.Caret.Offset) is { } word ? [(index, word.Start, word.End, false)] : [];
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
        // What the format bar shows for the font and colour waiting here; null when neither was chosen.
        public string? Font { get; set; }
        public string? Colour { get; set; }
        /// <summary>An exact size, which any <see cref="SizeDelta"/> then adds to.</summary>
        public int? HalfPoints { get; set; }
    }

    private PendingFormat? _pending;

    private PendingFormat NextTyped()
    {
        var caret = Editor.Caret;
        if (_pending is null || _pending.Index != caret.Paragraph || _pending.Caret != caret.Offset) _pending = new PendingFormat(caret.Paragraph, caret.Offset);
        // Back to the text, ready to type.
        Editor.Focus();
        return _pending;
    }

    /// <summary>Re-draws after a formatting change. The caret and selection stay as they were.</summary>
    private void AfterFormatting(List<(int Index, int Start, int End, bool Selected)> targets, string message)
    {
        StructureChanged();
        ShowParagraphs();
        Status.Text = message;
    }

    private static string Scope(List<(int Index, int Start, int End, bool Selected)> targets) => targets[0].Selected ? "the selection" : "the word";

    public void ToggleFormat(RunFormat kind)
    {
        if (_document is null) return;
        var targets = CharacterTargets();
        if (targets.Count == 0)
        {
            var next = NextTyped();
            // The opposite of what typing here would give now, which is what the button shows.
            var look = CharacterLook();
            var now = kind switch { RunFormat.Bold => look.Bold, RunFormat.Italic => look.Italic, _ => look.Underline };
            next.Toggles[kind] = !now;
            SyncCharacters();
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
            SyncCharacters();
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
        AfterFormatting(targets, $"Aligned {align switch { "both" => "justified", "center" => "centre", _ => align }}.");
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
        if (colour != CustomColour)
        {
            ApplyColour(colour);
            return;
        }
        // Back to what it showed, so that this can be chosen again, and on to the dialog once the list has closed.
        SyncCharacters();
        Dispatcher.UIThread.Post(() => _ = ChooseColour());
    }

    private async Task ChooseColour()
    {
        var picker = new ColourPicker(CharacterLook().Colour ?? string.Empty);
        picker.Submitted += (_, _) => Dialog.Accept();
        var accepted = false;
        Page.IsEnabled = false;
        try { accepted = await Dialog.PickAsync(Tone.Brand, "Custom colour", picker, picker.HexBox, "Use colour", "Cancel"); }
        finally { Page.IsEnabled = true; }
        Editor.Focus();
        if (accepted) ApplyColour(picker.Hex);
    }

    // ---- Font size ----

    private static string Points(int halfPoints) => (halfPoints / 2.0).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>Sets the size of the selection or the word, in half-points.</summary>
    public void ApplySize(int halfPoints) =>
        FormatCharacters("size", (index, start, end) => _document!.SetFontSize(index, start, end, halfPoints), $"{Points(halfPoints)} point text",
            next => (next.HalfPoints, next.SizeDelta) = (halfPoints, 0));

    /// <summary>The size box applies only on Enter or a choice from its list: applying as digits are typed would move the keyboard to the document.</summary>
    private void SetUpSizeBox()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        SizeListButton.Flyout = menu;
        foreach (var size in SizeChoices)
        {
            var item = new MenuItem { Header = size.ToString(CultureInfo.InvariantCulture) };
            item.Click += (_, _) =>
            {
                ApplySize(size * 2);
                // After the list has closed and handed the keyboard back to its button.
                Dispatcher.UIThread.Post(() => Editor.Focus());
            };
            menu.Items.Add(item);
        }
        SizeBox.GotFocus += (_, _) => Dispatcher.UIThread.Post(SizeBox.SelectAll);
        // Leaving without Enter puts the size in use back.
        SizeBox.LostFocus += (_, _) => SyncCharacters();
        SizeBox.KeyDown += OnSizeKeyDown;
    }

    private void OnSizeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            SyncCharacters();
            Editor.Focus();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var typed = SizeBox.Text?.Trim().Replace(',', '.');
            if (double.TryParse(typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var points)
                && points * 2 >= DocxPackage.SmallestHalfPoints && points * 2 <= DocxPackage.LargestHalfPoints)
            {
                ApplySize((int)Math.Round(points * 2, MidpointRounding.AwayFromZero));
                Editor.Focus();
                return;
            }
            Status.Text = $"Type a size from {Points(DocxPackage.SmallestHalfPoints)} to {Points(DocxPackage.LargestHalfPoints)} points.";
            SizeBox.SelectAll();
        }
    }

    private void ApplyNamedStyle(string name)
    {
        if (_document?.AvailableStyles().FirstOrDefault(s => s.Name == name) is { } style) ApplyStyle(style.Id);
    }

    /// <summary>Gives the paragraph (or every paragraph the selection touches) a style. <paramref name="id"/> is one of the ids the style drop-down holds.</summary>
    public void ApplyStyle(string id)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        var name = _document.AvailableStyles().FirstOrDefault(s => s.Id == id)?.Name ?? id;
        foreach (var t in targets)
        {
            if (_document.SetParagraphStyle(t.Index, id)) continue;
            Status.Text = $"This document can't take the {name} style.";
            SyncBar(CurrentParagraph);
            return;
        }
        AfterFormatting(targets, $"{name} style for {(targets.Count > 1 ? "the selected paragraphs" : "the paragraph")}.");
    }

    /// <summary>Sets the font of the selection or the word. A null name goes back to the font the paragraph's style gives.</summary>
    public void ApplyFont(string? name) =>
        FormatCharacters("font", (index, start, end) => _document!.SetFont(index, start, end, name), name ?? "Default font",
            next => next.Font = name ?? string.Empty);

    /// <summary>Sets the text colour of the selection, word or whole document: six hex digits, or "auto".</summary>
    public void ApplyColour(string colour) =>
        FormatCharacters("colour", (index, start, end) => _document!.SetColour(index, start, end, colour),
            $"{Colours.FirstOrDefault(c => c.Hex == colour).Name ?? $"#{colour}"} text", next => next.Colour = colour);

    private void FormatCharacters(string kind, Action<int, int, int> apply, string done, Action<PendingFormat>? waiting = null)
    {
        if (_document is null) return;
        var targets = CharacterTargets();
        if (targets.Count > 0)
        {
            foreach (var t in targets) apply(t.Index, t.Start, t.End);
            AfterFormatting(targets, $"{done} for {Scope(targets)}.");
        }
        else if (Editor.HasSelection)
        {
            Status.Text = "There is no text to format here.";
            SyncBar(CurrentParagraph);
        }
        else
        {
            var next = NextTyped();
            next.Changes[kind] = apply;
            waiting?.Invoke(next);
            SyncCharacters();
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

    private static readonly (string Name, string Value, string Hex)[] Highlights =
    [
        ("No highlight", "", AutoColour), ("Yellow", "yellow", "FFFF00"), ("Green", "green", "00FF00"), ("Cyan", "cyan", "00FFFF"),
        ("Magenta", "magenta", "FF00FF"), ("Red", "red", "FF0000"), ("Grey", "lightGray", "D3D3D3")
    ];

    private static ComboBoxItem ColourItem(string name, string hex) => SwatchItem(name, hex, hex);

    /// <summary>A drop-down item with a swatch beside its name. <paramref name="tag"/> is what choosing it applies; <paramref name="hex"/> is the swatch colour, or automatic for none.</summary>
    private static ComboBoxItem SwatchItem(string name, string tag, string hex)
    {
        var swatch = new Border
        {
            Width = SwatchSize, Height = SwatchSize, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
            Background = hex == AutoColour ? Brushes.Transparent : new SolidColorBrush(Color.Parse($"#{hex}"))
        };
        var item = new ComboBoxItem
        {
            Tag = tag,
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
            Text = name, HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = name.StartsWith(HeadingPrefix, StringComparison.Ordinal) || name == "Title" ? FontWeight.Bold : FontWeight.Normal
        };
        caption.Bind(TextBlock.FontSizeProperty, caption.GetResourceObservable("RibbonCaption"));
        var button = new Button { Tag = id, Content = caption };
        button.Classes.Add("ribbon");
        button.Classes.Add("style");
        button.Click += (_, _) => ApplyStyle(id);
        var shortcut = _styleCommands.TryGetValue(name, out var command) ? AppCommand.Describe(command.Gestures[0]) : null;
        ToolTip.SetTip(button, shortcut is null ? name : $"{name} ({shortcut})");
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
            foreach (var (label, value, hex) in Highlights) HighlightBox.Items.Add(SwatchItem(label, value, hex));
            CharacterStyleBox.Items.Clear();
            CharacterStyleBox.Items.Add(new ComboBoxItem { Content = "No text style", Tag = "" });
            foreach (var style in _document.AvailableCharacterStyles()) CharacterStyleBox.Items.Add(new ComboBoxItem { Content = style.Name, Tag = style.Id });
            FontBox.Items.Clear();
            FontBox.Items.Add(new ComboBoxItem { Content = "Default font", Tag = string.Empty });
            var fonts = InstalledFonts.Value.Append(DocxPackage.DefaultFont).Concat(_document.FontsInUse()).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase);
            foreach (var font in fonts) FontBox.Items.Add(new ComboBoxItem { Content = font, Tag = font });
            if (ColourBox.Items.Count == default)
            {
                foreach (var (name, hex) in Colours) ColourBox.Items.Add(ColourItem(name, hex));
                ColourBox.Items.Add(SwatchItem("Custom colour…", CustomColour, AutoColour));
            }
        }
        finally
        {
            _syncingBar = false;
        }
    }

    /// <summary>Shows a paragraph's style and alignment, and the formatting of the text at the caret or selected.</summary>
    private void SyncBar(int index)
    {
        if (_formats.Count == default) return;
        var format = _formats[Math.Clamp(index, default, _formats.Count - 1)];
        MarkStyle(format.StyleId);
        MarkAlignment(format.Align);
        SyncCharacters();
    }

    /// <summary>
    /// The formatting of some text. Font, colour or size is null when the text mixes them; bold, italic and underline
    /// are true only when all of it has them.
    /// </summary>
    private readonly record struct Look(string? Font, string? Colour, int? HalfPoints, bool Bold, bool Italic, bool Underline);

    /// <summary>Fills the font, size and colour boxes and marks bold, italic and underline. A box the selection mixes is left empty.</summary>
    private void SyncCharacters()
    {
        if (_formats.Count == default || Editor.Count == default) return;
        var look = CharacterLook();
        _syncingBar = true;
        try
        {
            FontBox.SelectedItem = Pick(FontBox, look.Font);
            SizeBox.Text = look.HalfPoints is { } half ? Points(half) : string.Empty;
            BoldButton.IsChecked = look.Bold;
            ItalicButton.IsChecked = look.Italic;
            UnderlineButton.IsChecked = look.Underline;
            ColourBox.SelectedItem = Pick(ColourBox, look.Colour);
            // The bar under the "A" shows the colour in use; automatic or mixed follows the theme.
            if (Color.TryParse($"#{look.Colour}", out var used)) ColourBar.Background = new SolidColorBrush(used);
            else ColourBar.Bind(Border.BackgroundProperty, ColourBar.GetResourceObservable("OnSurface"));
        }
        finally
        {
            _syncingBar = false;
        }
    }

    /// <summary>
    /// The formatting of the selected text, or with no selection that of the character before the caret, changed by
    /// whatever is waiting for typed text.
    /// </summary>
    private Look CharacterLook()
    {
        var caret = Editor.Caret;
        // The editor's own spans, which are kept up to date as text is typed.
        var spans = Editor.HasSelection
            ? FormatTargets().SelectMany(t => Editor[t.Index].Spans.Where(s => s.Start < t.End && s.Start + s.Length > t.Start)).ToList()
            : Editor[caret.Paragraph].Spans.Where(s => s.Start < Math.Max(1, caret.Offset)).TakeLast(1).ToList();
        // With no text to read, the paragraph says what typing there would give.
        var paragraph = _formats[Math.Clamp(caret.Paragraph, default, _formats.Count - 1)];
        var look = spans.Count > default(int)
            ? new Look(Shared(spans.Select(s => s.Font)), Shared(spans.Select(s => s.Colour)),
                Shared(spans.Select(s => s.HalfPoints ?? DocxPackage.DefaultHalfPoints)),
                spans.All(s => s.Bold), spans.All(s => s.Italic), spans.All(s => s.Underline))
            : new Look(paragraph.Font, paragraph.Colour, paragraph.HalfPoints ?? DocxPackage.DefaultHalfPoints,
                paragraph.Bold, paragraph.Italic, paragraph.Underline);
        if (_pending is not { } next || Editor.HasSelection || next.Index != caret.Paragraph || next.Caret != caret.Offset) return look;

        bool On(RunFormat kind, bool now) => next.Toggles.TryGetValue(kind, out var chosen) ? chosen : now;
        var size = (next.HalfPoints ?? look.HalfPoints ?? DocxPackage.DefaultHalfPoints) + next.SizeDelta;
        return new Look(next.Font ?? look.Font, next.Colour ?? look.Colour,
            Math.Clamp(size, DocxPackage.SmallestHalfPoints, DocxPackage.LargestHalfPoints),
            On(RunFormat.Bold, look.Bold), On(RunFormat.Italic, look.Italic), On(RunFormat.Underline, look.Underline));
    }

    private static string? Shared(IEnumerable<string> values) => values.Distinct().Take(2).ToList() is [var only] ? only : null;

    private static int? Shared(IEnumerable<int> values) => values.Distinct().Take(2).ToList() is [var only] ? only : null;

    /// <summary>Highlights the paragraph's alignment button, and says so to screen readers.</summary>
    private void MarkAlignment(string align)
    {
        var active = align switch { "center" => CenterButton, "right" => RightButton, "both" => JustifyButton, _ => LeftButton };
        foreach (var (button, name) in new[] { (LeftButton, "Align left"), (CenterButton, "Centre"), (RightButton, "Align right"), (JustifyButton, "Justify") })
        {
            var current = button == active;
            button.Classes.Set("current", current);
            AutomationProperties.SetName(button, current ? $"{name}, current" : name);
        }
    }

    private static ComboBoxItem? Pick(ComboBox box, string? tag) =>
        tag is null ? null : box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));

    // ---- Lists ----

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

    // ---- Page layout ----

    /// <summary>Sizes the on-screen page and fills in the page setup choices from the document.</summary>
    private void RefreshPage()
    {
        if (_document is null) return;
        var page = _document.GetPage();
        PageBorder.MaxWidth = Math.Max(TwipsPerDip, page.Width) / (double)TwipsPerDip;
        Editor.SetPage(
            new Size(PageBorder.MaxWidth, Math.Max(TwipsPerDip, page.Height) / (double)TwipsPerDip),
            new Thickness(
                Math.Max(0, page.Left) / (double)TwipsPerDip, Math.Max(0, page.Top) / (double)TwipsPerDip,
                Math.Max(0, page.Right) / (double)TwipsPerDip, Math.Max(0, page.Bottom) / (double)TwipsPerDip));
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
