using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Taliesin.Core;

namespace Taliesin.App;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType Docx = new("Word document") { Patterns = ["*.docx"] };
    private DocxPackage? _document;

    public MainWindow() => InitializeComponent();

    public void LoadDocument(string path)
    {
        var document = DocxPackage.Load(path);
        Paragraphs.ItemsSource = document.Paragraphs();
        _document = document;
        SaveButton.IsEnabled = true;
        Status.Text = $"Opened {Path.GetFileName(path)}.";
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
            var matches = changed.Count == default;
            Status.Text = matches ? "Saved. All parts match." : $"Saved, but these parts differ: {string.Join(", ", changed)}";
            await ShowDialog(matches ? Tone.Success : Tone.Danger, matches ? "Copy saved" : "Copy differs",
                matches ? "All parts match the original." : "Keep your original. Some parts changed.", "Done");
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
