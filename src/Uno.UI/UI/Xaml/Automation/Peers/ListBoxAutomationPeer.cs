// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBoxAutomationPeer_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

namespace Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// Exposes ListBox types to UI Automation.
/// </summary>
public partial class ListBoxAutomationPeer : SelectorAutomationPeer
{
	/// <summary>
	/// Initializes a new instance of the ListBoxAutomationPeer class.
	/// </summary>
	/// <param name="owner">The ListBox to create a peer for.</param>
	public ListBoxAutomationPeer(Controls.ListBox owner) : base(owner)
	{
	}

	protected override string GetClassNameCore() => "ListBox";

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.List;

	protected override ItemAutomationPeer OnCreateItemAutomationPeer(object item)
		=> new ListBoxItemDataAutomationPeer(item, this);
}
