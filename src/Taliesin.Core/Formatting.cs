namespace Taliesin.Core;

/// <summary>Character formatting that can be switched on or off for a stretch of text.</summary>
public enum RunFormat { Bold, Italic, Underline }

/// <summary>What a paragraph looks like as a whole. Bold, italic and underline are true only when all of its text has them.</summary>
public sealed record ParagraphFormat(string Align, bool Bold, bool Italic, bool Underline, int? HalfPoints);

/// <summary>Paper size and margins in twentieths of a point (1440 = one inch). Width and height are as stored, so landscape has Width &gt; Height.</summary>
public sealed record PageSetup(int Width, int Height, int Top, int Right, int Bottom, int Left)
{
    public bool Landscape => Width > Height;
}
