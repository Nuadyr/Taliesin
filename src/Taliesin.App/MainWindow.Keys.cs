using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Taliesin.Core;

namespace Taliesin.App;

// Every keyboard shortcut and typed input. Where Microsoft Word has a shortcut, that is the one used;
// Google Docs and the Linux desktop fill the gaps. The README lists them all.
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
        var inFindBar = e.Source is TextBox;
        if (WindowKey(e.KeyModifiers, e.Key)
            || (_document is not null && (SharedKey(e.KeyModifiers, e.Key, inEditor || inFindBar)
                || (inFindBar ? FindBarKey(e.KeyModifiers, e.Key, e.Source as TextBox) : DocumentKey(e.KeyModifiers, e.Key, inEditor)))))
            e.Handled = true;
    }

    /// <summary>Keys that work with or without a document. Ctrl+N, O, S and Shift+S are set on their buttons.</summary>
    private bool WindowKey(KeyModifiers modifiers, Key key)
    {
        switch (modifiers, key)
        {
            case (Ctrl, Key.W) or (Ctrl, Key.Q): Close(); return true;
            case (NoModifier, Key.F1): _ = ShowDialog(Tone.Brand, "Keyboard shortcuts", Shortcuts, "Close"); return true;
            case (NoModifier, Key.F12) when _document is not null: OnSaveAs(null, new RoutedEventArgs()); return true;
            case (NoModifier, Key.F6) or (Shift, Key.F6): SwitchPane(); return true;
            default: return ExtraKey(modifiers, key);
        }
    }

    /// <summary>Keys that work from the document, the ribbon and the find bar alike.</summary>
    private bool SharedKey(KeyModifiers modifiers, Key key, bool inText)
    {
        switch (modifiers, key)
        {
            case (CtrlAltShift, Key.H): _ = Run("Couldn't open version history", "Try again.", OpenHistory); return true;
            case (Ctrl, Key.F): OpenFind(false); return true;
            case (Ctrl, Key.H): OpenFind(true); return true;
            case (NoModifier, Key.F3) or (Ctrl, Key.G): FindAgain(false); return true;
            case (Shift, Key.F3) or (CtrlShift, Key.G): FindAgain(true); return true;
            case (NoModifier, Key.Escape) when inText && FindBar.IsVisible: OnCloseFind(null, new RoutedEventArgs()); return true;
            default: return false;
        }
    }

    private void FindAgain(bool backwards)
    {
        if (string.IsNullOrEmpty(FindBox.Text)) OpenFind(false);
        else FindNext(backwards);
    }

    /// <summary>Enter in the find or replace box. Everything else is left to the box, so editing keys work as usual there.</summary>
    private bool FindBarKey(KeyModifiers modifiers, Key key, TextBox? box)
    {
        if (key != Key.Enter) return false;
        if (modifiers == Shift) FindNext(true);
        else if (box == ReplaceBox) ReplaceCurrent();
        else FindNext(false);
        return true;
    }

    /// <summary>Keys for the document. <paramref name="inEditor"/> is false when a ribbon control has focus.</summary>
    private bool DocumentKey(KeyModifiers modifiers, Key key, bool inEditor)
    {
        switch (modifiers, key)
        {
            case (Ctrl, Key.Z): Step(undo: true); return true;
            case (Ctrl, Key.Y) or (CtrlShift, Key.Z): Step(undo: false); return true;
            case (Ctrl, Key.A): SelectAllText(); return true;
            case (Ctrl, Key.B): ToggleFormat(RunFormat.Bold); return true;
            case (Ctrl, Key.I): ToggleFormat(RunFormat.Italic); return true;
            case (Ctrl, Key.U): ToggleFormat(RunFormat.Underline); return true;
            case (CtrlShift, Key.OemPeriod) or (Ctrl, Key.OemCloseBrackets): ChangeSize(SizeStep); return true;
            case (CtrlShift, Key.OemComma) or (Ctrl, Key.OemOpenBrackets): ChangeSize(-SizeStep); return true;
            case (Ctrl, Key.L): Align("left"); return true;
            case (Ctrl, Key.E): Align("center"); return true;
            case (Ctrl, Key.R): Align("right"); return true;
            case (Ctrl, Key.J): Align("both"); return true;
            case (CtrlAlt, Key.D0) or (CtrlShift, Key.N): ApplyNamedStyle("Normal"); return true;
            case (CtrlAlt, Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.D5 or Key.D6): ApplyNamedStyle($"Heading {key - Key.D0}"); return true;
            case (CtrlShift, Key.L) or (CtrlShift, Key.D8): ToggleList(ListKind.Bullet); return true;
            case (CtrlShift, Key.D7): ToggleList(ListKind.Number); return true;
            case (AltShift, Key.Right): MoveInList(1); return true;
            case (AltShift, Key.Left): MoveInList(-1); return true;
        }
        return inEditor && EditorKey(modifiers, key);
    }

    /// <summary>Editing and clipboard keys in the text.</summary>
    private bool EditorKey(KeyModifiers modifiers, Key key)
    {
        var caret = Editor.Caret;
        var inList = _formats.ElementAtOrDefault(caret.Paragraph)?.List is not null;
        var byWord = (modifiers & KeyModifiers.Control) != 0;
        switch (modifiers, key)
        {
            case (Ctrl, Key.C) or (Ctrl, Key.Insert): _ = Run("Couldn't copy", "Try again.", CopySelection); return true;
            case (Ctrl, Key.X): _ = Run("Couldn't cut", "Try again.", CutSelection); return true;
            case (Shift, Key.Delete) when Editor.HasSelection: _ = Run("Couldn't cut", "Try again.", CutSelection); return true;
            case (Ctrl, Key.V) or (CtrlShift, Key.V) or (Shift, Key.Insert): _ = Run("Couldn't paste", "Try again.", PasteFromClipboard); return true;
            case (NoModifier, Key.Enter): SplitAtCaret(); return true;
            case (Shift, Key.Enter): ReplaceSelection("\n", literal: true); return true;
            case (Ctrl, Key.Enter): InsertPageBreak(); return true;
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
