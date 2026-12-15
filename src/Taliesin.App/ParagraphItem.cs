using Taliesin.Core;

namespace Taliesin.App;

/// <summary>One editable paragraph; typing writes straight through to the document.</summary>
public sealed class ParagraphItem(DocxPackage document, int index, string text, Action<int> edited)
{
    public int Index => index;

    private string _text = text;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            document.SetParagraphText(index, value);
            edited(index);
        }
    }
}
