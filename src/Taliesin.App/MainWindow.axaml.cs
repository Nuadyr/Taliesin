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
    private DocxPackage? _document;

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
        ShowParagraphs();
        SaveButton.IsEnabled = true;
        Status.Text = $"Opened {Path.GetFileName(path)}.";
    }

    private void ShowParagraphs(int? focusIndex = null, int caret = default)
    {
        if (_document is null) return;
        var document = _document;
        Paragraphs.ItemsSource = document.Paragraphs().Select((text, index) => new ParagraphItem(document, index, text)).ToList();
        if (focusIndex is not { } target) return;
        Paragraphs.UpdateLayout();
        var box = Paragraphs.GetVisualDescendants().OfType<TextBox>().ElementAtOrDefault(target);
        if (box is null) return;
        box.Focus();
        box.CaretIndex = caret;
        box.BringIntoView();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_document is null || e.Source is not TextBox { DataContext: ParagraphItem item } box) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _document.SplitParagraph(item.Index, box.CaretIndex);
            ShowParagraphs(item.Index + 1);
            Status.Text = "Paragraph split.";
        }
        else if (e.Key == Key.Back && box.CaretIndex == default && box.SelectionStart == box.SelectionEnd && item.Index > default(int))
        {
            e.Handled = true;
            if (_document.MergeWithPrevious(item.Index) is { } joinAt)
            {
                ShowParagraphs(item.Index - 1, joinAt);
                Status.Text = "Paragraphs joined.";
            }
            else Status.Text = "Can't join these paragraphs. Something other than plain text is in the way.";
        }
    }

    private async void OnOpen(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't open this file", "Choose a .docx file that isn't password protected.", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [Docx] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            LoadDocument(path);
        });

    private async void OnSave(object? sender, RoutedEventArgs e) =>
        await Run("Couldn't save", "Try another folder.", async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { DefaultExtension = "docx", FileTypeChoices = [Docx] });
            if (_document is null || file?.TryGetLocalPath() is not { } path) return;
            _document.Save(path);
            var changed = _document.Differences(DocxPackage.Load(path));
            var matches = changed.Count == default || (_document.IsDirty && changed.SequenceEqual([MainPart]));
            Status.Text = matches ? _document.IsDirty ? "Saved. Only the text part changed." : "Saved. All parts match." : $"Saved, but these parts differ: {string.Join(", ", changed)}";
            await ShowDialog(matches ? Tone.Success : Tone.Danger, matches ? "Copy saved" : "Copy differs",
                matches ? _document.IsDirty ? "Your edits are saved. Everything else is unchanged." : "All parts match the original." : "Keep your original. Some parts changed.", "Done");
        });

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
