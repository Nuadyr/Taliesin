using Avalonia.Input;

namespace Taliesin.App;

/// <summary>Where a command's shortcuts work. Its buttons and menu items are enabled or disabled with the controls around them.</summary>
public enum CommandScope
{
    /// <summary>Anywhere, with or without a document.</summary>
    Window,
    /// <summary>Anywhere, once a document is open.</summary>
    Document,
    /// <summary>From the document or the ribbon, but not while typing in a text box such as Find.</summary>
    Body,
    /// <summary>Only while the document has the keyboard.</summary>
    Text
}

/// <summary>
/// Something the user can ask Taliesin to do. Shortcuts, ribbon buttons and menu items all run one of these,
/// so each action and its shortcut are written down once.
/// </summary>
public sealed record AppCommand(string Title, CommandScope Scope, Action Run, params KeyGesture[] Gestures)
{
    /// <summary>When set, the shortcuts only count while this is true, and otherwise the key is left to do its usual job.</summary>
    public Func<bool>? When { get; init; }

    /// <summary>A key that runs this only in some places (Tab, in a list), named ahead of the shortcuts in tooltips.</summary>
    public string? AlsoKey { get; init; }

    /// <summary>The shortcuts as a person reads them, such as "Ctrl+Shift+S or F12". Empty when there are none.</summary>
    public string Shortcut
    {
        get
        {
            var names = Gestures.Select(Describe);
            return string.Join(" or ", AlsoKey is null ? names : names.Prepend(AlsoKey));
        }
    }

    public string Tip => Shortcut.Length == 0 ? Title : $"{Title} ({Shortcut})";

    public static string Describe(KeyGesture gesture)
    {
        var shift = (gesture.KeyModifiers & KeyModifiers.Shift) != 0;
        var key = gesture.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(gesture.Key - Key.D0)).ToString(),
            Key.OemPeriod => shift ? ">" : ".",
            Key.OemComma => shift ? "<" : ",",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPlus => "Plus",
            Key.OemMinus => "Minus",
            Key.Enter => "Enter",
            _ => gesture.Key.ToString()
        };
        var ctrl = (gesture.KeyModifiers & KeyModifiers.Control) != 0 ? "Ctrl+" : string.Empty;
        var alt = (gesture.KeyModifiers & KeyModifiers.Alt) != 0 ? "Alt+" : string.Empty;
        return $"{ctrl}{alt}{(shift ? "Shift+" : string.Empty)}{key}";
    }
}
