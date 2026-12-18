using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>What the history panel needs from the window that shows it.</summary>
public sealed record HistoryHost(
    string DocumentName,
    Func<IReadOnlyList<DocumentVersion>> List,
    Func<string, byte[]> Read,
    Func<IReadOnlyList<string>> CurrentText,
    Func<string, Task> SaveNamed,
    Func<DocumentVersion, Task> Restore,
    Action<string, string?> Rename,
    Action<string> Delete);

/// <summary>An overlay listing a document's saved versions, with a preview of each (as changes since then, or as plain text).</summary>
public partial class HistoryPanel : UserControl
{
    private const int MaxRows = 3000;
    private const int ContextRows = 2;
    private const int KiloByte = 1024;

    private HistoryHost? _host;
    private TaskCompletionSource? _closed;
    private bool _busy;
    private bool _confirmDelete;
    private bool _renaming;

    public HistoryPanel() => InitializeComponent();

    private DocumentVersion? Selected => (Versions.SelectedItem as ListBoxItem)?.Tag as DocumentVersion;

    /// <summary>Shows the panel. Completes when it is closed.</summary>
    public Task OpenAsync(HistoryHost host)
    {
        _host = host;
        Subtitle.Text = host.DocumentName;
        NameBox.Text = string.Empty;
        Message.Text = string.Empty;
        ShowChanges.IsChecked = true;
        Refresh(selectId: null);
        _closed = new TaskCompletionSource();
        IsVisible = true;
        Dispatcher.UIThread.Post(() => Versions.Focus(NavigationMethod.Tab));
        return _closed.Task;
    }

    private void Refresh(string? selectId)
    {
        var versions = _host!.List();
        Versions.Items.Clear();
        ListBoxItem? pick = null;
        foreach (var version in versions)
        {
            var item = new ListBoxItem { Tag = version, Content = Describe(version) };
            NameItem(item, version);
            Versions.Items.Add(item);
            if (pick is null && selectId is not null && version.Id == selectId) pick = item;
        }
        Versions.SelectedItem = pick ?? Versions.Items.OfType<ListBoxItem>().FirstOrDefault();
        ShowSelected();
    }

    private static void NameItem(ListBoxItem item, DocumentVersion version) =>
        AutomationProperties.SetName(item, $"{Title(version)}, {When(version)}");

    /// <summary>Colours a control from a theme resource, so it follows the light or dark theme.</summary>
    private static void Paint(AvaloniaObject target, AvaloniaProperty property, string resource)
    {
        if (target is StyledElement element) target.Bind(property, element.GetResourceObservable(resource));
    }

    private static string Title(DocumentVersion version) =>
        version.Label ?? version.Kind switch
        {
            VersionKind.Original => "As first opened",
            VersionKind.BeforeRestore => "Kept before a restore",
            _ => "Saved"
        };

    private static string When(DocumentVersion version) => version.SavedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm");

    private static string FormatSize(long bytes) => bytes < KiloByte * KiloByte ? $"{Math.Max(1, bytes / KiloByte)} KB" : $"{bytes / (double)(KiloByte * KiloByte):0.#} MB";

