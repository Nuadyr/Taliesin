using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Taliesin.Core;

namespace Taliesin.App;

// Key presses and typed input. Shortcuts are looked up in the command list; what is left here
// is the keys that edit or move through the text.
public partial class MainWindow
{
    private const KeyModifiers NoModifier = KeyModifiers.None;
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers CtrlShift = KeyModifiers.Control | KeyModifiers.Shift;
    private const KeyModifiers CtrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
    private const KeyModifiers AltShift = KeyModifiers.Alt | KeyModifiers.Shift;
    private const KeyModifiers CtrlAltShift = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift;

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (!Page.IsEnabled || Dialog.IsVisible || HistoryPanel.IsVisible) return;
        var inEditor = e.Source is DocumentEditor;
        var inTextBox = e.Source is TextBox;
        if (RunShortcut(e.KeyModifiers, e.Key, inEditor, inTextBox)
            || (_document is not null && (inTextBox ? FindBarKey(e.KeyModifiers, e.Key, e.Source as TextBox) : inEditor && EditorKey(e.KeyModifiers, e.Key))))
            e.Handled = true;
    }

    private bool RunShortcut(KeyModifiers modifiers, Key key, bool inEditor, bool inTextBox)
    {
        var command = _commands.FirstOrDefault(c =>
            c.Gestures.Any(g => g.Key == key && g.KeyModifiers == modifiers)
            && c.Scope switch
            {
                CommandScope.Window => true,
                CommandScope.Document => _document is not null,
                CommandScope.Body => _document is not null && !inTextBox,
                _ => _document is not null && inEditor
            }
            && (c.When?.Invoke() ?? true));
        command?.Run();
        return command is not null;
    }

    private void FindAgain(bool backwards)
    {
        if (string.IsNullOrEmpty(FindBox.Text))
        {
            OpenFind(false);
            Status.Text = "Type something to find.";
        }
        else FindNext(backwards);
    }

    /// <summary>Enter in the find or replace box. Everything else is left to the box, so editing keys work as usual there.</summary>
    private bool FindBarKey(KeyModifiers modifiers, Key key, TextBox? box)
    {
        // Other text boxes, such as the font size, answer Enter themselves.
        if (key != Key.Enter || (box != FindBox && box != ReplaceBox)) return false;
        if (modifiers == Shift) FindNext(true);
        else if (box == ReplaceBox) ReplaceCurrent();
        else FindNext(false);
        return true;
    }

    /// <summary>Keys that edit the text. Anything else is treated as moving the caret.</summary>
    private bool EditorKey(KeyModifiers modifiers, Key key)
    {
        var caret = Editor.Caret;
        var inList = _formats.ElementAtOrDefault(caret.Paragraph)?.List is not null;
        var byWord = (modifiers & KeyModifiers.Control) != 0;
        switch (modifiers, key)
        {
            case (Shift, Key.F10): ShowMenuAtCaret(); return true;
            case (NoModifier, Key.Enter): SplitAtCaret(); return true;
            case (NoModifier, Key.Tab):
                if (inList && !Editor.HasSelection && caret.Offset == 0) MoveInList(1);
                else TypeText("\t");
                return true;
            case (Shift, Key.Tab):
                if (inList) MoveInList(-1);
                return true;
            case (NoModifier or Shift or Ctrl, Key.Back): Backspace(byWord); return true;
            case (NoModifier or Shift or Ctrl, Key.Delete): DeleteForward(byWord); return true;
            case (NoModifier, Key.Escape) when Editor.HasSelection: Editor.SetCaret(Editor.Caret); return true;
        }
        return CaretKey(modifiers, key);
    }

    /// <summary>Moving the caret, and with Shift stretching the selection, as Word does.</summary>
    private bool CaretKey(KeyModifiers modifiers, Key key)
    {
        if ((modifiers & ~(KeyModifiers.Shift | KeyModifiers.Control)) != 0) return false;
        var extend = (modifiers & KeyModifiers.Shift) != 0;
        var ctrl = (modifiers & KeyModifiers.Control) != 0;
        CaretMove? move = key switch
        {
            Key.Left => ctrl ? CaretMove.WordLeft : CaretMove.Left,
            Key.Right => ctrl ? CaretMove.WordRight : CaretMove.Right,
            Key.Up => ctrl ? CaretMove.ParagraphStart : CaretMove.Up,
            Key.Down => ctrl ? CaretMove.NextParagraph : CaretMove.Down,
            Key.Home => ctrl ? CaretMove.DocumentStart : CaretMove.LineStart,
            Key.End => ctrl ? CaretMove.DocumentEnd : CaretMove.LineEnd,
            Key.PageUp when !ctrl => CaretMove.PageUp,
            Key.PageDown when !ctrl => CaretMove.PageDown,
            _ => null
        };
        if (move is not { } chosen) return false;
        Editor.Move(chosen, extend);
        return true;
    }

    private void OnPreviewTextInput(object? sender, TextInputEventArgs e)
    {
        if (_document is null || string.IsNullOrEmpty(e.Text) || e.Source is not DocumentEditor) return;
        TypeText(e.Text);
        e.Handled = true;
    }

    /// <summary>F6: moves between the document and the ribbon, since Tab types a tab in the document.</summary>
    private void SwitchPane()
    {
        if (InDocument && !RibbonTabs.IsVisible)
        {
            RibbonTabs.IsVisible = true;
            RibbonTabs.UpdateLayout();
        }
        if (InDocument) (RibbonTabs.SelectedItem as TabItem)?.Focus(NavigationMethod.Tab);
        else Editor.Focus();
    }
}
