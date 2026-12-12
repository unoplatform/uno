#nullable enable

namespace Microsoft.UI.Xaml.Controls;

public partial class ListBox : Primitives.Selector
{
	protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer()
		=> new Automation.Peers.ListBoxAutomationPeer(this);
}
