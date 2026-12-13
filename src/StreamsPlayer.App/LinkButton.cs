using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace StreamsPlayer.App;

/// <summary>
/// A button styled as a link that exposes <see cref="AutomationControlType.Hyperlink"/> to UI Automation
/// (<c>BUTTONS</c> 2.5 section 2.5: navigation to a web address must use link semantics even when styled
/// as a button).
/// </summary>
public sealed class LinkButton : Button
{
    protected override AutomationPeer OnCreateAutomationPeer() => new LinkButtonAutomationPeer(this);

    private sealed class LinkButtonAutomationPeer(LinkButton owner) : ButtonAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Hyperlink;
    }
}
