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
    private const string MainPart = "word/document.xml";
    private const int NoParagraph = -1;
    private DocxPackage? _document;
    private const string UnsavedMark = "• ";
    private string? _path;
    private bool _closeConfirmed;
    private EditHistory? _history;
    private int _lastTyped = NoParagraph;

    public bool HasEdits => _document?.IsDirty == true;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    public void LoadDocument(string path)
    {
        var document = DocxPackage.Load(path);
        _document = document;
        _history = new EditHistory(document);
        _path = path;
        _lastTyped = NoParagraph;
        ShowParagraphs();
        SaveButton.IsEnabled = true;
        SaveAsButton.IsEnabled = true;
        UpdateTitle();
        Status.Text = $"Opened {Path.GetFileName(path)}.";
    }

    private void ShowParagraphs(int? focusIndex = null, int caret = default)
    {
        if (_document is null) return;
        var document = _document;
        Paragraphs.ItemsSource = document.Paragraphs().Select((text, index) => new ParagraphItem(document, index, text, OnTextEdited)).ToList();
        if (focusIndex is not { } target) return;
        Paragraphs.UpdateLayout();
        var box = Paragraphs.GetVisualDescendants().OfType<TextBox>().ElementAtOrDefault(target);
        if (box is null) return;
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

    private void Step(bool undo, TextBox? from)
    {
        if (_history is null) return;
        var index = (from?.DataContext as ParagraphItem)?.Index ?? default;
        var caret = from?.CaretIndex ?? default;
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
        if (_document is null) return;
        var box = e.Source as TextBox;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && (e.Key == Key.Z || e.Key == Key.Y))
        {
            e.Handled = true;
            Step(undo: e.Key == Key.Z && !e.KeyModifiers.HasFlag(KeyModifiers.Shift), box);
            return;
        }
        if (box is not { DataContext: ParagraphItem item }) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _document.SplitParagraph(item.Index, box.CaretIndex);
            StructureChanged();
            ShowParagraphs(item.Index + 1);
            Status.Text = "Paragraph split.";
        }
        else if (e.Key == Key.Back && box.CaretIndex == default && box.SelectionStart == box.SelectionEnd && item.Index > default(int))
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
        if (changed.Count == default || (_document.IsDirty && changed.SequenceEqual([MainPart])))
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
