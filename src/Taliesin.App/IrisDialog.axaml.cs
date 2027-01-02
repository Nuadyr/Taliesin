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
    private TaskCompletionSource<bool>? _closed;
    private bool _picking;

    public IrisDialog() => InitializeComponent();

    public async Task ShowAsync(Tone tone, string title, string body, string action) =>
        await Open(tone, title, body, action, secondary: null);

    /// <summary>Two choices, safe one first and filled. Returns true when the second (outlined) choice is picked.</summary>
    public Task<bool> AskAsync(Tone tone, string title, string body, string safe, string other) =>
        Open(tone, title, body, safe, other);

    /// <summary>
    /// Asks for something entered in <paramref name="content"/>, starting the keyboard on <paramref name="first"/>.
    /// True when accepted; false when cancelled or dismissed.
    /// </summary>
    public Task<bool> PickAsync(Tone tone, string title, Control content, Control first, string accept, string cancel) =>
        Open(tone, title, string.Empty, accept, cancel, content, first);

    /// <summary>Accepts what <see cref="PickAsync"/> is asking for, as its first button does.</summary>
    public void Accept() => Close(chosenSecond: false);

    private Task<bool> Open(Tone tone, string title, string body, string action, string? secondary, Control? content = null, Control? first = null)
    {
        _picking = content is not null;
        Extra.Content = content;
        Extra.IsVisible = _picking;
        // Something to fill in needs the room the emblem takes.
        Emblem.IsVisible = !_picking;
        Body.IsVisible = body.Length > 0;
        Card.Classes.Set("brand", tone == Tone.Brand);
        Card.Classes.Set("success", tone == Tone.Success);
        Card.Classes.Set("danger", tone == Tone.Danger);
        var icon = tone switch { Tone.Success => "IconCheck", Tone.Danger => "IconWarning", _ => "IconInfo" };
        Glyph.Data = (Geometry)this.FindResource(icon)!;
        Heading.Text = title;
        Body.Text = body;
        Action.Content = action;
        AutomationProperties.SetName(Card, body.Length > 0 ? $"{title}. {body}" : title);
        Secondary.IsVisible = secondary is not null;
        Secondary.Content = secondary;
        _closed = new TaskCompletionSource<bool>();
        IsVisible = true;
        Dispatcher.UIThread.Post(() => (first ?? Action).Focus(NavigationMethod.Tab));
        return _closed.Task;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close(chosenSecond: false, dismissed: true);
    }

    private void OnAction(object? sender, RoutedEventArgs e) => Close(chosenSecond: false);

    private void OnSecondary(object? sender, RoutedEventArgs e) => Close(chosenSecond: true);

    private void Close(bool chosenSecond, bool dismissed = false)
    {
        IsVisible = false;
        Extra.Content = null;
        _closed?.TrySetResult(_picking ? !chosenSecond && !dismissed : chosenSecond);
    }
}
