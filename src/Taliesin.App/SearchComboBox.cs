using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Taliesin.App;

/// <summary>
/// A drop-down where typing only looks through the list. The standard one chooses each match as you type, which here
/// formats the document and hands the keyboard back to it, so the next letter replaces the selected text.
/// This one highlights the match instead; a click or Enter chooses it.
/// </summary>
public sealed class SearchComboBox : ComboBox
{
    // After a pause this long, the next letter starts a new search.
    private const long PauseMilliseconds = 1000;
    private string _typed = string.Empty;
    private long _typedAt;

    public SearchComboBox() => DropDownClosed += (_, _) => _typed = string.Empty;

    // Looks and is styled like any other drop-down.
    protected override Type StyleKeyOverride => typeof(ComboBox);

    private bool Typing => _typed.Length > 0 && Environment.TickCount64 - _typedAt < PauseMilliseconds;

    protected override void OnTextInput(TextInputEventArgs e)
    {
        // Handled here and not passed on: the base class is what would choose the match.
        if (e.Handled || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        e.Handled = true;
        Search(e.Text);
    }

    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs)
    {
        // Space part way through a name ("Noto Serif") is typing, not a choice of the item highlighted so far.
        // Handling the key stops it also arriving as text.
        if (eventArgs is KeyEventArgs { Key: Key.Space, Handled: false } && Typing)
        {
            eventArgs.Handled = true;
            Search(" ");
            return false;
        }
        return base.UpdateSelectionFromEvent(container, eventArgs);
    }

    private void Search(string text)
    {
        _typed = Typing ? _typed + text : text;
        _typedAt = Environment.TickCount64;
        if (IsDropDownOpen)
        {
            Highlight();
            return;
        }
        SetCurrentValue(IsDropDownOpenProperty, true);
        // The list can only be scrolled once it has been laid out.
        Dispatcher.UIThread.Post(Highlight, DispatcherPriority.Loaded);
    }

    /// <summary>Moves the highlight to the first item starting with what was typed. With no match it stays where it is.</summary>
    private void Highlight()
    {
        if (!IsDropDownOpen) return;
        for (var index = 0; index < ItemCount; index++)
        {
            if (!NameOf(Items[index]).StartsWith(_typed, StringComparison.CurrentCultureIgnoreCase)) continue;
            ScrollIntoView(index);
            ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
            return;
        }
    }

    // Items with a swatch hold a panel rather than text, so their name is the one given to assistive technology.
    private static string NameOf(object? item) => item is ComboBoxItem entry
        ? AutomationProperties.GetName(entry) ?? entry.Content?.ToString() ?? string.Empty
        : item?.ToString() ?? string.Empty;
}
