using Avalonia.Media;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>Turns a font name in a document into the font to draw it with.</summary>
internal static class DocumentFonts
{
    // The default font comes with Taliesin (see Assets/Fonts), so it is drawn whether or not the computer has it installed.
    private static readonly FontFamily Bundled = new($"avares://Taliesin/Assets/Fonts#{DocxPackage.DefaultFont}");

    public static FontFamily Family(string name) =>
        string.Equals(name, DocxPackage.DefaultFont, StringComparison.OrdinalIgnoreCase) ? Bundled : new FontFamily(name);
}
