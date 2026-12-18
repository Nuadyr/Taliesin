namespace Taliesin.Core;

/// <summary>Character formatting that can be switched on or off for a stretch of text.</summary>
public enum RunFormat { Bold, Italic, Underline }

/// <summary>Whether a paragraph is in a list, and which kind.</summary>
public enum ListKind { None, Bullet, Number }

/// <summary>Where a paragraph sits in a list. <paramref name="Text"/> is the marker as drawn ("•", "2.", "b."); <paramref name="Level"/> 0 is the outermost; indents are in twentieths of a point.</summary>
public sealed record ListMarker(ListKind Kind, int Level, string Text, int LeftTwips, int HangingTwips);

/// <summary>A paragraph style the editor offers. <paramref name="Id"/> is the id used in the file; <paramref name="Name"/> is what a person sees.</summary>
public sealed record ParagraphStyle(string Id, string Name);

/// <summary>
/// What a paragraph looks like as a whole. Bold, italic and underline are true only when all of its text has them.
/// <paramref name="Font"/> is the font name when all its text shares one, an empty string when the document's own font applies throughout, and null when the fonts are mixed.
/// <paramref name="Colour"/> is the six-digit hex colour (such as "C00000") when its text shares one, "auto" for automatic, and null when mixed.
/// <paramref name="StyleId"/> and <paramref name="StyleName"/> say which paragraph style it has (the default style, shown as "Normal", when none is set).
/// </summary>
public sealed record ParagraphFormat(
    string Align, bool Bold, bool Italic, bool Underline, int? HalfPoints,
    string StyleId = "Normal", string StyleName = "Normal", string? Font = "", string? Colour = "auto", ListMarker? List = null, IReadOnlyList<TextSpan>? Spans = null, bool PageBreakBefore = false);

/// <summary>A stretch of a paragraph's text that shares one look, as it should be drawn.</summary>
public sealed record TextSpan(int Start, int Length, bool Bold, bool Italic, bool Underline, int? HalfPoints, string Font, string Colour, string? Highlight);

/// <summary>Paper size and margins in twentieths of a point (1440 = one inch). Width and height are as stored, so landscape has Width &gt; Height.</summary>
public sealed record PageSetup(int Width, int Height, int Top, int Right, int Bottom, int Left)
{
    public bool Landscape => Width > Height;
}
