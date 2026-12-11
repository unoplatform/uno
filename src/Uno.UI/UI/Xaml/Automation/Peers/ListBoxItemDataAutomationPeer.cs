// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBoxItemDataAutomationPeer_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

namespace Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// Exposes ListBox items to Microsoft UI Automation, using a data representation of the item
/// so that the peer supports scrolling to that item with data awareness.
/// </summary>
public partial class ListBoxItemDataAutomationPeer : SelectorItemAutomationPeer, Provider.IScrollItemProvider
{
	/// <summary>
	/// Initializes a new instance of the ListBoxItemDataAutomationPeer class.
	/// </summary>
	/// <param name="item">The data item in the Items collection that is associated with this peer.</param>
	/// <param name="parent">The ListBoxAutomationPeer that is associated with the ListBox that holds the data items collection.</param>
	public ListBoxItemDataAutomationPeer(object item, ListBoxAutomationPeer parent) : base(item, parent)
	{
	}

	protected override string GetClassNameCore() => "ListBoxItem";

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.ListItem;

	/// <summary>
	/// Scrolls the content area of a container object in order to display the control within the visible region (viewport) of the container.
	/// </summary>
	public new void ScrollIntoView() => base.ScrollIntoView();

	// IVirtualizedItemProvider
	// TODO Uno: ItemAutomationPeer.Realize isn't virtual, so this override isn't ported; Uno's Realize only scrolls
	// the item into view when it has no container.
	// IFACEMETHODIMP ListBoxItemDataAutomationPeer::Realize()
	// {
	//     IFC(ScrollIntoView());
	// }
}
