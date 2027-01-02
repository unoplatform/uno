// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

#nullable enable
#pragma warning disable 108 // new keyword hiding
#pragma warning disable 114 // new keyword hiding
using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Automation.Peers;

public partial class ListViewBaseHeaderItemAutomationPeer : FrameworkElementAutomationPeer
{
	protected ListViewBaseHeaderItemAutomationPeer(ListViewBaseHeaderItem owner) : base(owner)
	{
		ArgumentNullException.ThrowIfNull(owner);
	}

	protected override IList<AutomationPeer> GetChildrenCore()
	{
		IList<AutomationPeer> aPChildren = new List<AutomationPeer>();

		var owner = (ListViewBaseHeaderItem)Owner;
		var parentListViewBase = owner.GetParent();

		if (parentListViewBase is not null)
		{
			var itemsControlAutomationPeer = parentListViewBase.GetOrCreateAutomationPeer() as ItemsControlAutomationPeer;
			var itemsHostPanelModernCollection = ModernCollectionBasePanel.AsGeneratingPanel(parentListViewBase.ItemsPanelRoot); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
			if (itemsControlAutomationPeer is not null && itemsHostPanelModernCollection is not null)
			{
				// Add the children of the header to the automation tree
				aPChildren = base.GetChildrenCore();

				// This is a group, add the group items to the automation tree
				var indexHeader = itemsHostPanelModernCollection.IndexFromHeader(owner, false /*excludeHiddenEmptyGroups*/);
				itemsHostPanelModernCollection.GetGroupInformationFromGroupIndex(indexHeader, out var indexStartItem, out var countItemInGroup);
				var indexCacheStart = itemsHostPanelModernCollection.FirstCacheIndexBase;
				var indexCacheEnd = itemsHostPanelModernCollection.LastCacheIndexBase;

				var indexRealizedStart = (indexCacheStart > indexStartItem) ? indexCacheStart : indexStartItem;
				var indexRealizedEnd = (indexCacheEnd < (indexStartItem + countItemInGroup - 1)) ? indexCacheEnd : (indexStartItem + countItemInGroup - 1);

				for (var indexContainer = indexRealizedStart; indexContainer <= indexRealizedEnd; ++indexContainer)
				{
					// Uno: GetOrCreateRealizedItemPeer holds the cache lookups and the storage of a new peer.
					if (itemsHostPanelModernCollection.ContainerFromIndex(indexContainer) is UIElement itemContainer
						&& parentListViewBase.ItemFromContainer(itemContainer) is { } item
						&& itemsControlAutomationPeer.GetOrCreateRealizedItemPeer(itemContainer, item) is { } itemPeer
						&& itemPeer.GetContainerPeer() is { } containerItemPeer)
					{
						containerItemPeer.EventsSource = itemPeer;
						aPChildren.Add(itemPeer);
					}
				}
			}
		}

		return aPChildren;
	}

	protected override string GetClassNameCore() => nameof(ListViewBaseHeaderItem);

	protected override AutomationControlType GetAutomationControlTypeCore()
		=> AutomationControlType.Group;

	// TODO Uno: NOT PORTED - GetPatternCore, which gives the header of a SemanticZoom's zoomed-in view the Invoke pattern.

	protected override Rect GetBoundingRectangleCore()
		=> ((ListViewBaseHeaderItem)Owner).GetGroupBounds();

	protected override int GetPositionInSetCore()
	{
		// First retrieve any valid value being directly set on the container, that value will get precedence.
		int returnValue = base.GetPositionInSetCore();

		// if it still is default value, calculate it ourselves.
		if (returnValue == -1)
		{
			var spItemsControlAutomationPeer = GetParentItemsControlAutomationPeer();

			if (spItemsControlAutomationPeer?.Owner is ItemsControl spItemsControl)
			{
				// Index of the header itself is position of the header within the list
				// Headers of empty groups are not counted when ModernCollectionBasePanel::m_hidesIfEmpty is True.
				int headerIndex = spItemsControl.IndexFromHeader(Owner, true /*excludeHiddenEmptyGroups*/);
				returnValue = headerIndex + 1;
			}
		}

		return returnValue;
	}

	protected override int GetSizeOfSetCore()
	{
		// First retrieve any valid value being directly set on the container, that value will get precedence.
		int returnValue = base.GetSizeOfSetCore();

		// if it still is default value, calculate it ourselves.
		if (returnValue == -1)
		{
			var spItemsControlAutomationPeer = GetParentItemsControlAutomationPeer();

			if (spItemsControlAutomationPeer?.Owner is ItemsControl spItemsControl
				&& ModernCollectionBasePanel.AsGeneratingPanel(spItemsControl.ItemsPanelRoot) is { } spModernPanel) // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
			{
				returnValue = spModernPanel.GetTotalGroupCount();
			}
		}

		return returnValue;
	}

	protected override int GetLevelCore()
	{
		// First retrieve any valid value being directly set on the container, that value will get precedence.
		int returnValue = base.GetLevelCore();

		// if it still is default value, calculate it ourselves.
		if (returnValue == -1)
		{
			// Header are always first level elements within list.
			returnValue = 1;
		}

		return returnValue;
	}

	internal ItemsControlAutomationPeer? GetParentItemsControlAutomationPeer()
	{
		if (Owner is not ListViewBaseHeaderItem header)
		{
			return null;
		}

		return ItemsControl.ItemsControlFromItemContainer(header)?.GetOrCreateAutomationPeer() as ItemsControlAutomationPeer;
	}
}
