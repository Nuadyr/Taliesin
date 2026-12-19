using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Taliesin.Core;

namespace Taliesin.App;

// Changing the text: typing, deleting, splitting and joining paragraphs, the clipboard, and find and replace.
// The editor holds the caret and selection; every change to the text goes through the document from here.
public partial class MainWindow
{
    private const string CantChange = "Can't change this selection. Something other than plain text is in it.";

    private int Clamped(int index) => Math.Clamp(index, 0, Math.Max(0, Editor.Count - 1));

    private bool InDocument => FocusManager?.GetFocusedElement() is DocumentEditor;

    /// <summary>Typed text, which takes the formatting waiting for it, if any, and otherwise the look of the text before it.</summary>
    private void TypeText(string text)
    {
        if (_document is null || Editor.Count == 0) return;
        var caret = Editor.Caret;
        if (_pending is { } next && !Editor.HasSelection && next.Index == caret.Paragraph && next.Caret == caret.Offset) TypeFormatted(text, next);
        else ReplaceSelection(text, literal: true, typing: true);
    }

    private void TypeFormatted(string text, PendingFormat next)
    {
        var index = next.Index;
        _document!.ReplaceText(index, next.Caret, 0, text);
        var end = next.Caret + text.Length;
        foreach (var (kind, on) in next.Toggles) _document.SetFormat(index, next.Caret, end, kind, on);
        foreach (var change in next.Changes.Values) change(index, next.Caret, end);
        if (next.SizeDelta != 0) _document.ChangeFontSize(index, next.Caret, end, next.SizeDelta);
        StructureChanged();
        ShowParagraphs(index, end);
    }

    /// <summary>
    /// Replaces the selection (or inserts at the caret) with text. With <paramref name="literal"/> the text goes in as it is, a
    /// line break being a line break; otherwise each line break starts a new paragraph, as when pasting.
    /// </summary>
    private bool ReplaceSelection(string text, bool literal, bool typing = false)
    {
        if (_document is null || Editor.Count == 0) return false;
        var start = Editor.Start;
        var end = Editor.End;
        if (start == end && text.Length == 0) return true;
        var document = _document;
        if (start.Paragraph == end.Paragraph && (literal || !text.Contains('\n') && !text.Contains('\r')))
        {
            document.ReplaceText(start.Paragraph, start.Offset, end.Offset - start.Offset, text);
            if (typing) OnTextEdited(start.Paragraph);
            else StructureChanged();
            Refresh(start.Paragraph, new DocumentPosition(start.Paragraph, start.Offset + text.Length));
            return true;
        }
        if (!CutSelectionFromDocument(out var at)) return false;
        var landed = at;
        if (text.Length > 0)
        {
            if (literal)
            {
                document.ReplaceText(at.Paragraph, at.Offset, 0, text);
                landed = at with { Offset = at.Offset + text.Length };
            }
            else
            {
                var (paragraph, offset) = document.InsertText(at.Paragraph, at.Offset, 0, text);
                landed = new DocumentPosition(paragraph, offset);
            }
        }
        StructureChanged();
        ShowParagraphs(landed.Paragraph, landed.Offset);
        return true;
    }

    /// <summary>Removes the selected text from the document, without redrawing. Says why, and returns false, when it can't be done.</summary>
    private bool CutSelectionFromDocument(out DocumentPosition at)
    {
        at = Editor.HasSelection ? Editor.Start : Editor.Caret;
        if (!Editor.HasSelection) return true;
        if (_document!.DeleteRange(Editor.Start.Paragraph, Editor.Start.Offset, Editor.End.Paragraph, Editor.End.Offset)) return true;
        Status.Text = CantChange;
        return false;
    }

    /// <summary>Draws one paragraph again after its text changed, and puts the caret where the edit left it.</summary>
    private void Refresh(int paragraph, DocumentPosition caret)
    {
        var document = _document!;
        Editor.Replace(paragraph, Editor[paragraph].WithText(document.ParagraphText(paragraph), document.Spans(paragraph)));
        Editor.SetCaret(caret);
    }

