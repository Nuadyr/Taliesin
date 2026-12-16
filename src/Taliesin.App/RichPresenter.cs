using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Utilities;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>Draws each stretch of a paragraph with its own formatting, while the text box still edits plain text.</summary>
public sealed class RichPresenter : TextPresenter
{
    private const double DipsPerHalfPoint = 2.0 / 3.0;
    private static readonly Color DarkPage = Color.Parse("#1A1A1D");

    public RichPresenter()
    {
        DataContextChanged += (_, _) => InvalidateTextLayout();
        ActualThemeVariantChanged += (_, _) => InvalidateTextLayout();
    }

    protected override TextLayout CreateTextLayout()
    {
        var plain = base.CreateTextLayout();
        if (DataContext is not ParagraphItem { Spans.Count: > 0 } item || !string.IsNullOrEmpty(PreeditText)) return plain;

        var length = Text?.Length ?? 0;
        var from = Math.Min(SelectionStart, SelectionEnd);
        var to = Math.Max(SelectionStart, SelectionEnd);
        var overrides = new List<ValueSpan<TextRunProperties>>();
        foreach (var span in item.Spans)
        {
            var end = Math.Min(span.Start + span.Length, length);
            // Cut at the selection's ends so selected text takes the selection colour.
            int[] cuts = [span.Start, Math.Clamp(from, span.Start, Math.Max(span.Start, end)), Math.Clamp(to, span.Start, Math.Max(span.Start, end)), end];
            for (var i = 0; i < 3; i++)
                if (cuts[i + 1] > cuts[i])
                    overrides.Add(new ValueSpan<TextRunProperties>(cuts[i], cuts[i + 1] - cuts[i], Look(span, i == 1 && ShowSelectionHighlight)));
        }

        var layout = new TextLayout(Text, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, Foreground,
            TextAlignment, TextWrapping, flowDirection: FlowDirection, maxWidth: plain.MaxWidth, maxHeight: plain.MaxHeight,
            lineHeight: LineHeight, letterSpacing: LetterSpacing, textStyleOverrides: overrides);
        plain.Dispose();
        return layout;
    }

    private GenericTextRunProperties Look(TextSpan span, bool selected)
    {
        var typeface = new Typeface(
            span.Font.Length > 0 ? new FontFamily(span.Font) : FontFamily,
            span.Italic ? FontStyle.Italic : FontStyle.Normal,
            span.Bold ? FontWeight.Bold : FontWeight.Normal);
        var highlight = HighlightColour(span.Highlight);
        return new GenericTextRunProperties(
            typeface,
            span.HalfPoints is { } half ? half * DipsPerHalfPoint : FontSize,
            span.Underline ? TextDecorations.Underline : null,
            selected && SelectionForegroundBrush is { } chosen ? chosen : Ink(span.Colour, highlight),
            selected || highlight is not { } back ? null : new SolidColorBrush(back));
    }

    private IBrush? Ink(string colour, Color? highlight)
    {
        if (!Color.TryParse($"#{colour}", out var ink))
            return highlight is { } back ? (Luminance(back) > 0.18 ? Brushes.Black : Brushes.White) : Foreground;
        // In the dark theme, lighten a dark colour until it can be read; the file keeps the saved colour.
        if (highlight is null && ActualThemeVariant == ThemeVariant.Dark)
            for (var i = 0; i < 20 && (Luminance(ink) + 0.05) / (Luminance(DarkPage) + 0.05) < 4.5; i++)
                ink = Color.FromRgb(Lift(ink.R), Lift(ink.G), Lift(ink.B));
        return new SolidColorBrush(ink);
    }

    private static byte Lift(byte value) => (byte)(value + Math.Ceiling((255 - value) * 0.15));

    private static double Luminance(Color c)
    {
        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }

    private static Color? HighlightColour(string? name) => name switch
    {
        "yellow" => Color.Parse("#FFFF00"), "green" => Color.Parse("#00FF00"), "cyan" => Color.Parse("#00FFFF"),
        "magenta" => Color.Parse("#FF00FF"), "blue" => Color.Parse("#0000FF"), "red" => Color.Parse("#FF0000"),
        "darkBlue" => Color.Parse("#000080"), "darkCyan" => Color.Parse("#008080"), "darkGreen" => Color.Parse("#008000"),
        "darkMagenta" => Color.Parse("#800080"), "darkRed" => Color.Parse("#800000"), "darkYellow" => Color.Parse("#808000"),
        "darkGray" => Color.Parse("#808080"), "lightGray" => Color.Parse("#C0C0C0"), "black" => Colors.Black, "white" => Colors.White,
        _ => null
    };
}
