// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupItemAutomationPeer_Partial.cpp

using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Automation.Peers;

/// <summary>
/// Exposes GroupItem types to Microsoft UI Automation.
/// </summary>
public partial class GroupItemAutomationPeer : FrameworkElementAutomationPeer
{
	public GroupItemAutomationPeer(GroupItem owner) : base(owner)
	{

	}

	protected override string GetClassNameCore() => nameof(GroupItem);

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.Group;

	protected override IList<AutomationPeer> GetChildrenCore()
	{
		var owner = (GroupItem)Owner;

		// TODO Uno: a GroupItem that the app declares has no owner, and a plain ItemsControl has no peer.
		if (owner.ItemsOwner?.GetOrCreateAutomationPeer() is not ItemsControlAutomationPeer itemsControlAutomationPeer)
		{
			return base.GetChildrenCore();
		}

		var children = new List<AutomationPeer>();

		// Append Header content of the Groups before the Items in UIA tree.
		if (owner.GetHeaderContent() is { } headerContent)
		{
			children.AddRange(GetAutomationPeersForChildrenOfElement(headerContent));
		}

		itemsControlAutomationPeer.AddRealizedItemPeers(owner.Containers.Select(entry => entry.Container), children);

		return children;
	}
}
