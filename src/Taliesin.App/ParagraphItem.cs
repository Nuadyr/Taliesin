using Avalonia;
using Avalonia.Media;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>One editable paragraph; typing writes straight through to the document.</summary>
public sealed class ParagraphItem(DocxPackage document, int index, string text, Action<int> edited, ParagraphFormat format)
{
    private const double DefaultSize = 16;
    private const double DipsPerHalfPoint = 2.0 / 3.0;
    private const double DipsPerTwip = 1.0 / 15;
    private const double MinimumMarkerWidth = 24;
    private const string NormalName = "Normal";

    public int Index => index;

    /// <summary>How each stretch of the text is drawn; kept current as the text is typed.</summary>
    public IReadOnlyList<TextSpan> Spans { get; private set; } = format.Spans ?? [];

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
    public FontFamily? Font { get; } = string.IsNullOrEmpty(format.Font) ? null : new FontFamily(format.Font);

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

    private string _text = text;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            document.EditParagraphText(index, value);
            Spans = document.Spans(index);
            edited(index);
        }
    }

    private static IBrush? BrushFor(string? colour) =>
        colour is { Length: > 0 } && colour != DocxPackage.AutomaticColour && Color.TryParse($"#{colour}", out var parsed) ? new SolidColorBrush(parsed) : null;
}