    private Control Describe(DocumentVersion version)
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4) };
        panel.Children.Add(new TextBlock { Text = Title(version), FontWeight = version.Label is null ? FontWeight.Normal : FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var detail = new TextBlock { Text = $"{When(version)} · {FormatSize(version.Size)}", FontSize = 12 };
        Paint(detail, TextBlock.ForegroundProperty, "OnSurfaceVariant");
        panel.Children.Add(detail);
        return panel;
    }

    private void OnSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_host is null) return;
        _confirmDelete = false;
        _renaming = false;
        DeleteButton.Content = "Delete";
        NameBox.Text = Selected?.Label ?? string.Empty;
        ShowSelected();
    }

    private void OnViewChanged(object? sender, RoutedEventArgs e)
    {
        if (_host is not null) ShowSelected();
    }

    private void ShowSelected()
    {
        Lines.Children.Clear();
        var version = Selected;
        var has = version is not null;
        RestoreButton.IsEnabled = has;
        DeleteButton.IsEnabled = has;
        RenameButton.IsEnabled = has;
        if (version is null)
        {
            Summary.Text = "No versions yet. Each time you save, a copy is kept here.";
            return;
        }

        IReadOnlyList<string> then;
        try
        {
            then = DocxPackage.Load(_host!.Read(version.Id)).Paragraphs();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            Summary.Text = "This version can't be read.";
            return;
        }

        var now = _host.CurrentText();
        var rows = new List<DiffLine>();
        if (ShowChanges.IsChecked == true)
        {
            var diff = TextDiff.Compare(then, now);
            var added = diff.Count(d => d.Kind == DiffKind.Added);
            var removed = diff.Count(d => d.Kind == DiffKind.Removed);
            Summary.Text = added + removed == default(int)
                ? "Your document is the same as this version."
                : $"Compared with your document now: {Plural(added, "paragraph")} added (green), {Plural(removed, "paragraph")} only in this version (red).";
            rows.AddRange(Collapse(diff));
        }
        else
        {
            Summary.Text = $"{Plural(then.Count, "paragraph")} in this version.";
            rows.AddRange(then.Select(t => new DiffLine(DiffKind.Same, t)));
        }

        foreach (var row in rows.Take(MaxRows)) Lines.Children.Add(Row(row));
        if (rows.Count > MaxRows)
        {
            var more = new TextBlock { Text = $"… {rows.Count - MaxRows} more not shown.", Margin = new Thickness(12, 4) };
            Paint(more, TextBlock.ForegroundProperty, "OnSurfaceVariant");
            Lines.Children.Add(more);
        }
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>Keeps changed lines and a little context around them, replacing long unchanged stretches with a single note.</summary>
    private static IEnumerable<DiffLine> Collapse(IReadOnlyList<DiffLine> diff)
    {
        var keep = new bool[diff.Count];
        for (var i = default(int); i < diff.Count; i++)
        {
            if (diff[i].Kind == DiffKind.Same) continue;
            for (var j = Math.Max(default, i - ContextRows); j <= Math.Min(diff.Count - 1, i + ContextRows); j++) keep[j] = true;
        }
        if (Array.IndexOf(keep, true) < default(int))
        {
            // Nothing changed: show the text itself.
            foreach (var line in diff) yield return line;
            yield break;
        }
        var skipped = default(int);
        for (var i = default(int); i < diff.Count; i++)
        {
            if (keep[i])
            {
                if (skipped > default(int)) yield return new DiffLine(DiffKind.Same, $"… {Plural(skipped, "unchanged paragraph")} …");
                skipped = default;
                yield return diff[i];
            }
            else skipped++;
        }
        if (skipped > default(int)) yield return new DiffLine(DiffKind.Same, $"… {Plural(skipped, "unchanged paragraph")} …");
    }

    private Control Row(DiffLine line)
    {
        var marker = line.Kind switch { DiffKind.Added => "+ ", DiffKind.Removed => "− ", _ => "  " };
        var text = new TextBlock
        {
            Text = marker + (line.Text.Length == default ? " " : line.Text),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 3)
        };
        var row = new Border { Child = text };
        switch (line.Kind)
        {
            case DiffKind.Added:
                Paint(row, Border.BackgroundProperty, "SuccessContainer");
                Paint(text, TextBlock.ForegroundProperty, "OnSuccessContainer");
                break;
            case DiffKind.Removed:
                Paint(row, Border.BackgroundProperty, "ErrorContainer");
                Paint(text, TextBlock.ForegroundProperty, "OnErrorContainer");
                break;
        }
        return row;
    }

    // ---- Actions ----

    private async Task Guarded(string failure, Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await action();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Message.Text = failure;
        }
        finally
        {
            _busy = false;
        }
    }

    private async void OnSaveNamed(object? sender, RoutedEventArgs e) =>
        await Guarded("Couldn't save a named version. Check you can write to this folder.", async () =>
        {
            var name = NameBox.Text?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                Message.Text = "Type a name first.";
                return;
            }
            await _host!.SaveNamed(name);
            Refresh(selectId: null);
            Message.Text = $"Saved as \"{name}\".";
        });

    private void OnRename(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } version) return;
        try
        {
            _host!.Rename(version.Id, NameBox.Text);
            Refresh(version.Id);
            Message.Text = string.IsNullOrWhiteSpace(NameBox.Text) ? "Name removed." : "Renamed.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error);
            Message.Text = "Couldn't rename this version.";
        }
    }

    private async void OnRestore(object? sender, RoutedEventArgs e) =>
        await Guarded("Couldn't restore this version.", async () =>
        {
            if (Selected is not { } version) return;
            await _host!.Restore(version);
            Close();
        });

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Selected is not { } version) return;
        if (!_confirmDelete)
        {
            _confirmDelete = true;
            DeleteButton.Content = "Press again to delete";
            return;
        }
        try
        {
            _host!.Delete(version.Id);
            Refresh(selectId: null);
            Message.Text = "Version deleted.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error);
            Message.Text = "Couldn't delete this version.";
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_busy) return;
        var onList = e.Source is ListBox or ListBoxItem;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            // The usual list keys: Delete removes the version (pressed twice), F2 renames it, Enter keeps the new name.
            case Key.Delete when onList: OnDelete(null, e); break;
            case Key.F2 when onList && Selected is not null:
                NameBox.Focus();
                NameBox.SelectAll();
                _renaming = true;
                break;
            case Key.Enter when e.Source == NameBox:
                if (_renaming) OnRename(null, e);
                else OnSaveNamed(null, e);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private void Close()
    {
        IsVisible = false;
        _closed?.TrySetResult();
    }
}