    // ---- Deleting ----

    /// <summary>Backspace: the selection, else the character or word before the caret. At the start of a paragraph see <see cref="BackspaceAtStart"/>.</summary>
    private void Backspace(bool byWord)
    {
        if (_document is null || Editor.Count == 0) return;
        if (Editor.HasSelection)
        {
            ReplaceSelection(string.Empty, literal: true);
            return;
        }
        var caret = Editor.Caret;
        if (caret.Offset == 0)
        {
            BackspaceAtStart(caret.Paragraph);
            return;
        }
        DeleteBetween(Editor.Step(caret, backwards: true, byWord), caret);
    }

    /// <summary>The Delete key: the selection, else the character or word after the caret. At the end of a paragraph see <see cref="DeleteAtEnd"/>.</summary>
    private void DeleteForward(bool byWord)
    {
        if (_document is null || Editor.Count == 0) return;
        if (Editor.HasSelection)
        {
            ReplaceSelection(string.Empty, literal: true);
            return;
        }
        var caret = Editor.Caret;
        if (caret.Offset >= Editor.LengthOf(caret.Paragraph))
        {
            DeleteAtEnd(caret.Paragraph);
            return;
        }
        DeleteBetween(caret, Editor.Step(caret, backwards: false, byWord));
    }

    private void DeleteBetween(DocumentPosition from, DocumentPosition to)
    {
        _document!.ReplaceText(from.Paragraph, from.Offset, to.Offset - from.Offset, string.Empty);
        OnTextEdited(from.Paragraph);
        Refresh(from.Paragraph, from);
    }

    /// <summary>Backspace at the start of a paragraph takes away, in turn, its list marker, its page break, then the break between paragraphs.</summary>
    private void BackspaceAtStart(int index)
    {
        var format = _formats.ElementAtOrDefault(index);
        if (format?.List is not null)
        {
            _document!.SetList([index], ListKind.None);
            StructureChanged();
            ShowParagraphs(index, 0);
            Status.Text = "Taken out of the list.";
        }
        else if (format?.PageBreakBefore == true) RemovePageBreak(index, index, 0);
        else if (index > 0) Join(index, index - 1);
    }

    /// <summary>Delete at the end of a paragraph removes a page break that follows it, else joins the next paragraph on.</summary>
    private void DeleteAtEnd(int index)
    {
        var next = index + 1;
        if (next >= _formats.Count) return;
        if (_formats[next].PageBreakBefore) RemovePageBreak(next, index, int.MaxValue);
        else Join(next, index);
    }

    private void RemovePageBreak(int index, int caretParagraph, int caret)
    {
        _document!.SetPageBreakBefore(index, false);
        StructureChanged();
        ShowParagraphs(caretParagraph, Math.Min(caret, _document.ParagraphText(caretParagraph).Length));
        Status.Text = "Page break removed.";
    }

    private void Join(int index, int into)
    {
        if (_document!.MergeWithPrevious(index) is { } joinAt)
        {
            StructureChanged();
            ShowParagraphs(into, joinAt);
            Status.Text = "Paragraphs joined.";
        }
        else Status.Text = "Can't join these paragraphs. Something other than plain text is in the way.";
    }

    // ---- Splitting ----

