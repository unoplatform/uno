// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBoxItemAutomationPeer_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

namespace Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// Exposes the items in the Items collection of a ListBox to Microsoft UI Automation.
/// </summary>
public partial class ListBoxItemAutomationPeer : FrameworkElementAutomationPeer
{
	/// <summary>
	/// Initializes a new instance of the ListBoxItemAutomationPeer class.
	/// </summary>
	/// <param name="owner">The ListBoxItem to create a peer for.</param>
	public ListBoxItemAutomationPeer(Controls.ListBoxItem owner) : base(owner)
	{
	}

	protected override string GetClassNameCore() => "ListBoxItem";

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.ListItem;
}
