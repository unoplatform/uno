#nullable enable

using System.Collections.Specialized;

namespace Microsoft.UI.Xaml.Controls;

public partial class ListBox : Primitives.Selector
{
	protected override Automation.Peers.AutomationPeer OnCreateAutomationPeer()
		=> new Automation.Peers.ListBoxAutomationPeer(this);

	private protected override bool ForwardsItemsSourceChangesToOnItemsChanged => true;

	// WinUI raises OnItemsChanged for ItemsSource changes too, because Items mirrors the source. Uno only does for
	// Items, so the ItemsSource changes (their sender is the source, not this control) are forwarded here.
	internal override void OnItemsSourceSingleCollectionChanged(object sender, NotifyCollectionChangedEventArgs args, int section)
	{
		base.OnItemsSourceSingleCollectionChanged(sender, args, section);

		if (!ReferenceEquals(sender, this))
		{
			foreach (var change in ToVectorChanges(args, section))
			{
				OnItemsChanged(change);
			}
		}
	}
}
