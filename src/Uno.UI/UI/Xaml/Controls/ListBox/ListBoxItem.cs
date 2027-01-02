namespace Microsoft.UI.Xaml.Controls;

public partial class ListBoxItem
{
	/// <summary>
	/// Initializes a new instance of the ListBoxItem class.
	/// </summary>
	public ListBoxItem()
	{
		DefaultStyleKey = typeof(ListBoxItem);
	}

	protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer()
		=> new Automation.Peers.ListBoxItemAutomationPeer(this);
}
