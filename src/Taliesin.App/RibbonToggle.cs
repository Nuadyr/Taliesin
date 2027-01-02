using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Taliesin.App;

/// <summary>A ribbon button that shows whether its formatting is on, and says so to assistive technology.</summary>
public sealed class RibbonToggle : ToggleButton
{
    // Looks and is styled like the other ribbon buttons.
    protected override Type StyleKeyOverride => typeof(Button);
}
