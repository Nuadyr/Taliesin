using System.Xml.Linq;

namespace Taliesin.Core;

// Fonts and text colours.
public sealed partial class DocxPackage
{
    /// <summary>The colour value that means "whatever suits the background".</summary>
    public const string AutomaticColour = "auto";

    private const int HexColourLength = 6;
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly string[] FontNameAttributes = ["ascii", "hAnsi", "cs"];
    private static readonly string[] FontAttributes = ["ascii", "hAnsi", "cs", "asciiTheme", "hAnsiTheme", "cstheme"];

    /// <summary>The name of the font for Latin text, or null when no font is given.</summary>
    private string? FontName(XElement? fonts)
    {
        if (fonts is null) return null;
        if (fonts.Attribute(_w + "asciiTheme")?.Value is { } theme && ThemeFont(theme) is { } themed) return themed;
        var named = fonts.Attribute(_w + "ascii")?.Value;
        return string.IsNullOrEmpty(named) ? null : named;
    }

    /// <summary>The font a theme name such as "minorHAnsi" stands for.</summary>
    private string? ThemeFont(string theme)
    {
        var scheme = Part(RelatedPart("theme") ?? "word/theme/theme1.xml")?.Root?.Element(Drawing + "themeElements")?.Element(Drawing + "fontScheme");
        var group = theme.StartsWith("major", StringComparison.Ordinal) ? "majorFont" : "minorFont";
        var face = (string?)scheme?.Element(Drawing + group)?.Element(Drawing + "latin")?.Attribute("typeface");
        return string.IsNullOrEmpty(face) ? null : face;
    }

    /// <summary>The font a run is set in, as its own formatting, its paragraph's style or the document's defaults give it. Null when none does.</summary>
    private string? FontIn(XElement paragraph, XElement? run)
    {
        if (FontName(run?.Element(_w + "rPr")?.Element(_w + "rFonts")) is { } own) return own;
        foreach (var style in CharacterChain(run).Concat(StyleChain(paragraph)))
            if (FontName(style.Element(_w + "rPr")?.Element(_w + "rFonts")) is { } inherited) return inherited;
        return FontName(DocumentDefaults("rPrDefault", "rPr", "rFonts"));
    }

    /// <summary>A run's colour as six hex digits in capitals, or <see cref="AutomaticColour"/>.</summary>
    private string ColourIn(XElement paragraph, XElement? run)
    {
        var value = (string?)RunProperty(paragraph, run, "color")?.Attribute(_w + "val");
        return value is { Length: HexColourLength } && value.All(Uri.IsHexDigit) ? value.ToUpperInvariant() : AutomaticColour;
    }

    /// <summary>The distinct fonts the document's text is set in, in name order.</summary>
    public IReadOnlyList<string> FontsInUse() => ParagraphElements()
        .SelectMany(p => TextRuns(p).Select(r => FontIn(p, r)).Append(FontIn(p, null)))
        .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Applies a change to every run in a range of a paragraph's text, splitting runs at the range's ends first.</summary>
    private void ForRuns(int index, int start, int end, Action<XElement> apply)
    {
        var (paragraph, lo, hi) = Bounds(index, start, end);
        if (lo == hi) return;
        SplitAt(paragraph, hi);
        SplitAt(paragraph, lo);
        foreach (var span in RunSpans(paragraph).Where(s => s.End > s.Start && s.Start >= lo && s.End <= hi)) apply(span.Run);
        IsDirty = true;
    }

    /// <summary>Sets the font for a range of a paragraph's text. A null name goes back to the font the paragraph's style gives.</summary>
    public void SetFont(int index, int start, int end, string? name)
    {
        if (name is not null && string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A font name can't be blank.", nameof(name));
        ForRuns(index, start, end, run =>
        {
            var properties = name is null ? run.Element(_w + "rPr") : RunProperties(run);
            if (properties is null) return;
            var fonts = properties.Element(_w + "rFonts");
            if (fonts is null)
            {
                if (name is null) return;
                fonts = new XElement(_w + "rFonts");
                PutInOrder(properties, fonts, RunOrder);
            }
            foreach (var attribute in FontAttributes) fonts.Attribute(_w + attribute)?.Remove();
            if (name is not null)
                foreach (var attribute in FontNameAttributes) fonts.SetAttributeValue(_w + attribute, name);
            if (!fonts.HasAttributes) fonts.Remove();
        });
    }

    /// <summary>Sets the text colour for a range of a paragraph's text: six hex digits such as "C00000", or <see cref="AutomaticColour"/>.</summary>
    public void SetColour(int index, int start, int end, string colour)
    {
        var automatic = colour == AutomaticColour;
        if (!automatic && !(colour.Length == HexColourLength && colour.All(Uri.IsHexDigit)))
            throw new ArgumentException("A colour is six hex digits, or \"auto\".", nameof(colour));
        ForRuns(index, start, end, run =>
        {
            var paragraph = ParagraphOf(run);
            run.Element(_w + "rPr")?.Element(_w + "color")?.Remove();
            // Automatic only needs writing out when the paragraph's style would otherwise colour the text.
            if (automatic && (string?)RunProperty(paragraph, run, "color")?.Attribute(_w + "val") is null or AutomaticColour) return;
            PutInOrder(RunProperties(run), new XElement(_w + "color", new XAttribute(_w + "val", automatic ? AutomaticColour : colour.ToUpperInvariant())), RunOrder);
        });
    }
}
