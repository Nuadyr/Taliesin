using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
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
    private readonly VersionStore _versions;
    private readonly RecoveryStore _recovery;
    private readonly bool _offerRecovery;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(AutosaveSeconds) };
    private string _recoveryId = RecoveryStore.NewId();

    private const int AutosaveSeconds = 30;
    private const string UntitledName = "Untitled";

    public bool HasEdits => _document?.IsDirty == true;

    public MainWindow() : this(new VersionStore(AppData.Versions()), new RecoveryStore(AppData.Recovery()), offerRecovery: true)
    {
    }

    /// <summary>For tests: keeps history and recovery copies in the given stores, and doesn't offer to recover earlier work.</summary>
    public MainWindow(VersionStore versions, RecoveryStore recovery, bool offerRecovery)
    {
        _versions = versions;
        _recovery = recovery;
        _offerRecovery = offerRecovery;
        InitializeComponent();
        _autosave.Tick += (_, _) => Autosave();
        _autosave.Start();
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
        if (HistoryPanel.IsVisible) return;
        RememberSelection();
        if (_allSelected) SelectDocument(false);
    }

    private List<TextBox> Boxes() => Paragraphs.GetVisualDescendants().OfType<TextBox>().ToList();

    public void LoadDocument(string path)
    {
        var document = DocxPackage.Load(path);
        Attach(document, path, unsaved: false, $"Opened {Path.GetFileName(path)}.");
        // Keep the file as first opened, so there is always a version to go back to.
        Record("keep the original", () =>
        {
            if (!_versions.HasHistory(path)) _versions.Add(path, File.ReadAllBytes(path), kind: VersionKind.Original);
        });
    }

    /// <summary>Starts an empty document of the usual paper size for the user's country. It is saved with Save, which asks for a name.</summary>
    public void NewDocument()
    {
        var letter = DocxPackage.UsesLetterPaper(RegionInfo.CurrentRegion.TwoLetterISORegionName);
        Attach(DocxPackage.CreateBlank(letter), null, unsaved: false, "New document. Start typing; Save asks for a name.");
        Boxes().FirstOrDefault()?.Focus();
    }

    /// <summary>Makes a package the open document. <paramref name="unsaved"/> is for one that doesn't match any file on disk (recovered or restored work).</summary>
    private void Attach(DocxPackage document, string? path, bool unsaved, string status)
    {
        DeleteRecoveryCopy();
        _recoveryId = RecoveryStore.NewId();
        if (unsaved) document.MarkDirty();
        _document = document;
        _history = new EditHistory(document, startsSaved: !unsaved);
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
        HistoryButton.IsEnabled = true;
        UpdateTitle();
        Status.Text = status;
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
        if (_document is null || Dialog.IsVisible || HistoryPanel.IsVisible) return;
        RememberSelection();
        var box = e.Source as TextBox;
        var inDocument = box?.DataContext is ParagraphItem;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && shift && e.Key == Key.H)
        {
            e.Handled = true;
            _ = Run("Couldn't open version history", "Try again.", OpenHistory);
            return;
        }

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
        var name = _document is null ? string.Empty : $"{(_path is null ? UntitledName : Path.GetFileName(_path))} – ";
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
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            DefaultExtension = "docx",
            FileTypeChoices = [Docx],
            SuggestedFileName = _path is null ? UntitledName : Path.GetFileName(_path)
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        await Write(Path.HasExtension(path) ? path : path + ".docx");
    }

    private async Task Write(string path)
    {
        if (_document is null) return;
        var check = await SaveChecked(path);
        if (check is null) return;
        var changed = _document.Differences(DocxPackage.Load(path));
        var expected = _document.PendingParts();
        if (changed.All(name => expected.Contains(name)))
        {
            var previous = _path;
            _document.Commit();
            _history?.MarkSaved();
            _lastTyped = NoParagraph;
            _path = path;
            DeleteRecoveryCopy();
            UpdateTitle();
            Status.Text = $"Saved {Path.GetFileName(path)}. {(check.Outcome == ValidationOutcome.Valid ? "Checked with Python: the file is sound." : $"Not checked: {check.Detail}")}";
            // A history that can't be kept never stops a save.
            Record("keep a version", () =>
            {
                if (previous is not null) _versions.CopyHistory(previous, path);
                _versions.Add(path, File.ReadAllBytes(path));
            });
            return;
        }
        await ShowDialog(Tone.Danger, "Saved file differs", $"These parts changed unexpectedly: {string.Join(", ", changed)}.", "Close");
    }

    private const int SaveAttempts = 3;
    private const int RetryDelayMilliseconds = 250;

    /// <summary>
    /// Writes the document next to <paramref name="path"/>, checks it with Python, and only then moves it into place, so a file that
    /// fails its check never replaces a good one. A failed check is retried (the file is written and checked again) up to three times.
    /// Returns the check's result, or null when the save was stopped. The window is locked meanwhile so nothing is typed mid-save.
    /// </summary>
    private async Task<ValidationResult?> SaveChecked(string path)
    {
        var staging = $"{path}.{Guid.NewGuid():N}.tmp";
        var previous = FocusManager?.GetFocusedElement();
        var wasEnabled = Page.IsEnabled;
        Page.IsEnabled = false;
        try
        {
            var result = new ValidationResult(ValidationOutcome.Unavailable, string.Empty);
            for (var attempt = 1; attempt <= SaveAttempts; attempt++)
            {
                _document!.Save(staging);
                Status.Text = attempt == 1 ? "Saving and checking…" : $"Checking failed; trying again ({attempt} of {SaveAttempts})…";
                result = await SaveValidator.ValidateAsync(staging);
                if (result.Outcome != ValidationOutcome.Invalid) break;
                if (attempt < SaveAttempts) await Task.Delay(RetryDelayMilliseconds * attempt);
            }
            if (result.Outcome == ValidationOutcome.Invalid)
            {
                Status.Text = "Not saved. The file failed its check.";
                await ShowDialog(Tone.Danger, "Save stopped",
                    $"The file failed its check {SaveAttempts} times, so your existing file was left as it was and your edits are still open. {result.Detail}", "Close");
                return null;
            }
            File.Move(staging, path, overwrite: true);
            return result;
        }
        finally
        {
            File.Delete(staging);
            Page.IsEnabled = wasEnabled;
            previous?.Focus();
        }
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

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _autosave.Stop();
        DeleteRecoveryCopy();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_offerRecovery) await Run("Couldn't recover earlier work", "Your earlier work is still kept; try again next time you start.", OfferRecovery);
    }

    // ---- New documents ----

    private async void OnNew(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't start a new document", "Try again.", async () =>
        {
            if (!await ConfirmDiscard()) return;
            NewDocument();
        });

    // ---- Version history ----

    private async void OnHistory(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't open version history", "Try again.", OpenHistory);

    private async Task OpenHistory()
    {
        if (_document is null) return;
        if (_path is null)
        {
            Status.Text = "Save this document first. Versions are kept from its first save.";
            return;
        }
        var path = _path;
        var previous = FocusManager?.GetFocusedElement();
        Page.IsEnabled = false;
        try
        {
            await HistoryPanel.OpenAsync(new HistoryHost(
                Path.GetFileName(path),
                () => _versions.List(path),
                id => _versions.Read(path, id),
                () => _document!.Paragraphs(),
                name => SaveNamedVersion(path, name),
                RestoreVersion,
                (id, label) => _versions.Rename(path, id, label),
                id => _versions.Delete(path, id)));
        }
        finally
        {
            Page.IsEnabled = true;
            previous?.Focus();
        }
    }

    /// <summary>Saves the document, then gives the version that save made a name.</summary>
    private async Task SaveNamedVersion(string path, string name)
    {
        await SaveInPlace();
        // Stop if the save was cancelled or failed, so the name never lands on an older version.
        if (HasEdits || _path != path) return;
        _versions.Add(path, File.ReadAllBytes(path), name);
        Status.Text = $"Saved {Path.GetFileName(path)} as \"{name}\".";
    }

    /// <summary>
    /// Puts a stored version in the editor. Unsaved edits are kept as a version first, and the restored text is left unsaved
    /// so the file only changes when you save.
    /// </summary>
    private Task RestoreVersion(DocumentVersion version)
    {
        if (_document is null || _path is null) return Task.CompletedTask;
        var restored = DocxPackage.Load(_versions.Read(_path, version.Id));
        if (HasEdits) _versions.Add(_path, _document.ToBytes(), kind: VersionKind.BeforeRestore);
        Attach(restored, _path, unsaved: true,
            $"Restored the version from {version.SavedUtc.ToLocalTime():d MMM yyyy, HH:mm}. Save to keep it; your previous text is still in the history.");
        return Task.CompletedTask;
    }

    private void Record(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Status.Text = $"{Status.Text} Version history couldn't {what}.";
        }
    }

    // ---- Autosave and recovery ----

    private void Autosave()
    {
        if (_document is null) return;
        if (!HasEdits)
        {
            DeleteRecoveryCopy();
            return;
        }
        try
        {
            _recovery.Write(_recoveryId, _path, _path is null ? UntitledName : Path.GetFileName(_path), _document.ToBytes());
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
        }
    }

    private void DeleteRecoveryCopy()
    {
        try
        {
            _recovery.Delete(_recoveryId);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error);
        }
    }

    /// <summary>Offers back work that a session which ended without saving left behind. Recovering one stops the offers; any others wait for the next start.</summary>
    private async Task OfferRecovery()
    {
        foreach (var entry in _recovery.Abandoned())
        {
            var saved = entry.SavedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);
            var name = entry.OriginalPath is null ? entry.Title : Path.GetFileName(entry.OriginalPath);
            Page.IsEnabled = false;
            bool discard;
            try
            {
                discard = await Dialog.AskAsync(Tone.Brand, "Recover unsaved work?",
                    $"Taliesin closed before \"{name}\" was saved. A copy from {saved} was kept.", "Recover it", "Discard it");
            }
            finally
            {
                Page.IsEnabled = true;
            }
            if (discard)
            {
                _recovery.Delete(entry.Id);
                continue;
            }
            var recovered = DocxPackage.Load(_recovery.Read(entry.Id));
            var path = entry.OriginalPath is { } original && Directory.Exists(Path.GetDirectoryName(original)) ? original : null;
            Attach(recovered, path, unsaved: true, $"Recovered unsaved work from {saved}. Save to keep it.");
            Autosave();
            _recovery.Delete(entry.Id);
            return;
        }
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
