using Avalonia;
using Avalonia.Media;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>One paragraph as the editor draws it: its text, its look as a whole, and how each stretch of it is formatted.</summary>
public sealed class ParagraphItem(int index, string text, ParagraphFormat format, IReadOnlyList<TextSpan>? spans = null)
{
    private const double DefaultSize = 16;
    private const double DipsPerHalfPoint = 2.0 / 3.0;
    private const double DipsPerTwip = 1.0 / 15;
    private const double MinimumMarkerWidth = 24;
    private const string NormalName = "Normal";

    public int Index => index;

    /// <summary>How each stretch of the text is drawn.</summary>
    public IReadOnlyList<TextSpan> Spans { get; } = spans ?? format.Spans ?? [];

    public TextAlignment Align { get; } = format.Align switch
    {
        "center" => TextAlignment.Center,
        "right" => TextAlignment.Right,
        "both" => TextAlignment.Justify,
        _ => TextAlignment.Left
    };

    public FontWeight Weight { get; } = format.Bold ? FontWeight.Bold : FontWeight.Normal;

    public FontStyle Style { get; } = format.Italic ? FontStyle.Italic : FontStyle.Normal;

    public double Size { get; } = format.HalfPoints is { } half ? half * DipsPerHalfPoint : DefaultSize;

    /// <summary>The font to draw in, or null to keep the editor's own font (no font set, or the paragraph mixes fonts).</summary>
    public FontFamily? Font { get; } = string.IsNullOrEmpty(format.Font) ? null : DocumentFonts.Family(format.Font);

    /// <summary>The text colour to draw in, or null to keep the theme's own (automatic, or the paragraph mixes colours).</summary>
    public IBrush? TextBrush { get; } = BrushFor(format.Colour);

    /// <summary>True when this paragraph starts a new page.</summary>
    public bool HasPageBreak => format.PageBreakBefore;

    public bool HasMarker => format.List is not null;

    public string Marker => format.List?.Text ?? string.Empty;

    /// <summary>Room for the marker: the list's hanging indent, but never too narrow to hold it.</summary>
    public double MarkerWidth => Math.Max(MinimumMarkerWidth, (format.List?.HangingTwips ?? default) * DipsPerTwip);

    /// <summary>Space to the left of a list item's marker, so nested items sit further in.</summary>
    public Thickness Indent => new(Math.Max(default, ((format.List?.LeftTwips ?? default) * DipsPerTwip) - MarkerWidth), default, default, default);

    /// <summary>What a screen reader says for this paragraph: its style, and where it is in a list.</summary>
    public string Label
    {
        get
        {
            var name = format.StyleName == NormalName ? "Paragraph" : format.StyleName;
            if (format.PageBreakBefore) name = $"After a page break, {name}";
            if (format.List is not { } list) return name;
            var kind = list.Kind == ListKind.Bullet ? "bulleted list item" : $"numbered list item {list.Text.TrimEnd('.', ')')}";
            return list.Level == default ? $"{name}, {kind}" : $"{name}, {kind}, level {list.Level + 1}";
        }
    }

    public string Text { get; } = text;

    /// <summary>The same paragraph with new text, after an edit that left its paragraph formatting alone.</summary>
    public ParagraphItem WithText(string newText, IReadOnlyList<TextSpan> newSpans) => new(index, newText, format, newSpans);

    private static IBrush? BrushFor(string? colour) =>
        colour is { Length: > 0 } && colour != DocxPackage.AutomaticColour && Color.TryParse($"#{colour}", out var parsed) ? new SolidColorBrush(parsed) : null;
}
