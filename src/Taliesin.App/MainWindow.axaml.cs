using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Taliesin.Core;

namespace Taliesin.App;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType Docx = new("Word document") { Patterns = ["*.docx"] };
    private const int NoParagraph = -1;
    private DocxPackage? _document;
    private const string UnsavedMark = "• ";
    private string? _path;
    private bool _closeConfirmed;
    private EditHistory? _history;
    private int _lastTyped = NoParagraph;
    private int _current;
    private bool _allSelected;

    public bool HasEdits => _document?.IsDirty == true;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnPreviewTextInput, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, new EventHandler<RoutedEventArgs>(OnAnyGotFocus), RoutingStrategies.Bubble);
    }

    private void OnAnyGotFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: ParagraphItem item }) return;
        _current = item.Index;
        SyncBar(item.Index);
    }

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        RememberSelection();
        if (_allSelected) SelectDocument(false);
    }

    private List<TextBox> Boxes() => Paragraphs.GetVisualDescendants().OfType<TextBox>().ToList();

    public void LoadDocument(string path)
    {
        var document = DocxPackage.Load(path);
        _document = document;
        _history = new EditHistory(document);
        _path = path;
        _lastTyped = NoParagraph;
        _current = default;
        BuildFormatBar();
        ShowParagraphs();
        FormatBar.IsEnabled = true;
        FindButton.IsEnabled = true;
        AddParagraphButton.IsEnabled = true;
        DeleteParagraphButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
        SaveAsButton.IsEnabled = true;
        UpdateTitle();
        Status.Text = $"Opened {Path.GetFileName(path)}.";
    }

    private void ShowParagraphs(int? focusIndex = null, int caret = default)
    {
        if (_document is null) return;
        var document = _document;
        _allSelected = false;
        _rememberedAll = false;
        _remembered = null;
        RefreshPage();
        var formats = document.Formats();
        _formats = formats;
        Paragraphs.ItemsSource = document.Paragraphs().Select((text, index) => new ParagraphItem(document, index, text, OnTextEdited, formats[index])).ToList();
        Paragraphs.UpdateLayout();
        ApplyLooks();
        if (focusIndex is not { } target)
        {
            SyncBar(_current);
            return;
        }
        var box = Boxes().ElementAtOrDefault(target);
        if (box is null) return;
        _current = target;
        box.Focus();
        box.CaretIndex = caret;
        box.BringIntoView();
    }

    private void OnTextEdited(int index)
    {
        _history?.Record(coalesce: index == _lastTyped);
        _lastTyped = index;
        UpdateTitle();
    }

    private void StructureChanged()
    {
        _history?.Record(coalesce: false);
        _lastTyped = NoParagraph;
        UpdateTitle();
    }

    private void Step(bool undo, TextBox? source)
    {
        if (_history is null) return;
        var index = (source?.DataContext as ParagraphItem)?.Index ?? default;
        var caret = source?.CaretIndex ?? default;
        _lastTyped = NoParagraph;
        var moved = undo ? _history.Undo() : _history.Redo();
        if (!moved)
        {
            Status.Text = undo ? "Nothing to undo." : "Nothing to redo.";
            return;
        }
        var last = Math.Max(default(int), _document!.Paragraphs().Count - 1);
        ShowParagraphs(Math.Clamp(index, default(int), last), caret);
        Status.Text = undo ? "Undone." : "Redone.";
        UpdateTitle();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_document is null || Dialog.IsVisible) return;
        RememberSelection();
        var box = e.Source as TextBox;
        var inDocument = box?.DataContext is ParagraphItem;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (box is not null && !inDocument)
        {
            if (e.Key == Key.Escape) { e.Handled = true; OnCloseFind(null, e); }
            else if (e.Key == Key.Enter && box == FindBox) { e.Handled = true; FindNext(shift); }
            else if (e.Key == Key.Enter && box == ReplaceBox) { e.Handled = true; ReplaceCurrent(); }
            else if (ctrl && e.Key == Key.F) { e.Handled = true; OpenFind(false, null); }
            else if (ctrl && e.Key == Key.H) { e.Handled = true; OpenFind(true, null); }
            return;
        }

        if (ctrl && (e.Key == Key.Z || e.Key == Key.Y))
        {
            e.Handled = true;
            Step(undo: e.Key == Key.Z && !shift, box);
            return;
        }
        if (ctrl && (e.Key == Key.F || e.Key == Key.H))
        {
            e.Handled = true;
            OpenFind(e.Key == Key.H, box);
            return;
        }
        if (e.Key == Key.F3)
        {
            e.Handled = true;
            FindNext(shift);
            return;
        }
        if (e.Key == Key.Escape && FindBar.IsVisible)
        {
            e.Handled = true;
            OnCloseFind(null, e);
            return;
        }
        if (!inDocument) return;

        if ((ctrl && FormatKey(e.Key, shift)) || ListKey(e))
        {
            e.Handled = true;
            return;
        }

        if (_allSelected)
        {
            if (ctrl && e.Key == Key.A) { e.Handled = true; return; }
            if (ctrl && e.Key == Key.C) { e.Handled = true; _ = Run("Couldn't copy", "Try again.", CopyAll); return; }
            if (ctrl && e.Key == Key.X) { e.Handled = true; _ = Run("Couldn't cut", "Try again.", CutAll); return; }
            if (ctrl && e.Key == Key.V) { e.Handled = true; _ = Run("Couldn't paste", "Try again.", () => PasteAsync(box)); return; }
            if (e.Key == Key.Back || e.Key == Key.Delete) { e.Handled = true; ReplaceDocument(string.Empty); return; }
            if (!IsModifier(e.Key)) SelectDocument(false);
        }

        var item = (ParagraphItem)box!.DataContext!;
        var length = box.Text?.Length ?? default;
        var noSelection = box.SelectionStart == box.SelectionEnd;
        if (ctrl && e.Key == Key.A && (noSelection ? length == default : Math.Abs(box.SelectionEnd - box.SelectionStart) == length)
            && _document.Paragraphs().Count > 1)
        {
            e.Handled = true;
            SelectDocument(true);
        }
        else if (ctrl && e.Key == Key.V)
        {
            e.Handled = true;
            _ = Run("Couldn't paste", "Try again.", () => PasteAsync(box));
        }
        else if (ctrl && e.Key == Key.Enter)
        {
            e.Handled = true;
            AddParagraphAfter(item.Index);
        }
        else if (ctrl && shift && e.Key == Key.Delete)
        {
            e.Handled = true;
            DeleteParagraph(item.Index);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SplitAtCaret(item, box);
        }
        else if (e.Key == Key.Back && box.CaretIndex == default && noSelection && item.Index > default(int))
        {
            e.Handled = true;
            if (_document.MergeWithPrevious(item.Index) is { } joinAt)
            {
                StructureChanged();
                ShowParagraphs(item.Index - 1, joinAt);
                Status.Text = "Paragraphs joined.";
            }
            else Status.Text = "Can't join these paragraphs. Something other than plain text is in the way.";
        }
        else if (e.Key == Key.Delete && !ctrl && box.CaretIndex == length && noSelection && item.Index + 1 < _document.Paragraphs().Count)
        {
            e.Handled = true;
            if (_document.MergeWithPrevious(item.Index + 1) is { } joinAt)
            {
                StructureChanged();
                ShowParagraphs(item.Index, joinAt);
                Status.Text = "Paragraphs joined.";
            }
            else Status.Text = "Can't join these paragraphs. Something other than plain text is in the way.";
        }
    }

    private void OnPreviewTextInput(object? sender, TextInputEventArgs e)
    {
        if (!_allSelected || _document is null || string.IsNullOrEmpty(e.Text)) return;
        if (e.Source is not TextBox { DataContext: ParagraphItem }) return;
        e.Handled = true;
        ReplaceDocument(e.Text);
    }

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    // ---- Whole-document selection, clipboard ----

    /// <summary>Selects or deselects every paragraph. While selected, copy, cut, paste, Delete and typing act on the whole document.</summary>
    public void SelectDocument(bool selected)
    {
        _allSelected = selected;
        Paragraphs.UpdateLayout();
        foreach (var box in Boxes()) box.Classes.Set("docselected", selected);
        if (selected) Status.Text = "Whole document selected. Copy it, or press Delete to clear it.";
    }

    private string AllText() => string.Join("\n", _document!.Paragraphs());

    private async Task CopyAll()
    {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(AllText());
        Status.Text = "Copied the whole document.";
    }

    private async Task CutAll()
    {
        await CopyAll();
        ReplaceDocument(string.Empty);
    }

    /// <summary>Clears the text of the whole document (paragraphs that can be removed are), then puts <paramref name="text"/> in.</summary>
    public void ReplaceDocument(string text)
    {
        if (_document is null) return;
        _document.DeleteParagraphs(0, _document.Paragraphs().Count - 1);
        var paragraph = 0;
        var offset = 0;
        if (text.Length > default(int)) (paragraph, offset) = _document.InsertText(0, 0, 0, text);
        StructureChanged();
        ShowParagraphs(paragraph, offset);
        Status.Text = text.Length == default ? "Document cleared." : "Document replaced.";
    }

    private async Task PasteAsync(TextBox? box)
    {
        var text = Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
        if (!string.IsNullOrEmpty(text)) PasteText(box, text);
    }

    /// <summary>Pastes text over the selection. Line breaks in it become new paragraphs.</summary>
    public void PasteText(TextBox? box, string text)
    {
        if (_document is null) return;
        if (_allSelected)
        {
            ReplaceDocument(text);
            return;
        }
        if (box?.DataContext is not ParagraphItem item) return;
        var start = Math.Min(box.SelectionStart, box.SelectionEnd);
        var selected = Math.Abs(box.SelectionEnd - box.SelectionStart);
        if (selected == default) start = box.CaretIndex;
        var (paragraph, offset) = _document.InsertText(item.Index, start, selected, text);
        StructureChanged();
        ShowParagraphs(paragraph, offset);
        Status.Text = paragraph > item.Index ? "Pasted. New paragraphs added." : "Pasted.";
    }

    // ---- Adding and deleting paragraphs ----

    private void OnAddParagraph(object? sender, RoutedEventArgs e) => AddParagraphAfter(_current);

    private void OnDeleteParagraph(object? sender, RoutedEventArgs e) => DeleteParagraph(_current);

    private int Clamped(int index) => Math.Clamp(index, default, Math.Max(default, _document!.Paragraphs().Count - 1));

    public void AddParagraphAfter(int index)
    {
        if (_document is null) return;
        index = Clamped(index);
        _document.SplitParagraph(index, int.MaxValue);
        _document.ApplyNextStyle(index + 1);
        StructureChanged();
        ShowParagraphs(index + 1);
        Status.Text = "Paragraph added.";
    }

    public void DeleteParagraph(int index)
    {
        if (_document is null) return;
        index = Clamped(index);
        if (!_document.DeleteParagraph(index))
        {
            Status.Text = "Can't delete this paragraph. Something other than plain text is in the way.";
            return;
        }
        StructureChanged();
        ShowParagraphs(Clamped(index));
        Status.Text = "Paragraph deleted.";
    }

    // ---- Find and replace ----

    private bool MatchCaseOn => MatchCase.IsChecked == true;

    private void OpenFind(bool replace, TextBox? source)
    {
        if (source?.DataContext is ParagraphItem && source.SelectionStart != source.SelectionEnd && source.Text is { } text)
        {
            var start = Math.Min(source.SelectionStart, source.SelectionEnd);
            var picked = text.Substring(start, Math.Abs(source.SelectionEnd - source.SelectionStart));
            if (!picked.Contains('\n') && !picked.Contains('\t')) FindBox.Text = picked;
        }
        FindBar.IsVisible = true;
        var target = replace ? ReplaceBox : FindBox;
        target.Focus();
        target.SelectAll();
    }

    private void OnFindButton(object? sender, RoutedEventArgs e) => OpenFind(false, Boxes().ElementAtOrDefault(_current));

    private void OnCloseFind(object? sender, RoutedEventArgs e)
    {
        FindBar.IsVisible = false;
        Boxes().ElementAtOrDefault(_current)?.Focus();
    }

    private void OnFindNext(object? sender, RoutedEventArgs e) => FindNext(false);

    private void OnFindPrevious(object? sender, RoutedEventArgs e) => FindNext(true);

    private void OnReplace(object? sender, RoutedEventArgs e) => ReplaceCurrent();

    private void OnReplaceAll(object? sender, RoutedEventArgs e) => ReplaceAllMatches();

    /// <summary>Selects the next (or previous) match in the document, wrapping round.</summary>
    public bool FindNext(bool backwards)
    {
        if (_document is null) return false;
        if (FindBox.Text is not { Length: > 0 } needle)
        {
            Status.Text = "Type something to find.";
            return false;
        }
        var box = Boxes().ElementAtOrDefault(_current);
        var offset = default(int);
        if (box is not null)
        {
            var hasSelection = box.SelectionStart != box.SelectionEnd;
            offset = !hasSelection ? box.CaretIndex : backwards ? Math.Min(box.SelectionStart, box.SelectionEnd) : Math.Max(box.SelectionStart, box.SelectionEnd);
        }
        if (_document.Find(needle, MatchCaseOn, _current, offset, backwards) is not { } hit)
        {
            Status.Text = $"Nothing found for \"{needle}\".";
            return false;
        }
        var target = Boxes().ElementAtOrDefault(hit.Paragraph);
        if (target is null) return false;
        _current = hit.Paragraph;
        target.Focus();
        target.Select(hit.Start, hit.Start + needle.Length);
        target.BringIntoView();
        var total = _document.CountMatches(needle, MatchCaseOn);
        Status.Text = total == 1 ? "1 match." : $"{total} matches.";
        return true;
    }

    /// <summary>Replaces the selected match, then moves on to the next. If nothing is selected it just finds the first match.</summary>
    public void ReplaceCurrent()
    {
        if (_document is null || FindBox.Text is not { Length: > 0 } needle) return;
        var box = Boxes().ElementAtOrDefault(_current);
        if (box?.Text is { } text && box.SelectionStart != box.SelectionEnd)
        {
            var start = Math.Min(box.SelectionStart, box.SelectionEnd);
            var length = Math.Abs(box.SelectionEnd - box.SelectionStart);
            var comparison = MatchCaseOn ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (length == needle.Length && string.Equals(text.Substring(start, length), needle, comparison))
            {
                var replacement = ReplaceBox.Text ?? string.Empty;
                _document.ReplaceText(_current, start, length, replacement);
                StructureChanged();
                ShowParagraphs(_current, start + replacement.Length);
                if (!FindNext(false)) Status.Text = "Replaced. No more matches.";
                return;
            }
        }
        FindNext(false);
    }

    public int ReplaceAllMatches()
    {
        if (_document is null || FindBox.Text is not { Length: > 0 } needle) return default;
        var count = _document.ReplaceAll(needle, ReplaceBox.Text ?? string.Empty, MatchCaseOn);
        if (count == default)
        {
            Status.Text = $"Nothing found for \"{needle}\".";
            return default;
        }
        StructureChanged();
        ShowParagraphs();
        Status.Text = count == 1 ? "Replaced 1 match." : $"Replaced {count} matches.";
        return count;
    }

    private void UpdateTitle()
    {
        var name = _path is null ? string.Empty : $"{Path.GetFileName(_path)} – ";
        Title = $"{(HasEdits ? UnsavedMark : string.Empty)}{name}{(string)this.FindResource("AppName")!}";
    }

    private async void OnOpen(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't open this file", "Choose a .docx file that isn't password protected.", async () =>
        {
            if (!await ConfirmDiscard()) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [Docx] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            LoadDocument(path);
        });

    private async void OnSaveInPlace(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't save", "Check you can write to this folder.", SaveInPlace);

    private async void OnSaveAs(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't save", "Try another folder.", SaveAs);

    public async Task SaveInPlace()
    {
        if (_path is null) await SaveAs();
        else await Write(_path);
    }

    private async Task SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { DefaultExtension = "docx", FileTypeChoices = [Docx] });
        if (file?.TryGetLocalPath() is { } path) await Write(path);
    }

    private async Task Write(string path)
    {
        if (_document is null) return;
        _document.Save(path);
        var changed = _document.Differences(DocxPackage.Load(path));
        var expected = _document.PendingParts();
        if (changed.All(name => expected.Contains(name)))
        {
            _document.Commit();
            _history?.MarkSaved();
            _lastTyped = NoParagraph;
            _path = path;
            UpdateTitle();
            Status.Text = $"Saved {Path.GetFileName(path)}.";
            return;
        }
        await ShowDialog(Tone.Danger, "Saved file differs", $"These parts changed unexpectedly: {string.Join(", ", changed)}.", "Close");
    }

    private async Task<bool> ConfirmDiscard()
    {
        if (!HasEdits) return true;
        var previous = FocusManager?.GetFocusedElement();
        Page.IsEnabled = false;
        try { return await Dialog.AskAsync(Tone.Brand, "Discard changes?", "Your edits to this document haven't been saved.", "Keep editing", "Discard"); }
        finally
        {
            Page.IsEnabled = true;
            previous?.Focus();
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || !HasEdits) return;
        e.Cancel = true;
        if (!await ConfirmDiscard()) return;
        _closeConfirmed = true;
        Close();
    }

    private async void OnAbout(object? sender, RoutedEventArgs e) =>
        await ShowDialog(Tone.Brand, "Taliesin", "A word processor for Linux desktop.", "Close");

    private async Task ShowDialog(Tone tone, string title, string body, string action)
    {
        var previous = FocusManager?.GetFocusedElement();
        Page.IsEnabled = false;
        try { await Dialog.ShowAsync(tone, title, body, action); }
        finally
        {
            Page.IsEnabled = true;
            previous?.Focus();
        }
    }

    private async Task Run(string title, string advice, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            await ShowDialog(Tone.Danger, title, advice, "Close");
        }
    }
}