    /// <summary>
    /// Enter: splits the paragraph, first removing any selection. On an empty list item it moves out a level, or ends the list
    /// from the first level. At the end of a heading the new paragraph gets the style that follows it.
    /// </summary>
    private void SplitAtCaret()
    {
        if (_document is null || Editor.Count == 0) return;
        var caret = Editor.Caret;
        if (!Editor.HasSelection && Editor.LengthOf(caret.Paragraph) == 0 && _formats.ElementAtOrDefault(caret.Paragraph)?.List is { } list)
        {
            if (list.Level > 0) _document.ChangeListLevel([caret.Paragraph], -1);
            else _document.SetList([caret.Paragraph], ListKind.None);
            StructureChanged();
            ShowParagraphs(caret.Paragraph, 0);
            Status.Text = list.Level > 0 ? "Moved out one level." : "List ended.";
            return;
        }
        if (!SplitAt(out var at)) return;
        StructureChanged();
        ShowParagraphs(at.Paragraph + 1, 0);
        Status.Text = "New paragraph.";
    }

    /// <summary>Ctrl+Enter: what follows the caret starts on a new page.</summary>
    private void InsertPageBreak()
    {
        if (_document is null || Editor.Count == 0 || !SplitAt(out var at)) return;
        _document.SetPageBreakBefore(at.Paragraph + 1, true);
        StructureChanged();
        ShowParagraphs(at.Paragraph + 1, 0);
        Status.Text = "Page break added.";
    }

    private bool SplitAt(out DocumentPosition at)
    {
        if (!CutSelectionFromDocument(out at)) return false;
        var document = _document!;
        var atEnd = at.Offset >= document.ParagraphText(at.Paragraph).Length;
        document.SplitParagraph(at.Paragraph, at.Offset);
        if (atEnd) document.ApplyNextStyle(at.Paragraph + 1);
        return true;
    }

    // ---- Undo and redo ----

    private void Step(bool undo)
    {
        if (_history is null) return;
        var caret = Editor.Caret;
        _lastTyped = NoParagraph;
        var moved = undo ? _history.Undo() : _history.Redo();
        if (!moved)
        {
            Status.Text = undo ? "Nothing to undo." : "Nothing to redo.";
            return;
        }
        ShowParagraphs(caret.Paragraph, caret.Offset);
        Status.Text = undo ? "Undone." : "Redone.";
        UpdateTitle();
    }

    // ---- Clipboard ----

