using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>Conveniences: word count, drag and drop, remembered window and folder, shortcut list.</summary>
public partial class MainWindow
{
    private sealed record Settings(double Width, double Height, bool Maximised, string? Folder, List<string>? Recent = null, int Zoom = 100, bool RibbonHidden = false, string? Theme = null);

    private string? _theme;

    private const int WordsPerMinute = 200;
    private const int NameLimit = 60;
    private const string UnsafeNameChars = "/\\<>:\"|?*";

    private const int RecentLimit = 8;
    private const int ZoomStep = 10, ZoomMin = 50, ZoomMax = 200, ZoomNormal = 100;
    private readonly List<string> _recent = [];
    private int _zoom = ZoomNormal;
    private WindowState _beforeFullScreen;

    private const string Shortcuts =
        "Ctrl+N new, Ctrl+O open, Ctrl+S save, F12 save as\n" +
        "Ctrl+F find, Ctrl+H replace, F3 next match\n" +
        "Ctrl+Z undo, Ctrl+Y redo\n" +
        "Ctrl+B bold, Ctrl+I italic, Ctrl+U underline\n" +
        "Ctrl+L, E, R, J align left, centre, right, justify\n" +
        "Ctrl+Enter page break\n" +
        "Ctrl+Alt+Shift+H version history\n" +
        "F6 moves between the document and the ribbon\n" +
        "Ctrl+Shift+O recent files\n" +
        "Ctrl+F1 hide or show the ribbon\n" +
        "Ctrl+Plus, Ctrl+Minus, Ctrl+0 zoom in, out, reset\n" +
        "Alt+Shift+D date, Alt+Shift+T time\n" +
        "Ctrl+Shift+T reopen the previous file\n" +
        "Ctrl+Shift+M theme: system, light, dark\n" +
        "F11 full screen\n" +
        "Ctrl+W close";

    private readonly DispatcherTimer _countTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private string? _lastFolder;

    private static string SettingsPath => Path.Combine(AppData.Folder(), "settings.json");

    private void SetUpExtras()
    {
        _countTimer.Tick += (_, _) => CountWords();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(PointerWheelChangedEvent, OnZoomWheel, RoutingStrategies.Tunnel);
        Editor.SelectionChanged += (_, _) =>
        {
            _countTimer.Stop();
            _countTimer.Start();
        };
        RecentButton.Click += (_, _) => ShowRecent();
    }

    private void CountWords()
    {
        _countTimer.Stop();
        var total = _document?.Paragraphs().Sum(Words) ?? 0;
        var text = total == 1 ? "1 word" : $"{total:N0} words";
        if (total > 0 && !Editor.HasSelection) text = $"{text}, {(total + WordsPerMinute - 1) / WordsPerMinute} min read";
        if (Editor.HasSelection) text = $"{Words(Editor.SelectedText):N0} of {text} selected";
        WordCount.Text = _zoom == ZoomNormal ? text : $"{text}, zoom {_zoom}%";
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private void NoteRecent(string path)
    {
        if (_recent.FirstOrDefault() == path) return;
        _recent.Remove(path);
        _recent.Insert(0, path);
        if (_recent.Count > RecentLimit) _recent.RemoveAt(RecentLimit);
    }

    /// <summary>The menu is filled before it is shown; one filled while opening comes up empty.</summary>
    private void ShowRecent()
    {
        var menu = new MenuFlyout();
        FillRecent(menu);
        menu.ShowAt(RecentButton);
    }

    private void FillRecent(MenuFlyout menu)
    {
        foreach (var path in _recent.Where(File.Exists))
        {
            // A TextBlock, so that an underscore in a file name is shown and not read as an access key.
            var item = new MenuItem { Header = new TextBlock { Text = Path.GetFileName(path) } };
            ToolTip.SetTip(item, path);
            item.Click += async (_, _) => await Run("Couldn't open this file", "Check that it is still there.", async () =>
            {
                if (await ConfirmDiscard()) LoadDocument(path);
            });
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
        menu.Items.Add(new Separator());
        var reveal = new MenuItem { Header = "Open containing folder", IsEnabled = _path is not null };
        reveal.Click += (_, _) => OpenFolder();
        menu.Items.Add(reveal);
        var copy = new MenuItem { Header = "Copy file path", IsEnabled = _path is not null };
        copy.Click += async (_, _) =>
        {
            if (_path is not { } current || Clipboard is not { } clipboard) return;
            await Run("Couldn't copy the path", "Try again.", async () =>
            {
                await clipboard.SetTextAsync(current);
                Status.Text = "File path copied.";
            });
        };
        menu.Items.Add(copy);
        var clear = new MenuItem { Header = "Clear recent files", IsEnabled = _recent.Count > 0 };
        clear.Click += (_, _) => _recent.Clear();
        menu.Items.Add(clear);
    }

    private void OpenFolder()
    {
        if (Path.GetDirectoryName(_path) is not { } folder) return;
        var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
        start.ArgumentList.Add(folder);
        try
        {
            using var process = Process.Start(start);
        }
        catch (Win32Exception) { Status.Text = $"Couldn't open the folder. The file is in {folder}."; }
    }

    /// <summary>A file name for a new document, taken from its first line of text.</summary>
    private string SuggestedName()
    {
        var first = _document?.Paragraphs().FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? string.Empty;
        var safe = new string(first.Select(c => char.IsControl(c) || UnsafeNameChars.Contains(c) ? ' ' : c).ToArray());
        var name = string.Join(' ', safe.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > NameLimit) name = name[..NameLimit];
        name = name.Trim(' ', '.');
        return (name.Length == 0 ? UntitledName : name) + ".docx";
    }

    /// <summary>Sets "Light" or "Dark", or follows the system when <paramref name="theme"/> is null.</summary>
    private void SetTheme(string? theme)
    {
        _theme = theme;
        if (Application.Current is { } app)
            app.RequestedThemeVariant = theme switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
    }

    private void CycleTheme()
    {
        SetTheme(_theme switch { null => "Light", "Light" => "Dark", _ => null });
        Status.Text = $"Theme: {_theme ?? "follows the system"}.";
    }

    private async Task ReopenPrevious()
    {
        if (_recent.FirstOrDefault(path => path != _path && File.Exists(path)) is not { } previous)
        {
            Status.Text = "There is no earlier file to reopen.";
            return;
        }
        if (await ConfirmDiscard()) LoadDocument(previous);
    }

    private void InsertStamp(string text, string status)
    {
        PasteText(text);
        Status.Text = status;
    }

    private void ToggleRibbon()
    {
        if (RibbonTabs.IsKeyboardFocusWithin) Editor.Focus();
        RibbonTabs.IsVisible = !RibbonTabs.IsVisible;
        Status.Text = RibbonTabs.IsVisible ? "Ribbon shown." : "Ribbon hidden. Press Ctrl+F1 to show it.";
    }

    private void SetZoom(int percent)
    {
        _zoom = Math.Clamp(percent, ZoomMin, ZoomMax);
        var scale = _zoom / (double)ZoomNormal;
        ZoomHost.LayoutTransform = new ScaleTransform(scale, scale);
        CountWords();
    }

    private void OnZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || e.Delta.Y == 0) return;
        SetZoom(_zoom + Math.Sign(e.Delta.Y) * ZoomStep);
        e.Handled = true;
    }

