using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Taliesin.App;

/// <summary>
/// Holds something that is only for looks. Assistive technology finds an unnamed, empty container instead of it.
/// AutomationProperties.AccessibilityView isn't used: the Linux accessibility bridge doesn't act on it.
/// </summary>
public class Decorative : Decorator
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Control owner) : ControlAutomationPeer(owner)
    {
        protected override IReadOnlyList<AutomationPeer> GetChildrenCore() => [];
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.None;
        protected override string GetNameCore() => string.Empty;
        protected override string GetClassNameCore() => string.Empty;
    }
}
