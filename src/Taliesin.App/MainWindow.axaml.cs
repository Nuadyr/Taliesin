using System.Globalization;
using System.Reflection;
using Avalonia;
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
    // The content of the file at _path as last opened or saved here. Null when that isn't known.
    private string? _diskStamp;
    private bool _closeConfirmed;
    private EditHistory? _history;
    private int _lastTyped = NoParagraph;
    private int _syncedParagraph = -1;
    private readonly VersionStore _versions;
    private readonly RecoveryStore _recovery;
    private readonly bool _offerRecovery;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(AutosaveSeconds) };
    private string _recoveryId = RecoveryStore.NewId();

    private const int AutosaveSeconds = 30;
    private const string UntitledName = "Untitled";
    private const string LeaveHint = "Tab types a tab; F6 moves to the ribbon.";

    public bool HasEdits => _document?.IsDirty == true;

    public MainWindow() : this(new VersionStore(AppData.Versions()), new RecoveryStore(AppData.Recovery()), offerRecovery: true)
    {
        RememberPlacement();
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
        Editor.SelectionChanged += OnEditorSelectionChanged;
        SetUpCommands();
        SetUpSizeBox();
        // Before the flyout is set, so that this sees the Menu key first.
        Editor.ContextRequested += OnDocumentMenuRequested;
        Editor.ContextFlyout = BuildDocumentMenu();
        SetUpExtras();
    }

    /// <summary>Follows the caret: the format bar shows the look there, and formatting waiting for typed text is dropped if the caret moved.</summary>
    private void OnEditorSelectionChanged(object? sender, EventArgs e)
    {
        var caret = Editor.Caret;
        if (_pending is { } next && (Editor.HasSelection || next.Index != caret.Paragraph || next.Caret != caret.Offset)) _pending = null;
        if (caret.Paragraph == _syncedParagraph)
        {
            // Style and alignment belong to the paragraph; font and colour can change within it.
            SyncCharacters();
            return;
        }
        _syncedParagraph = caret.Paragraph;
        SyncBar(caret.Paragraph);
    }

    private int CurrentParagraph => Editor.Caret.Paragraph;

    public void LoadDocument(string path)
    {
        // Read once, so the stamp is of exactly what was opened.
        var data = File.ReadAllBytes(path);
        var document = DocxPackage.Load(data);
        Attach(document, path, unsaved: false, $"Opened {Path.GetFileName(path)}. {LeaveHint}");
        _diskStamp = FileStamp.Of(data);
        // Keep the file as first opened, so there is always a version to go back to.
        Record("keep the original", () =>
        {
            if (!_versions.HasHistory(path)) _versions.Add(path, File.ReadAllBytes(path), kind: VersionKind.Original);
        });
    }

    /// <summary>Opens a file the user asked for, saying what is wrong if it can't be.</summary>
    private async Task OpenDocument(string path)
    {
        try
        {
            LoadDocument(path);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            await ShowDialog(Tone.Danger, "Couldn't open this file", OpenProblem.Describe(path, error), "Close");
        }
    }

    /// <summary>Starts an empty document of the usual paper size for the user's country. It is saved with Save, which asks for a name.</summary>
    public void NewDocument()
    {
        var letter = DocxPackage.UsesLetterPaper(RegionInfo.CurrentRegion.TwoLetterISORegionName);
        Attach(DocxPackage.CreateBlank(letter), null, unsaved: false, $"New document. Start typing; Save asks for a name. {LeaveHint}");
        Editor.Focus();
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
        Editor.SetItems([]);
        BuildFormatBar();
        ShowParagraphs();
        // Start at the top, not wherever the last document was scrolled to.
        DocumentScroll.Offset = default;
        FormatBar.IsEnabled = true;
        PageBar.IsEnabled = true;
        FindButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
        SaveAsButton.IsEnabled = true;
        HistoryButton.IsEnabled = true;
        UpdateTitle();
        Status.Text = status;
    }

    /// <summary>
    /// Draws the document again. The caret goes to the offset in the paragraph given, or stays where it was;
    /// a selection that is still there is kept.
    /// </summary>
    private void ShowParagraphs(int? caretParagraph = null, int caretOffset = default, bool focus = true)
    {
        if (_document is null) return;
        var document = _document;
        _pending = null;
        RefreshPage();
        var formats = document.Formats();
        _formats = formats;
        _syncedParagraph = -1;
        Editor.SetItems(document.Paragraphs().Select((text, index) => new ParagraphItem(index, text, formats[index])).ToList());
        if (caretParagraph is { } paragraph) Editor.SetCaret(new DocumentPosition(paragraph, caretOffset));
        else SyncBar(CurrentParagraph);
        if (focus) Editor.Focus();
    }

    private void OnTextEdited(int index)
    {
        _pending = null;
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

    private void UpdateTitle()
    {
        if (_path is not null) _lastFolder = Path.GetDirectoryName(_path);
        if (_path is not null) NoteRecent(_path);
        _countTimer.Stop();
        _countTimer.Start();
        var name = _document is null ? string.Empty : $"{(_path is null ? UntitledName : Path.GetFileName(_path))} – ";
        Title = $"{(HasEdits ? UnsavedMark : string.Empty)}{name}{(string)this.FindResource("AppName")!}";
    }

    private Task ChooseAndOpen() =>
        Run("Couldn't open this file", "Try again.", async () =>
        {
            if (!await ConfirmDiscard()) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open", FileTypeFilter = [Docx], SuggestedStartLocation = await StartFolder() });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            await OpenDocument(path);
        });

    public async Task SaveInPlace()
    {
        if (_path is null) await SaveAs();
        else await Write(_path);
    }

    private async Task SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save as",
            DefaultExtension = "docx",
            SuggestedStartLocation = await StartFolder(),
            FileTypeChoices = [Docx],
            SuggestedFileName = _path is null ? SuggestedName() : Path.GetFileName(_path)
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        await Write(Path.HasExtension(path) ? path : path + ".docx");
    }

    private async Task Write(string path)
    {
        if (_document is null) return;
        var check = await SaveChecked(path);
        if (check is null) return;
        var previous = _path;
        _document.Commit();
        _history?.MarkSaved();
        _lastTyped = NoParagraph;
        _path = path;
        DeleteRecoveryCopy();
        UpdateTitle();
        Status.Text = $"Saved {Path.GetFileName(path)} at {DateTime.Now:HH:mm}. {(check.Outcome == ValidationOutcome.Valid ? "Checked with Python: the file is sound." : $"Not checked: {check.Detail}")}";
        // A history that can't be kept never stops a save.
        Record("keep a version", () =>
        {
            if (previous is not null) _versions.CopyHistory(previous, path);
            _versions.Add(path, File.ReadAllBytes(path));
        });
    }

    private const int SaveAttempts = 3;
    private const int RetryDelayMilliseconds = 250;

    /// <summary>
    /// Writes the document next to <paramref name="path"/>, checks it with Python, and only then moves it into place, so a file that
    /// fails its check never replaces a good one. A failed check is retried (the file is written and checked again) up to three times.
    /// Returns the check's result, or null when the save was stopped (the check failed, or the written file differs from the document). The window is locked meanwhile so nothing is typed mid-save.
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
            // Compare what was written with what was meant to be written before it replaces anything.
            var changed = _document!.Differences(DocxPackage.Load(staging));
            var expected = _document.PendingParts();
            if (!changed.All(name => expected.Contains(name)))
            {
                Status.Text = "Not saved. The written file differs from the document.";
                await ShowDialog(Tone.Danger, "Save stopped",
                    $"These parts changed unexpectedly: {string.Join(", ", changed)}. Your existing file was left as it was and your edits are still open.", "Close");
                return null;
            }
            // Last thing before replacing the file, so changes made while it was being checked are seen too.
            if (path == _path && !await ConfirmOverwrite(path))
            {
                Status.Text = "Not saved. The file changed on disk; your edits are still open.";
                return null;
            }
            var written = FileStamp.Read(staging);
            File.Move(staging, path, overwrite: true);
            _diskStamp = written;
            return result;
        }
        finally
        {
            File.Delete(staging);
            Page.IsEnabled = wasEnabled;
            previous?.Focus();
        }
    }

    /// <summary>
    /// Asks before replacing a file that is no longer as Taliesin last opened or saved it, and asks again if it changes
    /// while the question is open. Returns false to leave the file alone. A file that has gone is simply written.
    /// </summary>
    private async Task<bool> ConfirmOverwrite(string path)
    {
        var known = _diskStamp;
        while (FileStamp.Read(path) is { } current && current != known)
        {
            if (!await Dialog.AskAsync(Tone.Danger, "File changed on disk",
                $"\"{Path.GetFileName(path)}\" is not as Taliesin last opened or saved it. Overwriting removes the other changes. To keep both, choose \"Don't save\", then Save as with a new name.",
                "Don't save", "Overwrite")) return false;
            known = current;
        }
        return true;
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
        if (_closeConfirmed) return;
        // An open question is answered first: closing under it would abandon the save waiting on it.
        if (Dialog.IsVisible)
        {
            e.Cancel = true;
            return;
        }
        if (!HasEdits) return;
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

    /// <summary>A document to open at startup, when Taliesin was started with one.</summary>
    public string? StartupPath { get; init; }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_offerRecovery) await Run("Couldn't recover earlier work", "Your earlier work is still kept; try again next time you start.", OfferRecovery);
        // Recovered work wins, so that opening a file never replaces it.
        if (StartupPath is { } path && _document is null)
            await Run("Couldn't open this file", "Check the file's path.", () => OpenDocument(Path.GetFullPath(path)));
    }

    // ---- New documents ----

    private Task StartNew() =>
        Run("Couldn't start a new document", "Try again.", async () =>
        {
            if (!await ConfirmDiscard()) return;
            NewDocument();
        });

    // ---- Version history ----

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
        if (HasEdits || _path != path || FileStamp.Read(path) != _diskStamp) return;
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
            _recovery.Write(_recoveryId, _path, _path is null ? UntitledName : Path.GetFileName(_path), _document.ToBytes(), _diskStamp);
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
            // The file as it was when the work was done, not as it is now.
            _diskStamp = entry.DiskStamp;
            Autosave();
            _recovery.Delete(entry.Id);
            return;
        }
    }

    // The release build stamps the version in; anything after "+" is the commit it was built from.
    private static string AppVersion =>
        typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    private Task ShowAbout() =>
        ShowDialog(Tone.Brand, "Taliesin", $"Version {AppVersion}\n\nA word processor for Linux desktop.\n\n" +
            "Includes the Atkinson Hyperlegible Next font, copyright 2020-2024 The Atkinson Hyperlegible Next Project Authors, " +
            "under the SIL Open Font License 1.1 (openfontlicense.org).", "Close");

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
