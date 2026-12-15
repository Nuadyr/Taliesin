using Avalonia.Media;
using Taliesin.Core;

namespace Taliesin.App;

/// <summary>One editable paragraph; typing writes straight through to the document.</summary>
public sealed class ParagraphItem(DocxPackage document, int index, string text, Action<int> edited, ParagraphFormat format)
{
    private const double DefaultSize = 16;
    private const double DipsPerHalfPoint = 2.0 / 3.0;

    public int Index => index;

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

    private string _text = text;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            document.EditParagraphText(index, value);
            edited(index);
        }
    }
}