    private async Task CopySelection()
    {
        if (!Editor.HasSelection || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(Editor.SelectedText);
        Status.Text = "Copied.";
    }

    private async Task CutSelection()
    {
        if (!Editor.HasSelection) return;
        await CopySelection();
        ReplaceSelection(string.Empty, literal: true);
    }

    private async Task PasteFromClipboard()
    {
        var text = Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
        if (!string.IsNullOrEmpty(text)) PasteText(text);
    }

    /// <summary>Pastes text over the selection. Line breaks in it become new paragraphs.</summary>
    public void PasteText(string text)
    {
        var before = Editor.Start.Paragraph;
        if (ReplaceSelection(text, literal: false)) Status.Text = Editor.Caret.Paragraph > before ? "Pasted. New paragraphs added." : "Pasted.";
    }

    /// <summary>Selects the whole document.</summary>
    public void SelectAllText()
    {
        Editor.SelectAll();
        Editor.Focus();
    }

    // ---- Right-click menu ----

    private MenuFlyout BuildDocumentMenu()
    {
        var menu = new MenuFlyout();
        MenuItem Add(string header, Key key, Action action)
        {
            var item = new MenuItem { Header = header, InputGesture = new KeyGesture(key, KeyModifiers.Control) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        Add("Undo", Key.Z, () => Step(undo: true));
        Add("Redo", Key.Y, () => Step(undo: false));
        menu.Items.Add(new Separator());
        var cut = Add("Cut", Key.X, () => _ = Run("Couldn't cut", "Try again.", CutSelection));
        var copy = Add("Copy", Key.C, () => _ = Run("Couldn't copy", "Try again.", CopySelection));
        Add("Paste", Key.V, () => _ = Run("Couldn't paste", "Try again.", PasteFromClipboard));
        menu.Items.Add(new Separator());
        Add("Select all", Key.A, SelectAllText);
        menu.Opening += (_, _) => cut.IsEnabled = copy.IsEnabled = Editor.HasSelection;
        return menu;
    }

    // ---- Find and replace ----

    private bool MatchCaseOn => MatchCase.IsChecked == true;

    private bool InFindBar => FocusManager?.GetFocusedElement() is Visual focused && FindBar.IsVisualAncestorOf(focused);

    private void OpenFind(bool replace)
    {
        if (Editor.HasSelection && Editor.Start.Paragraph == Editor.End.Paragraph)
        {
            var picked = Editor.SelectedText;
            if (!picked.Contains('\n') && !picked.Contains('\t')) FindBox.Text = picked;
        }
        FindBar.IsVisible = true;
        var target = replace ? ReplaceBox : FindBox;
        target.Focus();
        target.SelectAll();
    }

    private void OnFindButton(object? sender, RoutedEventArgs e) => OpenFind(false);

    private void OnCloseFind(object? sender, RoutedEventArgs e)
    {
        FindBar.IsVisible = false;
        Editor.Focus();
    }

    private void OnFindNext(object? sender, RoutedEventArgs e) => FindNext(false);

    private void OnFindPrevious(object? sender, RoutedEventArgs e) => FindNext(true);

    private void OnReplace(object? sender, RoutedEventArgs e) => ReplaceCurrent();

    private void OnReplaceAll(object? sender, RoutedEventArgs e) => ReplaceAllMatches();

    /// <summary>Selects the next (or previous) match in the document, wrapping round.</summary>
    public bool FindNext(bool backwards)
    {
        if (_document is null) return false;
        if (FindBox.Text is not { Length: > 0 } needle)
        {
            Status.Text = "Type something to find.";
            return false;
        }
        var from = !Editor.HasSelection ? Editor.Caret : backwards ? Editor.Start : Editor.End;
        if (_document.Find(needle, MatchCaseOn, from.Paragraph, from.Offset, backwards) is not { } hit)
        {
            Status.Text = $"Nothing found for \"{needle}\".";
            return false;
        }
        Editor.Select(new DocumentPosition(hit.Paragraph, hit.Start), new DocumentPosition(hit.Paragraph, hit.Start + needle.Length));
        // From the find bar, focus stays there, so pressing Enter again finds the next match instead of editing the text.
        if (!InFindBar) Editor.Focus();
        var total = _document.CountMatches(needle, MatchCaseOn);
        Status.Text = total == 1 ? "1 match." : $"{total} matches.";
        return true;
    }

    /// <summary>Replaces the selected match, then moves on to the next. If nothing is selected it just finds the first match.</summary>
    public void ReplaceCurrent()
    {
        if (_document is null || FindBox.Text is not { Length: > 0 } needle) return;
        if (Editor.HasSelection && Editor.Start.Paragraph == Editor.End.Paragraph)
        {
            var comparison = MatchCaseOn ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (string.Equals(Editor.SelectedText, needle, comparison))
            {
                var start = Editor.Start;
                var replacement = ReplaceBox.Text ?? string.Empty;
                _document.ReplaceText(start.Paragraph, start.Offset, needle.Length, replacement);
                StructureChanged();
                ShowParagraphs(start.Paragraph, start.Offset + replacement.Length, focus: !InFindBar);
                if (!FindNext(false)) Status.Text = "Replaced. No more matches.";
                return;
            }
        }
        FindNext(false);
    }

    public int ReplaceAllMatches()
    {
        if (_document is null || FindBox.Text is not { Length: > 0 } needle) return 0;
        var count = _document.ReplaceAll(needle, ReplaceBox.Text ?? string.Empty, MatchCaseOn);
        if (count == 0)
        {
            Status.Text = $"Nothing found for \"{needle}\".";
            return 0;
        }
        StructureChanged();
        ShowParagraphs();
        Status.Text = count == 1 ? "Replaced 1 match." : $"Replaced {count} matches.";
        return count;
    }
}
