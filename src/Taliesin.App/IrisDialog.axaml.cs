using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace Taliesin.App;

public enum Tone { Brand, Success, Danger }

public partial class IrisDialog : UserControl
{
    private TaskCompletionSource? _closed;

    public IrisDialog() => InitializeComponent();

    public Task ShowAsync(Tone tone, string title, string body, string action)
    {
        Card.Classes.Set("brand", tone == Tone.Brand);
        Card.Classes.Set("success", tone == Tone.Success);
        Card.Classes.Set("danger", tone == Tone.Danger);
        var icon = tone switch { Tone.Success => "IconCheck", Tone.Danger => "IconWarning", _ => "IconInfo" };
        Glyph.Data = (Geometry)this.FindResource(icon)!;
        Heading.Text = title;
        Body.Text = body;
        Action.Content = action;
        AutomationProperties.SetName(Card, $"{title}. {body}");
        _closed = new TaskCompletionSource();
        IsVisible = true;
        Dispatcher.UIThread.Post(() => Action.Focus(NavigationMethod.Tab));
        return _closed.Task;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void OnAction(object? sender, RoutedEventArgs e) => Close();

    private void Close()
    {
        IsVisible = false;
        _closed?.TrySetResult();
    }
}