    private bool ExtraKey(KeyModifiers modifiers, Key key)
    {
        switch (modifiers, key)
        {
            case (Ctrl or CtrlShift, Key.OemPlus or Key.Add): SetZoom(_zoom + ZoomStep); return true;
            case (Ctrl, Key.OemMinus or Key.Subtract): SetZoom(_zoom - ZoomStep); return true;
            case (Ctrl, Key.D0 or Key.NumPad0): SetZoom(ZoomNormal); return true;
            case (Ctrl, Key.F1): ToggleRibbon(); return true;
            case (CtrlShift, Key.O): ShowRecent(); return true;
            case (KeyModifiers.None, Key.F11):
                if (WindowState == WindowState.FullScreen) WindowState = _beforeFullScreen;
                else (_beforeFullScreen, WindowState) = (WindowState, WindowState.FullScreen);
                return true;
            case (KeyModifiers.Alt | KeyModifiers.Shift, Key.D) when _document is not null && Editor.IsKeyboardFocusWithin:
                InsertStamp(DateTime.Now.ToString("d MMMM yyyy"), "Inserted today's date.");
                return true;
            case (KeyModifiers.Alt | KeyModifiers.Shift, Key.T) when _document is not null && Editor.IsKeyboardFocusWithin:
                InsertStamp(DateTime.Now.ToString("HH:mm"), "Inserted the time.");
                return true;
            case (CtrlShift, Key.T): _ = Run("Couldn't reopen the file", "Try Open instead.", ReopenPrevious); return true;
            case (CtrlShift, Key.M): CycleTheme(); return true;
            default: return false;
        }
    }

    private static string? DroppedDocument(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath())
            .FirstOrDefault(path => path?.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) == true);

    private bool CanDrop => Page.IsEnabled && !Dialog.IsVisible && !HistoryPanel.IsVisible;

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is null) return;
        e.DragEffects = CanDrop && DroppedDocument(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (!CanDrop || DroppedDocument(e) is not { } path) return;
        e.Handled = true;
        await Run("Couldn't open this file", "Choose a .docx file that isn't password protected.", async () =>
        {
            if (await ConfirmDiscard()) LoadDocument(path);
        });
    }

    private async Task<IStorageFolder?> StartFolder() =>
        _lastFolder is { } folder && Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(folder) : null;

    /// <summary>Restores the window and last folder, and keeps them when Taliesin closes. Settings that can't be read or written are ignored.</summary>
    private void RememberPlacement()
    {
        Settings? saved = null;
        try
        {
            if (File.Exists(SettingsPath)) saved = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        if (saved is not null)
        {
            if (saved.Width > MinWidth && saved.Height > MinHeight) (Width, Height) = (saved.Width, saved.Height);
            if (saved.Maximised) WindowState = WindowState.Maximized;
            _lastFolder = saved.Folder;
            _recent.AddRange((saved.Recent ?? []).Take(RecentLimit));
            SetZoom(saved.Zoom);
            SetTheme(saved.Theme);
            RibbonTabs.IsVisible = !saved.RibbonHidden;
        }
        Closed += (_, _) =>
        {
            var normal = WindowState == WindowState.Normal;
            var next = new Settings(normal ? ClientSize.Width : saved?.Width ?? 0, normal ? ClientSize.Height : saved?.Height ?? 0,
                WindowState == WindowState.Maximized, _lastFolder, _recent, _zoom, !RibbonTabs.IsVisible, _theme);
            try
            {
                Directory.CreateDirectory(AppData.Folder());
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(next));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        };
    }
}
