using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Taliesin.Core;

namespace Taliesin.App;

// Text formatting and page layout.
public partial class MainWindow
{
    private const int TwipsPerDip = 15;
    private const int SizeStep = 2;
    private const int PaperTolerance = 30;
    private static readonly (int Width, int Height)[] Papers = [(12240, 15840), (11906, 16838), (12240, 20160)];
    private static readonly int[] MarginSizes = [1440, 720, 1080, 2160];
    private bool _updatingPage;

    /// <summary>Runs a formatting shortcut. Returns true when the key was one (Ctrl+B, I, U, L, E, R, J, [ and ]).</summary>
    private bool FormatKey(Key key, bool shift)
    {
        switch (key)
        {
            case Key.B: ToggleFormat(RunFormat.Bold); return true;
            case Key.I: ToggleFormat(RunFormat.Italic); return true;
            case Key.U: ToggleFormat(RunFormat.Underline); return true;
            case Key.OemCloseBrackets: ChangeSize(SizeStep); return true;
            case Key.OemOpenBrackets: ChangeSize(-SizeStep); return true;
            case Key.L: Align("left"); return true;
            case Key.E: Align("center"); return true;
            case Key.R: Align("right"); return true;
            case Key.J: Align("both"); return true;
            default: return false;
        }
    }

    private void OnBold(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Bold);
    private void OnItalic(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Italic);
    private void OnUnderline(object? sender, RoutedEventArgs e) => ToggleFormat(RunFormat.Underline);
    private void OnLarger(object? sender, RoutedEventArgs e) => ChangeSize(SizeStep);
    private void OnSmaller(object? sender, RoutedEventArgs e) => ChangeSize(-SizeStep);
    private void OnAlignLeft(object? sender, RoutedEventArgs e) => Align("left");
    private void OnAlignCenter(object? sender, RoutedEventArgs e) => Align("center");
    private void OnAlignRight(object? sender, RoutedEventArgs e) => Align("right");
    private void OnAlignJustify(object? sender, RoutedEventArgs e) => Align("both");

    /// <summary>The ranges to format: every paragraph when the whole document is selected, else the selection, else the current paragraph.</summary>
    private List<(int Index, int Start, int End, bool Selected)> FormatTargets()
    {
        var texts = _document!.Paragraphs();
        if (_allSelected) return texts.Select((text, at) => (at, 0, text.Length, false)).ToList();
        var index = Clamped(_current);
        var length = texts[index].Length;
        var box = Boxes().ElementAtOrDefault(index);
        if (box is not null && box.SelectionStart != box.SelectionEnd)
        {
            var start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), default, length);
            var end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), start, length);
            return [(index, start, end, true)];
        }
        return [(index, 0, length, false)];
    }

    /// <summary>Re-draws after a formatting change, keeping the selection the person had.</summary>
    private void AfterFormatting(List<(int Index, int Start, int End, bool Selected)> targets, string message)
    {
        var all = _allSelected;
        var first = targets[0];
        StructureChanged();
        ShowParagraphs(first.Index, first.End);
        if (all) SelectDocument(true);
        else if (first.Selected) Boxes().ElementAtOrDefault(first.Index)?.Select(first.Start, first.End);
        Status.Text = message;
    }

    private static string Scope(List<(int Index, int Start, int End, bool Selected)> targets) =>
        targets.Count > 1 ? "the whole document" : targets[0].Selected ? "the selection" : "the paragraph";

    public void ToggleFormat(RunFormat kind)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        var work = targets.Where(t => t.End > t.Start).ToList();
        if (work.Count == default)
        {
            Status.Text = "There is no text to format here.";
            return;
        }
        var on = !work.All(t => _document.IsFormatted(t.Index, t.Start, t.End, kind));
        foreach (var t in work) _document.SetFormat(t.Index, t.Start, t.End, kind, on);
        AfterFormatting(targets, $"{kind} {(on ? "on" : "off")} for {Scope(targets)}.");
    }

    public void ChangeSize(int deltaHalfPoints)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        var work = targets.Where(t => t.End > t.Start).ToList();
        if (work.Count == default)
        {
            Status.Text = "There is no text to format here.";
            return;
        }
        foreach (var t in work) _document.ChangeFontSize(t.Index, t.Start, t.End, deltaHalfPoints);
        AfterFormatting(targets, $"Text {(deltaHalfPoints > default(int) ? "larger" : "smaller")} for {Scope(targets)}.");
    }

    public void Align(string align)
    {
        if (_document is null) return;
        var targets = FormatTargets();
        foreach (var t in targets) _document.SetAlignment(t.Index, align);
        AfterFormatting(targets, $"Aligned {(align == "both" ? "justified" : align)}.");
    }

    // ---- Page layout ----

    private void OnPageButton(object? sender, RoutedEventArgs e) => PageBar.IsVisible = !PageBar.IsVisible;

    /// <summary>Sizes the on-screen page and fills in the page setup choices from the document.</summary>
    private void RefreshPage()
    {
        if (_document is null) return;
        var page = _document.GetPage();
        PageBorder.MaxWidth = Math.Max(TwipsPerDip, page.Width) / (double)TwipsPerDip;
        PageBorder.Padding = new Thickness(
            Math.Max(0, page.Left) / (double)TwipsPerDip, Math.Max(0, page.Top) / (double)TwipsPerDip,
            Math.Max(0, page.Right) / (double)TwipsPerDip, Math.Max(0, page.Bottom) / (double)TwipsPerDip);
        _updatingPage = true;
        try
        {
            var shortSide = Math.Min(page.Width, page.Height);
            var longSide = Math.Max(page.Width, page.Height);
            PaperBox.SelectedIndex = Array.FindIndex(Papers, p => Math.Abs(p.Width - shortSide) <= PaperTolerance && Math.Abs(p.Height - longSide) <= PaperTolerance);
            OrientationBox.SelectedIndex = page.Landscape ? 1 : 0;
            MarginBox.SelectedIndex = Array.FindIndex(MarginSizes, m =>
                Math.Abs(m - page.Top) <= PaperTolerance && Math.Abs(m - page.Right) <= PaperTolerance &&
                Math.Abs(m - page.Bottom) <= PaperTolerance && Math.Abs(m - page.Left) <= PaperTolerance);
        }
        finally
        {
            _updatingPage = false;
        }
    }

    private void OnPageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingPage || _document is null) return;
        var current = _document.GetPage();
        var paper = PaperBox.SelectedIndex;
        var (width, height) = paper >= default(int) ? Papers[paper] : (Math.Min(current.Width, current.Height), Math.Max(current.Width, current.Height));
        var landscape = OrientationBox.SelectedIndex < default(int) ? current.Landscape : OrientationBox.SelectedIndex == 1;
        int? margin = MarginBox.SelectedIndex >= default(int) ? MarginSizes[MarginBox.SelectedIndex] : null;
        var next = new PageSetup(
            landscape ? height : width, landscape ? width : height,
            margin ?? current.Top, margin ?? current.Right, margin ?? current.Bottom, margin ?? current.Left);
        if (next == current) return;
        _document.SetPage(next);
        StructureChanged();
        RefreshPage();
        Status.Text = "Page layout changed.";
    }
}
