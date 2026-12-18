using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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
        RememberSelection();
        var box = e.Source as TextBox;
        var inFindBar = box is not null && box.DataContext is not ParagraphItem;
        if (WindowKey(e.KeyModifiers, e.Key)
            || (_document is not null && (SharedKey(e.KeyModifiers, e.Key, box)
                || (inFindBar ? FindBarKey(e.KeyModifiers, e.Key, box) : DocumentKey(e.KeyModifiers, e.Key, box)))))
            e.Handled = true;
    }

    /// <summary>Keys that work with or without a document. Ctrl+N, O, S and Shift+S are set on their buttons.</summary>
    private bool WindowKey(KeyModifiers modifiers, Key key)
    {
        switch (modifiers, key)
        {
            case (Ctrl, Key.W) or (Ctrl, Key.Q): Close(); return true;
            case (NoModifier, Key.F12) when _document is not null: OnSaveAs(null, new RoutedEventArgs()); return true;
            case (NoModifier, Key.F6) or (Shift, Key.F6): SwitchPane(); return true;
            default: return false;
        }
    }

    /// <summary>Keys that work from the document, the ribbon and the find bar alike.</summary>
    private bool SharedKey(KeyModifiers modifiers, Key key, TextBox? box)
    {
        switch (modifiers, key)
        {
            case (CtrlAltShift, Key.H): _ = Run("Couldn't open version history", "Try again.", OpenHistory); return true;
            case (Ctrl, Key.F): OpenFind(false, box); return true;
            case (Ctrl, Key.H): OpenFind(true, box); return true;
            case (NoModifier, Key.F3) or (Ctrl, Key.G): FindAgain(false, box); return true;
            case (Shift, Key.F3) or (CtrlShift, Key.G): FindAgain(true, box); return true;
            case (NoModifier, Key.Escape) when box is not null && FindBar.IsVisible && !_allSelected: OnCloseFind(null, new RoutedEventArgs()); return true;
            default: return false;
        }
    }

    private void FindAgain(bool backwards, TextBox? box)
    {
        if (string.IsNullOrEmpty(FindBox.Text)) OpenFind(false, box);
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

    /// <summary>Keys for the document. <paramref name="box"/> is null when a ribbon control has focus.</summary>
    private bool DocumentKey(KeyModifiers modifiers, Key key, TextBox? box)
    {
        switch (modifiers, key)
        {
            case (Ctrl, Key.Z): Step(undo: true, box); return true;
            case (Ctrl, Key.Y) or (CtrlShift, Key.Z): Step(undo: false, box); return true;
            case (Ctrl, Key.A):
                if (box is null) Boxes().ElementAtOrDefault(_current)?.Focus();
                SelectDocument(true);
                return true;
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
        if (box?.DataContext is not ParagraphItem item) return false;
        return _allSelected ? WholeDocumentKey(modifiers, key, box) : ParagraphKey(modifiers, key, box, item);
    }

    /// <summary>Keys while the whole document is selected. Typed text replaces it (see <see cref="OnPreviewTextInput"/>).</summary>
    private bool WholeDocumentKey(KeyModifiers modifiers, Key key, TextBox box)
    {
        switch (modifiers, key)
        {
            case (Ctrl, Key.C) or (Ctrl, Key.Insert): _ = Run("Couldn't copy", "Try again.", CopyAll); return true;
            case (Ctrl, Key.X) or (Shift, Key.Delete): _ = Run("Couldn't cut", "Try again.", CutAll); return true;
            case (Ctrl, Key.V) or (CtrlShift, Key.V) or (Shift, Key.Insert): _ = Run("Couldn't paste", "Try again.", () => PasteAsync(box)); return true;
            case (_, Key.Back) or (_, Key.Delete): ReplaceDocument(string.Empty); return true;
            case (NoModifier, Key.Enter): ReplaceDocument("\n"); return true;
            case (NoModifier, Key.Tab): ReplaceDocument("\t"); return true;
            case (NoModifier, Key.Escape): SelectDocument(false); return true;
            case (_, Key.Left or Key.Up or Key.Home or Key.PageUp):
                SelectDocument(false);
                MoveTo(0, 0);
                return true;
            case (_, Key.Right or Key.Down or Key.End or Key.PageDown):
                SelectDocument(false);
                MoveTo(int.MaxValue, int.MaxValue);
                return true;
            default: return false;
        }
    }

    /// <summary>Editing and movement keys in a paragraph. Anything not listed is the text box's own (word jumps, Home, End and so on).</summary>
    private bool ParagraphKey(KeyModifiers modifiers, Key key, TextBox box, ParagraphItem item)
    {
        var (_, selected) = SelectionOf(box);
        var atStart = selected == 0 && box.CaretIndex == 0;
        var atEnd = selected == 0 && box.CaretIndex == (box.Text?.Length ?? 0);
        var inList = _formats.ElementAtOrDefault(item.Index)?.List is not null;
        switch (modifiers, key)
        {
            case (CtrlShift, Key.V): box.Paste(); return true;
            case (Shift, Key.Delete) when selected > 0: box.Cut(); return true;
            case (NoModifier, Key.Enter): SplitAtCaret(item, box); return true;
            case (Shift, Key.Enter): InsertAtSelection(item, box, "\n"); return true;
            case (Ctrl, Key.Enter): InsertPageBreak(item, box); return true;
            case (NoModifier, Key.Tab):
                if (inList && atStart) MoveInList(1);
                else InsertAtSelection(item, box, "\t");
                return true;
            case (Shift, Key.Tab):
                if (inList) MoveInList(-1);
                return true;
            case (NoModifier or Shift or Ctrl, Key.Back) when atStart: BackspaceAtStart(item); return true;
            case (NoModifier or Ctrl, Key.Delete) when atEnd && item.Index + 1 < _formats.Count: DeleteAtEnd(item); return true;
            case (Ctrl, Key.Home): MoveTo(0, 0); return true;
            case (Ctrl, Key.End): MoveTo(int.MaxValue, int.MaxValue); return true;
            case (Ctrl, Key.Up): MoveTo(box.CaretIndex > 0 ? item.Index : item.Index - 1, 0); return true;
            case (Ctrl, Key.Down):
                if (item.Index + 1 < _formats.Count) MoveTo(item.Index + 1, 0);
                else MoveTo(item.Index, int.MaxValue);
                return true;
            case (NoModifier, Key.PageUp): MovePage(item.Index, -1); return true;
            case (NoModifier, Key.PageDown): MovePage(item.Index, 1); return true;
            default: return false;
        }
    }

    private static (int Start, int Length) SelectionOf(TextBox box)
    {
        var length = Math.Abs(box.SelectionEnd - box.SelectionStart);
        return (length == 0 ? box.CaretIndex : Math.Min(box.SelectionStart, box.SelectionEnd), length);
    }

    private void OnPreviewTextInput(object? sender, TextInputEventArgs e)
    {
        if (_document is null || string.IsNullOrEmpty(e.Text)) return;
        if (e.Source is not TextBox { DataContext: ParagraphItem item } box) return;
        if (_allSelected) ReplaceDocument(e.Text);
        else if (_pending is { } next && next.Index == item.Index && next.Caret == box.CaretIndex) TypeFormatted(box, e.Text, next);
        else return;
        e.Handled = true;
    }

    // ---- Moving between paragraphs ----

    /// <summary>
    /// The arrow keys carry on into the next paragraph. This sees only the presses a text box didn't use,
    /// which is when the caret is already at its first or last line, or at either end.
    /// </summary>
    private void OnCaretAtEdge(object? sender, KeyEventArgs e)
    {
        if (_allSelected || e.Source is not TextBox { DataContext: ParagraphItem item } box) return;
        var (modifiers, key) = (e.KeyModifiers, e.Key);
        var sideways = key is Key.Left or Key.Right && modifiers is NoModifier or Ctrl;
        var upOrDown = key is Key.Up or Key.Down && modifiers == NoModifier;
        if (!sideways && !upOrDown) return;
        e.Handled = true;
        var back = key is Key.Left or Key.Up;
        var (start, selected) = SelectionOf(box);
        if (selected > 0)
        {
            // An arrow key first drops the selection, leaving the caret at that end of it.
            box.CaretIndex = back ? start : start + selected;
            box.Select(box.CaretIndex, box.CaretIndex);
            return;
        }
        var other = item.Index + (back ? -1 : 1);
        if (other < 0 || other >= _formats.Count) return;
        if (upOrDown) MoveLine(box, other, lastLine: back);
        else MoveTo(other, back ? int.MaxValue : 0);
    }

    /// <summary>Puts the caret in a paragraph. An index or offset past the end means the last one.</summary>
    private void MoveTo(int index, int caret)
    {
        var boxes = Boxes();
        if (boxes.Count == 0) return;
        var target = boxes[Math.Clamp(index, 0, boxes.Count - 1)];
        target.Focus();
        var at = Math.Clamp(caret, 0, target.Text?.Length ?? 0);
        target.CaretIndex = at;
        target.Select(at, at);
        target.BringIntoView();
    }

    /// <summary>Moves up or down into another paragraph, keeping the caret as near as possible to where it was across the page.</summary>
    private void MoveLine(TextBox from, int index, bool lastLine)
    {
        var to = Boxes().ElementAtOrDefault(index);
        var here = from.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
        var there = to?.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
        if (here is null || there is null)
        {
            MoveTo(index, lastLine ? int.MaxValue : 0);
            return;
        }
        var caret = here.TextLayout.HitTestTextPosition(from.CaretIndex);
        var x = here.TranslatePoint(new Point(caret.X, 0), there)?.X ?? caret.X;
        var lines = there.TextLayout.TextLines;
        var y = (lastLine ? lines.Take(lines.Count - 1).Sum(line => line.Height) : 0) + 1;
        var hit = there.TextLayout.HitTestPoint(new Point(x, y)).CharacterHit;
        MoveTo(index, hit.FirstCharacterIndex + hit.TrailingLength);
    }

    /// <summary>Page Up and Page Down: moves the caret about a screenful of paragraphs.</summary>
    private void MovePage(int index, int step)
    {
        var boxes = Boxes();
        var height = DocumentScroll.Viewport.Height;
        var target = index;
        while (height > 0 && target + step >= 0 && target + step < boxes.Count)
        {
            target += step;
            height -= boxes[target].Bounds.Height;
        }
        var atEdge = target == index && step > 0;
        MoveTo(target, atEdge ? int.MaxValue : 0);
    }

    /// <summary>F6: moves between the document and the ribbon, since Tab types a tab in the document.</summary>
    private void SwitchPane()
    {
        if (InDocument) (RibbonTabs.SelectedItem as TabItem)?.Focus(NavigationMethod.Tab);
        else Boxes().ElementAtOrDefault(_current)?.Focus();
    }

    // ---- Right-click menu ----

    private MenuFlyout DocumentMenu(TextBox box)
    {
        var menu = new MenuFlyout();
        MenuItem Add(string header, Key key, Action action)
        {
            var item = new MenuItem { Header = header, InputGesture = new KeyGesture(key, Ctrl) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        Add("Undo", Key.Z, () => Step(undo: true, box));
        Add("Redo", Key.Y, () => Step(undo: false, box));
        menu.Items.Add(new Separator());
        var cut = Add("Cut", Key.X, () =>
        {
            if (_allSelected) _ = Run("Couldn't cut", "Try again.", CutAll);
            else box.Cut();
        });
        var copy = Add("Copy", Key.C, () =>
        {
            if (_allSelected) _ = Run("Couldn't copy", "Try again.", CopyAll);
            else box.Copy();
        });
        Add("Paste", Key.V, box.Paste);
        menu.Items.Add(new Separator());
        Add("Select all", Key.A, () => SelectDocument(true));
        menu.Opening += (_, _) => cut.IsEnabled = copy.IsEnabled = _allSelected || box.SelectionStart != box.SelectionEnd;
        return menu;
    }
}
