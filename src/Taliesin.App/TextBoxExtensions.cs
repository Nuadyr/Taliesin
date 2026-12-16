using Avalonia.Controls;

namespace Taliesin.App;

public static class TextBoxExtensions
{
    /// <summary>Selects the characters from start up to end. Avalonia's TextBox has no method for this.</summary>
    public static void Select(this TextBox box, int start, int end)
    {
        box.SelectionStart = start;
        box.SelectionEnd = end;
    }
}
