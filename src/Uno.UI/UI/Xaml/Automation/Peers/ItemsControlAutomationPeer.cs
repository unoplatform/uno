// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX reference ItemsControlAutomationPeer_Partial.cpp, tag winui3/release/1.8.4

#nullable enable
#pragma warning disable CS8600 // Converting null literal or possible null value to non-nullable type
#pragma warning disable CS8602 // Dereference of a possibly null reference
#pragma warning disable CS8603 // Possible null reference return
#pragma warning disable CS8604 // Possible null reference argument
#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type
#pragma warning disable IDE0051 // Remove unused private members

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Automation.Peers;

public partial class ItemsControlAutomationPeer : FrameworkElementAutomationPeer, IItemContainerProvider
{
	private readonly Dictionary<object, ItemAutomationPeer> _itemPeers = new(Uno.ReferenceEqualityComparer<object>.Default);
	private readonly ConditionalWeakTable<UIElement, RealizedItemPeerEntry> _realizedItemPeers = new();
	private IReadOnlyList<ChildPeerOccurrence> _lastChildPeerOccurrences = Array.Empty<ChildPeerOccurrence>();

	private sealed class RealizedItemPeerEntry
	{
		internal RealizedItemPeerEntry(object item, ItemAutomationPeer peer)
		{
			Item = item;
			Peer = peer;
		}

		internal object Item { get; }

		internal ItemAutomationPeer Peer { get; }
	}

	private sealed class ChildPeerOccurrence
	{
		internal ChildPeerOccurrence(AutomationPeer peer, UIElement? owner)
		{
			Peer = new(peer);
			Owner = owner is null ? null : new(owner);
		}

		internal WeakReference<AutomationPeer> Peer { get; }

		internal WeakReference<UIElement>? Owner { get; }
	}

	private ItemAutomationPeer? GetOrCreateRealizedItemPeer(UIElement container, object item)
	{
		if (_realizedItemPeers.TryGetValue(container, out var entry) &&
			ReferenceEquals(entry.Item, item))
		{
			entry.Peer.SetRealizedContainer(container);
			return entry.Peer;
		}

		entry?.Peer.ReleaseRealizedContainer(container);
		_realizedItemPeers.Remove(container);

		// MUX parity (ItemsControlAutomationPeer::GetModernItemsControlChildrenChildrenHelper):
		// reuse the peer already cached for the item so the children tree and the pattern
		// providers (CreateItemAutomationPeer / GetSelection) hand out the same instance.
		_itemPeers.TryGetValue(item, out var peer);
		if (peer is null)
		{
			GetItemPeerFromChildrenCache(item, out peer);
		}

		if (peer is null)
		{
			GetItemPeerFromItemContainerCache(item, out peer, out _);
		}

		if (peer is null)
		{
			peer = OnCreateItemAutomationPeer(item);
			if (peer is null)
			{
				return null;
			}

			_itemPeers[item] = peer;
		}

		peer.SetRealizedContainer(container);
		_realizedItemPeers.Add(container, new RealizedItemPeerEntry(item, peer));
		return peer;
	}

	public ItemsControlAutomationPeer(ItemsControl owner) : base(owner)
	{
		ArgumentNullException.ThrowIfNull(owner);
	}

	protected override string GetClassNameCore() => nameof(ItemsControl);

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

	protected void ClearItemAutomationPeerCache()
	{
		foreach (var peer in _itemPeers.Values)
		{
			ReleaseRealizedItemPeers(peer);
		}

		_itemPeers.Clear();
		_itemPeerStorage.Clear();
		_itemPeerStorageForPattern.Clear();
	}

	public ItemAutomationPeer CreateItemAutomationPeer(object item)
		=> item == null ? null : _itemPeers.TryGetValue(item, out var peer) ? peer : AddItemAutomationPeer(item);

	protected virtual ItemAutomationPeer OnCreateItemAutomationPeer(object item) => new(item, this);

	private ItemAutomationPeer AddItemAutomationPeer(object item)
	{
		var peer = OnCreateItemAutomationPeer(item);
		if (peer != null)
		{
			_itemPeers[item] = peer;
		}

		return peer;
	}

	internal void EnsureItemRealized(ItemAutomationPeer peer)
	{
		if (Owner is not ItemsControl itemsControl)
		{
			return;
		}

		if (itemsControl.ContainerFromItem(peer.Item) != null)
		{
			return;
		}

		switch (itemsControl)
		{
			case ListViewBase listViewBase:
				listViewBase.ScrollIntoView(peer.Item);
				break;
			case ListBox listBox:
				listBox.ScrollIntoView(peer.Item);
				break;
			case ComboBox comboBox:
				comboBox.ScrollIntoViewInternal(peer.Item, false /*isHeader*/, false /*isFooter*/, true /*isFromPublicAPI*/, ScrollIntoViewAlignment.Default);
				break;
		}
	}


	private bool DoesItemMatch(object item, AutomationHelper.AutomationPropertyEnum property, object value)
	{
		if (property == AutomationHelper.AutomationPropertyEnum.NameProperty)
		{
			var peer = CreateItemAutomationPeer(item);
			if (peer == null)
			{
				return false;
			}

			var requestedName = value?.ToString() ?? string.Empty;
			return string.Equals(peer.GetName(), requestedName, StringComparison.Ordinal);
		}

		if (property == AutomationHelper.AutomationPropertyEnum.IsSelectedProperty)
		{
			bool? desiredSelection = null;
			if (value is bool b)
			{
				desiredSelection = b;
			}
			// boxed nullable bools arrive as either bool or null; no further handling required

			return desiredSelection.HasValue && IsItemSelected(item) == desiredSelection.Value;
		}

		return false;
	}

	private bool IsItemSelected(object item)
	{
		if (Owner is ListViewBase listViewBase)
		{
			var selectedItems = listViewBase.SelectedItems;
			if (selectedItems != null && selectedItems.Contains(item))
			{
				return true;
			}

			return ReferenceEquals(listViewBase.SelectedItem, item);
		}

		if (Owner is Selector selector)
		{
			return ReferenceEquals(selector.SelectedItem, item);
		}

		return false;
	}


	// // Call ReleaseItemAndParent on each of the items in the passed-in TrackerCollection.  We have to use this
	// // collection and items carefully, because they may be in a GC'd but not finalized state.  So we can't call AddRef/Release,
	// // and can't call QI.

	// void ItemsControlAutomationPeer::ClearCacheCollectionUnsafe(
	//     _In_ TrackerCollection<xaml_automation_peers::ItemAutomationPeer*>* unsafeTrackerCollection)
	// {
	//     IReferenceTrackerInternal *pTrackerNoRef = nullptr;
	//     UINT nCount = 0;

	//     if (unsafeTrackerCollection != nullptr)
	//     {
	//         VERIFYHR(unsafeTrackerCollection->get_Size(&nCount));
	//         if(nCount > 0)
	//         {
	//             for(UINT i = 0; i < nCount; i++)
	//             {
	//                 VERIFYHR(unsafeTrackerCollection->GetAsReferenceTrackerUnsafe(i, &pTrackerNoRef));
	//                 if(pTrackerNoRef != NULL)
	//                 {
	//                     static_cast<ItemAutomationPeer*>(ctl::impl_cast<ctl::WeakReferenceSourceNoThreadId>(pTrackerNoRef))->ReleaseItemAndParent();
	//                 }
	//             }
	//         }
	//     }
	// }

	protected override object GetPatternCore(PatternInterface patternInterface)
	{
		Panel pItemsHost;
		DependencyObject pCurrent;
		ScrollViewer psv = null;
		DependencyObject pDO;
		AutomationPeer pScrollPeer;
		IScrollProvider psp = null;

		if (patternInterface == PatternInterface.Scroll)
		{
			pItemsHost = (Owner as ItemsControl)?.ItemsPanelRoot;
			pCurrent = pItemsHost;

			// Walk the tree up, checking to see if there is a scroll viewer or not.
			// Two exit criterias
			// (1) current == owner  ==> Means we reached the ItemsControl itself.
			// (2) sv != null        ==> ScrollViewer has been found.

			// For the combobox which haven't been expanded yet ItemsHost is null
			// so skipping the tree traversing. Selector should provide this functionality.
			while (pCurrent != null && pCurrent != Owner)
			{
				pDO = VisualTreeHelper.GetParent(pCurrent);
				pCurrent = pDO;

				psv = pCurrent as ScrollViewer;
				if (psv != null)
				{
					break;
				}
			}

			if (psv != null)
			{
				pScrollPeer = psv.GetOrCreateAutomationPeer();
				if (pScrollPeer is not null)
				{
					psp = pScrollPeer as IScrollProvider;
				}

				if (psp != null)
				{
					pScrollPeer.EventsSource = this;
					return pScrollPeer;
				}
			}

			return base.GetPatternCore(patternInterface);
		}
		else if (patternInterface == PatternInterface.ItemContainer)
		{
			return this;
		}
		else
		{
			return base.GetPatternCore(patternInterface);
		}
	}

	// IFACEMETHODIMP ItemsControlAutomationPeer::GetChildrenCore(_Outptr_ wfc::IVector<xaml_automation_peers::AutomationPeer*>** ppReturnValue)
	// {
	//     HRESULT hr = S_OK;
	//     wfc::IVector<xaml_automation_peers::AutomationPeer*>* pAPChildren = NULL;

	//     IFCPTR(ppReturnValue);
	//     IFC(ctl::ComObject<TrackerCollection<xaml_automation_peers::AutomationPeer*>>::CreateInstance(&pAPChildren));
	//     IFC(GetItemsControlChildrenChildren(pAPChildren));

	//     *ppReturnValue = pAPChildren;
	//     pAPChildren = NULL;

	// Cleanup:
	//     ReleaseInterface(pAPChildren);
	//     RRETURN(hr);
	// }

	protected override IList<AutomationPeer> GetChildrenCore() => GetItemsControlChildrenChildren();

	internal bool TryGetChildOccurrenceOwner(
		int childIndex,
		AutomationPeer child,
		out UIElement? owner)
	{
		if (childIndex >= 0 &&
			childIndex < _lastChildPeerOccurrences.Count &&
			_lastChildPeerOccurrences[childIndex] is { } occurrence &&
			occurrence.Peer.TryGetTarget(out var occurrencePeer) &&
			ReferenceEquals(occurrencePeer, child) &&
			occurrence.Owner?.TryGetTarget(out owner) == true)
		{
			return true;
		}

		owner = null;
		return false;
	}


	private void GetItemsControlChildrenChildrenHelper(
		ItemsControl owner,
		IList<UIElement> itemsFromItemsHostPanel,
		int nCount,
		IList<ItemAutomationPeer> newChildrenCollection)
	{
		if (owner == null || itemsFromItemsHostPanel == null || newChildrenCollection == null)
		{
			return;
		}

		var count = Math.Min(nCount, itemsFromItemsHostPanel.Count);
		for (var i = 0; i < count; i++)
		{
			var itemContainer = itemsFromItemsHostPanel[i];
			if (itemContainer == null)
			{
				continue;
			}

			var item = owner.ItemFromContainer(itemContainer);
			if (item == null)
			{
				continue;
			}

			var itemPeer = GetOrCreateRealizedItemPeer(itemContainer, item);
			if (itemPeer != null)
			{
				var containerPeer = itemPeer.GetContainerPeer();
				if (containerPeer != null)
				{
					containerPeer.EventsSource = itemPeer;
					newChildrenCollection.Add(itemPeer);
				}
			}
		}
	}

	// The peers of the item containers that one of the owner's GroupItems holds.
	internal void AddRealizedItemPeers(List<(object? Item, DependencyObject Container)> containers, List<AutomationPeer> children)
	{
		if (Owner is not ItemsControl owner)
		{
			return;
		}

		var visible = new List<UIElement>(containers.Count);
		foreach (var (_, container) in containers)
		{
			if (container is UIElement { Visibility: not Visibility.Collapsed } element)
			{
				visible.Add(element);
			}
		}

		var peers = new List<ItemAutomationPeer>(visible.Count);
		GetItemsControlChildrenChildrenHelper(owner, visible, visible.Count, peers);
		children.AddRange(peers);
	}

	// _Check_return_ HRESULT ItemsControlAutomationPeer::GetModernItemsControlChildrenChildrenHelper(_In_ wfc::IVector<xaml_automation_peers::ItemAutomationPeer*>* pNewChildrenCollection)
	// {
	//     HRESULT hr = S_OK;
	//     INT firstCacheIndex = -1;
	//     INT lastCacheIndex = -1;
	//     ctl::ComPtr<IDependencyObject> spItemContainerAsDO;
	//     ctl::ComPtr<IInspectable> spItemAsInspectable;
	//     ctl::ComPtr<xaml_automation_peers::IItemAutomationPeer> spItemPeer;

	//     ctl::ComPtr<xaml_automation_peers::IAutomationPeer> spItemPeerAsAP;
	//     ctl::ComPtr<xaml_automation_peers::IAutomationPeer> spContainerItemPeer;
	//     ctl::ComPtr<IModernCollectionBasePanel> spModernPanel;
	//     ctl::ComPtr<xaml_controls::IPanel> spItemsHostPanel;
	//     ctl::ComPtr<xaml::IUIElement> spOwner;
	//     ctl::ComPtr<xaml_controls::IItemsControl> spOwnerAsItemsControl;

	//     IFC(get_Owner(&spOwner));
	//     IFCPTR(spOwner);
	//     IFC(spOwner.As(&spOwnerAsItemsControl));

	//     IFC(spOwnerAsItemsControl.Cast<ItemsControl>()->get_ItemsHost(&spItemsHostPanel));
	//     IFC(spItemsHostPanel.As(&spModernPanel));

	//     IFC(spModernPanel.Cast<ModernCollectionBasePanel>()->get_FirstCacheIndexBase(&firstCacheIndex));
	//     IFC(spModernPanel.Cast<ModernCollectionBasePanel>()->get_LastCacheIndexBase(&lastCacheIndex));

	//     if (firstCacheIndex >= 0 && lastCacheIndex >= 0)
	//     {
	//         for (int indexContainer = firstCacheIndex; indexContainer <= lastCacheIndex ; ++indexContainer)
	//         {
	//             IFC(spModernPanel.Cast<ModernCollectionBasePanel>()->ContainerFromIndex(indexContainer, &spItemContainerAsDO));
	//             if (spItemContainerAsDO)
	//             {
	//                 IFC(spOwnerAsItemsControl.Cast<ItemsControl>()->GetItemOrContainerFromContainer(spItemContainerAsDO.Get(), &spItemAsInspectable));
	//                 if (spItemAsInspectable)
	//                 {
	//                     IFC(GetItemPeerFromChildrenCache(spItemAsInspectable.Get(), &spItemPeer));
	//                     if (!spItemPeer)
	//                     {
	//                         BOOLEAN bFoundInCache = FALSE;
	//                         IFC(GetItemPeerFromItemContainerCache(spItemAsInspectable.Get(), &spItemPeer, bFoundInCache));
	//                     }
	//                     if (!spItemPeer)
	//                     {
	//                         IFC(CreateItemAutomationPeer(spItemAsInspectable.Get(), &spItemPeer));
	//                     }
	//                     if (spItemPeer)
	//                     {
	//                         IFC(spItemPeer.Cast<ItemAutomationPeer>()->GetContainerPeer(&spContainerItemPeer));
	//                         if (spContainerItemPeer)
	//                         {
	//                             IFC(spItemPeer.As(&spItemPeerAsAP));
	//                             IFC(spContainerItemPeer.Cast<AutomationPeer>()->put_EventsSource(spItemPeerAsAP.Get()));
	//                             IFC(pNewChildrenCollection->Append(spItemPeer.Get()));
	//                         }
	//                     }
	//                 }
	//             }
	//         }
	//     }

	// Cleanup:
	//     RRETURN(hr);
	// }

	// Uno: containers receives the realized container of each added peer, as a duplicate item maps to one peer but several containers.
	private void GetModernItemsControlChildrenChildrenHelper(IList<ItemAutomationPeer> pNewChildrenCollection, IList<UIElement>? containers = null)
	{
		if (Owner is not ItemsControl owner || ModernCollectionBasePanel.AsGeneratingPanel(owner.ItemsPanelRoot) is not { } modernPanel) // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
		{
			return;
		}

		var firstCacheIndex = modernPanel.FirstCacheIndexBase;
		var lastCacheIndex = modernPanel.LastCacheIndexBase;

		if (firstCacheIndex >= 0 && lastCacheIndex >= 0)
		{
			for (var indexContainer = firstCacheIndex; indexContainer <= lastCacheIndex; ++indexContainer)
			{
				if (modernPanel.ContainerFromIndex(indexContainer) is UIElement itemContainer
					&& owner.ItemFromContainer(itemContainer) is { } item
					&& GetOrCreateRealizedItemPeer(itemContainer, item) is { } itemPeer
					&& itemPeer.GetContainerPeer() is { } containerPeer)
				{
					containerPeer.EventsSource = itemPeer;
					pNewChildrenCollection.Add(itemPeer);
					containers?.Add(itemContainer);
				}
			}
		}
	}

	private IList<AutomationPeer> GetItemsControlChildrenChildren()
	{
		var children = new List<AutomationPeer>();
		var childOccurrences = new List<ChildPeerOccurrence>();

		void AddChild(AutomationPeer child, UIElement? owner)
		{
			children.Add(child);
			childOccurrences.Add(new ChildPeerOccurrence(child, owner));
		}

		// In C++, 'pAPChildren' is usually an argument or member. 
		// Here we accumulate into a local list to return.

		if (Owner is not ItemsControl spItemsControl)
		{
			_lastChildPeerOccurrences = childOccurrences;
			return children;
		}

		var spItemsHostPanel = spItemsControl.ItemsPanelRoot;
		var isGrouping = spItemsControl.IsGrouping;

		if (spItemsHostPanel != null)
		{
			var spItemsFromItemsHostPanel = spItemsHostPanel.Children;
			var nCount = spItemsFromItemsHostPanel.Count;

			if (nCount > 0)
			{
				ModernCollectionBasePanel spModernPanel = ModernCollectionBasePanel.AsGeneratingPanel(spItemsHostPanel); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
				var spNewChildrenCollection = new List<ItemAutomationPeer>();

				if (isGrouping)
				{
					if (spModernPanel != null)
					{
						var firstCacheGroup = -1;
						var lastCacheGroup = -1;

						// Assuming internal methods/properties on ModernCollectionBasePanel
						firstCacheGroup = spModernPanel.FirstCacheGroupIndexBase;
						lastCacheGroup = spModernPanel.LastCacheGroupIndexBase;

						if (firstCacheGroup >= 0 && lastCacheGroup >= 0)
						{
							for (var i = firstCacheGroup; i <= lastCacheGroup; ++i)
							{
								// Retrieve header
								var spHeaderElementAsDO = spModernPanel.HeaderFromIndex(i);

								// It's possible that a header doesn't exist (e.g. HidesIfEmpty==true).
								// Skip over such headers.
								if (spHeaderElementAsDO != null)
								{
									if (spHeaderElementAsDO is UIElement spHeaderElementAsUIE)
									{
										// Extension method or helper to get/create peer
										var spItemPeerAsAP = spHeaderElementAsUIE.GetOrCreateAutomationPeer();
										if (spItemPeerAsAP != null)
										{
											AddChild(spItemPeerAsAP, spHeaderElementAsUIE);
										}
									}
								}
							}

							// Helper to populate items within groups for modern panels
							GetModernItemsControlChildrenChildrenHelper(spNewChildrenCollection);
						}
					}
					else
					{
						// Standard Panel Grouping Logic
						for (var i = 0; i < nCount; i++)
						{
							var spItemContainer = spItemsFromItemsHostPanel[i];

							var spItemPeerAsAP = spItemContainer.GetOrCreateAutomationPeer();
							if (spItemPeerAsAP != null)
							{
								AddChild(spItemPeerAsAP, spItemContainer);
							}

							// We need to add the leaf elements to the new short term cache, spNewChildrenCollection, 
							// to prevent losing track of existing DataItemAutomation peers.

							if (spItemContainer is GroupItem spIGroupItem)
							{
								// Logic to drill down into GroupItem to find leaf items
								// Note: GetTemplatedItemsControl is likely internal or requires visual tree helper
								ItemsControl spGroupItemIItemsControl = spIGroupItem.GetTemplatedItemsControl();

								if (spGroupItemIItemsControl != null)
								{
									var spGroupItemItemsHostPanel = spGroupItemIItemsControl.ItemsPanelRoot;
									if (spGroupItemItemsHostPanel != null)
									{
										var spGroupItemItemsFromItemsHostPanel = spGroupItemItemsHostPanel.Children;
										if (spGroupItemItemsFromItemsHostPanel != null)
										{
											var nGroupItemCount = spGroupItemItemsFromItemsHostPanel.Count;

											// Recursive helper call for legacy grouping
											GetItemsControlChildrenChildrenHelper(
												// TODO Uno: the containers are generated by the control that grouped them.
												spIGroupItem.ItemsOwner ?? spGroupItemIItemsControl,
												spGroupItemItemsFromItemsHostPanel,
												nGroupItemCount,
												spNewChildrenCollection);
										}
									}
								}
							}
						}
					}
				}
				else // !IsGrouping
				{
					if (spModernPanel != null)
					{
						// Modern Panel without grouping (Virtualizing)
						var realizedContainers = new List<UIElement>();
						GetModernItemsControlChildrenChildrenHelper(spNewChildrenCollection, realizedContainers);

						int nItems = spNewChildrenCollection.Count;
						for (int idx = 0; idx < nItems; idx++)
						{
							var spItemAP = spNewChildrenCollection[idx];
							if (spItemAP != null)
							{
								AddChild(spItemAP, realizedContainers[idx]);
							}
						}
					}
					else
					{
						// Standard Panel without grouping (StackPanel, etc.)
						IList<UIElement> containers = spItemsFromItemsHostPanel;
						for (int i = 0; i < nCount; i++)
						{
							var spItemContainer = containers[i] as FrameworkElement;
							object spItem = null;

							if (spItemContainer == null) continue;

							var visibility = spItemContainer.Visibility;

							// Internal method: Get item data from the container
							spItem = spItemsControl.ItemFromContainer(spItemContainer);

							if (spItem != null && visibility != Visibility.Collapsed)
							{
								var spItemPeer = GetOrCreateRealizedItemPeer(spItemContainer, spItem);

								if (spItemPeer != null)
								{
									var pContainerItemPeer = spItemPeer.GetContainerPeer() as AutomationPeer;

									if (pContainerItemPeer != null)
									{
										// Set the EventsSource so UIA events from container bubble as DataItem
										pContainerItemPeer.EventsSource = spItemPeer;

										AddChild(spItemPeer, spItemContainer);
										spNewChildrenCollection.Add(spItemPeer);
									}
								}
							}
						}
					}
				}

				// Clean up old peers that are no longer in the new collection
				ReleaseItemPeerStorage(spNewChildrenCollection);

				// Swap the storage
				_itemPeerStorage = spNewChildrenCollection;
			}
		}

		_lastChildPeerOccurrences = childOccurrences;
		return children;
	}

	internal void OnItemsChanged(NotifyCollectionChangedEventArgs args)
	{
		if (args.Action == NotifyCollectionChangedAction.Reset)
		{
			ClearItemAutomationPeerCache();
		}
		else if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace &&
			_itemPeers.Count > 0 &&
			Owner is ItemsControl itemsControl)
		{
			// A group change removes items that OldItems doesn't list.
			if (itemsControl.IsGrouping ||
				args.OldItems is not { } oldItems ||
				!TryPruneRemovedItemPeers(itemsControl, oldItems))
			{
				PruneItemAutomationPeerCache(itemsControl);
			}
		}
	}

	private bool TryPruneRemovedItemPeers(ItemsControl itemsControl, global::System.Collections.IList oldItems)
	{
		HashSet<ItemAutomationPeer>? stalePeers = null;
		foreach (var item in oldItems)
		{
			// The cache is keyed by reference, which a boxed value never matches again.
			if (item is ValueType)
			{
				ReleaseItemPeers(stalePeers);
				return false;
			}

			if (item is not null &&
				_itemPeers.TryGetValue(item, out var peer) &&
				!ContainsItemReference(itemsControl.Items, item))
			{
				_itemPeers.Remove(item);
				(stalePeers ??= new(Uno.ReferenceEqualityComparer<ItemAutomationPeer>.Default)).Add(peer);
			}
		}

		ReleaseItemPeers(stalePeers);
		return true;
	}

	private static bool ContainsItemReference(ItemCollection items, object item)
	{
		for (var i = 0; i < items.Count; i++)
		{
			if (ReferenceEquals(items[i], item))
			{
				return true;
			}
		}

		return false;
	}

	private void PruneItemAutomationPeerCache(ItemsControl itemsControl)
	{
		var currentItems = new HashSet<object>(Uno.ReferenceEqualityComparer<object>.Default);
		foreach (var item in itemsControl.Items)
		{
			if (item is not null)
			{
				currentItems.Add(item);
			}
		}

		List<object>? staleItems = null;
		HashSet<ItemAutomationPeer>? stalePeers = null;
		foreach (var (item, peer) in _itemPeers)
		{
			if (!currentItems.Contains(item))
			{
				(staleItems ??= new()).Add(item);
				(stalePeers ??= new(Uno.ReferenceEqualityComparer<ItemAutomationPeer>.Default)).Add(peer);
			}
		}

		if (staleItems is null)
		{
			return;
		}

		foreach (var item in staleItems)
		{
			_itemPeers.Remove(item);
		}

		ReleaseItemPeers(stalePeers);
	}

	private void ReleaseItemPeers(HashSet<ItemAutomationPeer>? peers)
	{
		if (peers is null)
		{
			return;
		}

		List<(UIElement Container, ItemAutomationPeer Peer)>? realized = null;
		foreach (var (container, entry) in _realizedItemPeers)
		{
			if (peers.Contains(entry.Peer))
			{
				(realized ??= new()).Add((container, entry.Peer));
			}
		}

		if (realized is not null)
		{
			foreach (var (container, peer) in realized)
			{
				peer.ReleaseRealizedContainer(container);
				_realizedItemPeers.Remove(container);
			}
		}

		_itemPeerStorage.RemoveAll(peers.Contains);
		_itemPeerStorageForPattern.RemoveAll(peers.Contains);
	}

	private void ReleaseRealizedItemPeers(ItemAutomationPeer peer)
	{
		List<UIElement>? containers = null;
		foreach (var (container, entry) in _realizedItemPeers)
		{
			if (ReferenceEquals(entry.Peer, peer))
			{
				(containers ??= new()).Add(container);
			}
		}

		if (containers is null)
		{
			return;
		}

		foreach (var container in containers)
		{
			peer.ReleaseRealizedContainer(container);
			_realizedItemPeers.Remove(container);
		}
	}

	// Internal storage mimicking C++ m_tpItemPeerStorage and m_tpItemPeerStorageForPattern
	// In C++ these are TrackerCollections, usually dealing with weak references or cycle breaking.
	// For C# porting, standard Lists are used, but ensure lifecycle is managed.
	// Initialize storage to avoid nullable initialization warnings and to match expected runtime behavior.
	private List<ItemAutomationPeer> _itemPeerStorage = new();
	private List<ItemAutomationPeer> _itemPeerStorageForPattern = new();
	private int _lastIndex = -1;

	private ItemAutomationPeer OnCreateItemAutomationPeerProtected(object? item)
	{
		ItemAutomationPeer spItemPeer = null;

		// Call the generated/base implementation
		// Note: In Uno, this is usually base.OnCreateItemAutomationPeerProtected(item)
		spItemPeer = OnCreateItemAutomationPeer(item);

		if (spItemPeer != null)
		{
			bool isGrouping = false;
			var spItemsControl = Owner as ItemsControl;

			if (spItemsControl != null)
			{
				isGrouping = spItemsControl.IsGrouping;

				// ItemAutomationPeerFactory sets this ItemsControlAP as parent of the ItemAutomationPeer. This is
				// not correct in case of grouping so we need to ensure, we set the correct parent while grouping.
				if (isGrouping)
				{
					UIElement? spItemsContainer = spItemPeer.GetContainer(); // Helper needed or cast to generic logic

					// Note: Internal method access required here.
					// Assuming get_ItemsPanelRoot equivalent exists in Uno
					var spPanel = spItemsControl.ItemsPanelRoot;
					var spItemsHostPanelModernCollection = ModernCollectionBasePanel.AsGeneratingPanel(spPanel); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).

					// We are scoping this change to only modern panels as they are the recommended and default panels used for grouping.
					if (spItemsHostPanelModernCollection != null && spItemsContainer != null)
					{
						var spItemsContainerAsDO = spItemsContainer as DependencyObject;
						int indexContainer = -1;

						// Internal method call on ModernCollectionBasePanel
						indexContainer = spItemsHostPanelModernCollection.IndexFromContainer(spItemsContainerAsDO);

						if (indexContainer > -1)
						{
							int indexGroup = -1;
							DependencyObject spHeaderElementAsDO = null;

							// Internal method calls
							spItemsHostPanelModernCollection.GetGroupInformationFromItemIndex(indexContainer, out indexGroup, out _, out _);
							spHeaderElementAsDO = spItemsHostPanelModernCollection.HeaderFromIndex(indexGroup);

							var spHeaderElementAsFE = spHeaderElementAsDO as FrameworkElement;

							if (spHeaderElementAsFE != null)
							{
								AutomationPeer spAutomationPeerForHeader = null;
								spAutomationPeerForHeader = spHeaderElementAsFE.GetOrCreateAutomationPeer();

								if (spAutomationPeerForHeader != null)
								{
									spItemPeer.SetParent(spAutomationPeerForHeader);
								}
							}
						}
					}
				}
			}

			// CopyTo logic in C++ implies returning the pointer. In C# we return the object.
			return spItemPeer;
		}

		return null;
	}

	// Corresponds to OnCollectionChanged in C++
	public void OnCollectionChanged(object sender, IVectorChangedEventArgs e)
	{
		// Note: In C#, this is usually handled via INotifyCollectionChanged
		// logic inside the peer, but porting the C++ logic explicitly:

		var action = e.CollectionChange;

		switch (action)
		{
			case CollectionChange.ItemRemoved:
				// Logic commented out in C++ source
				break;

			case CollectionChange.ItemChanged:
				// Logic commented out in C++ source
				break;

			case CollectionChange.Reset:
				ReleaseItemPeerStorage(null);
				break;
		}
	}

	// ItemContainerProvider implementation
	public IRawElementProviderSimple FindItemByProperty(
		IRawElementProviderSimple startAfter,
		AutomationProperty automationProperty,
		object value)
	{
		AutomationPeer pStartAfter = null;
		ItemsControl pOwner = Owner as ItemsControl;
		IList<object> pItems = null;
		ItemAutomationPeer pItemPeer = null;

		bool areEqual = false;
		bool bFound = false;
		bool bFoundInCache = false;

		// Property Values
		string strPropertyValue = value as string;
		AutomationControlType controlTypePropertyValue = AutomationControlType.Button;
		bool bIsSelectedPropertyValue = false;

		if (pOwner == null) return null;

		// Get list of all Items from ItemsControl
		// (this doesn't support Data virtualization, hence virtualized data item won't be part of it.)
		pItems = pOwner.Items;
		int nCount = pItems.Count;

		if (startAfter != null)
		{
			// In Uno/UWP, ProviderToPeer helper usually exists, or we get the peer from the provider
			pStartAfter = PeerFromProvider(startAfter);
		}

		// Find the index of the item from where to begin the search.
		if (pStartAfter != null)
		{
			// Casting logic
			var pStartAfterItemPeer = pStartAfter as ItemAutomationPeer;
			object pStartAfterItem = pStartAfterItemPeer?.Item;

			if (pStartAfterItem != null)
			{
				if (_lastIndex > -1 && _lastIndex < nCount)
				{
					var pItem = pItems[_lastIndex];
					areEqual = Equals(pStartAfterItem, pItem);
				}

				if (!areEqual)
				{
					for (int i = 0; i < nCount; i++)
					{
						var pItem = pItems[i];
						areEqual = Equals(pStartAfterItem, pItem);
						if (areEqual)
						{
							_lastIndex = i;
							break;
						}
					}
				}
			}
		}

		// As in WinUI, the reset is outside the startAfter block: a null startAfter searches from the first item.
		if (!areEqual)
		{
			_lastIndex = -1;
		}

		// Fetch the Property value based on property type
		AutomationProperty ePropertiesEnum = automationProperty;

		if (automationProperty == AutomationElementIdentifiers.AutomationIdProperty ||
			automationProperty == AutomationElementIdentifiers.NameProperty)
		{
			// Value is already retrieved as strPropertyValue above
		}
		else if (automationProperty == AutomationElementIdentifiers.ControlTypeProperty)
		{
			if (value is int valInt)
			{
				controlTypePropertyValue = (AutomationControlType)valInt;
			}
		}
		else if (automationProperty == SelectionItemPatternIdentifiers.IsSelectedProperty)
		{
			if (value is bool valBool)
			{
				bIsSelectedPropertyValue = valBool;
			}
		}
		else if (automationProperty == null)
		{
			// Empty property scenario
		}

		if (nCount > 0)
		{
			for (int i = _lastIndex + 1; i < nCount; i++)
			{
				var pItem = pItems[i];
				if (pItem != null)
				{
					GetItemPeerFromItemContainerCache(pItem, out pItemPeer, out bFoundInCache);

					if (pItemPeer == null)
					{
						GetItemPeerFromChildrenCache(pItem, out pItemPeer);
					}

					if (pItemPeer == null)
					{
						// This maps to OnCreateItemAutomationPeerProtected in C# usually
						pItemPeer = OnCreateItemAutomationPeerProtected(pItem);
					}

					if (pItemPeer == null) continue;

					if (automationProperty == null)
					{
						bFound = true;
					}
					else if (automationProperty == AutomationElementIdentifiers.AutomationIdProperty)
					{
						string strValue = pItemPeer.GetAutomationId();
						bFound = (strValue == strPropertyValue);
					}
					else if (automationProperty == AutomationElementIdentifiers.NameProperty)
					{
						string strValue = pItemPeer.GetName();
						bFound = (strValue == strPropertyValue);
					}
					else if (automationProperty == AutomationElementIdentifiers.ControlTypeProperty)
					{
						AutomationControlType controlTypeValue = pItemPeer.GetAutomationControlType();
						if (controlTypeValue == controlTypePropertyValue)
						{
							bFound = true;
						}
					}
					else if (automationProperty == SelectionItemPatternIdentifiers.IsSelectedProperty)
					{
						var selectorItem = pItemPeer as SelectorItemAutomationPeer;
						// Note: SelectorItemAutomationPeer.IsSelected is likely an internal property or access via Pattern
						bool bIsSelectedValue = selectorItem != null && selectorItem.IsSelected;

						if (bIsSelectedValue == bIsSelectedPropertyValue)
						{
							bFound = true;
						}
					}
					else
					{
						// Unsupported property
						throw new InvalidOperationException("UIA_OPERATION_CANNOT_BE_PERFORMED");
					}

					if (bFound)
					{
						bool foundInChildrenCache = false;
						_lastIndex = i;

						var pContainerItemPeer = pItemPeer.GetContainerPeer() as AutomationPeer;

						// Note: In C++ put_EventsSource is called on AutomationPeer. 
						// In C#, EventsSource is a property.
						if (pContainerItemPeer != null)
						{
							pContainerItemPeer.EventsSource = pItemPeer;
						}

						if (!bFoundInCache)
						{
							if (_itemPeerStorageForPattern == null)
							{
								_itemPeerStorageForPattern = new List<ItemAutomationPeer>();
							}
							_itemPeerStorageForPattern.Add(pItemPeer);
						}

						// Handling Grouping/Orphaned peers
						if (_itemPeerStorage != null)
						{
							int index = _itemPeerStorage.IndexOf(pItemPeer);
							foundInChildrenCache = index != -1;
						}

						if (!foundInChildrenCache)
						{
							// CoreImports::SetAutomationPeerParent logic. 
							// In Uno, this is usually pItemPeer.SetParent(this);
							pItemPeer.SetParent(this);
						}

						return ProviderFromPeer(pItemPeer);
					}
				}
			}
		}

		return null;
	}

	private void GetItemPeerFromItemContainerCache(object pItem, out ItemAutomationPeer ppItemPeer, out bool bFoundInCache)
	{
		ppItemPeer = null;
		bFoundInCache = false;

		if (_itemPeerStorageForPattern == null)
		{
			_itemPeerStorageForPattern = new List<ItemAutomationPeer>();
			return;
		}

		int nCount = _itemPeerStorageForPattern.Count;
		if (nCount > 0)
		{
			foreach (var pItemPeer in _itemPeerStorageForPattern)
			{
				if (pItemPeer != null)
				{
					object pItemFromPeer = pItemPeer.Item;
					if (Equals(pItemFromPeer, pItem))
					{
						bFoundInCache = true;
						ppItemPeer = pItemPeer;
						break;
					}
				}
			}
		}
	}

	private void GetItemPeerFromChildrenCache(object pItem, out ItemAutomationPeer ppItemPeer)
	{
		ppItemPeer = null;

		if (_itemPeerStorage != null && _itemPeerStorage.Count > 0)
		{
			foreach (var pItemPeer in _itemPeerStorage)
			{
				if (pItemPeer != null)
				{
					object pItemFromPeer = pItemPeer.Item;
					if (Equals(pItemFromPeer, pItem))
					{
						ppItemPeer = pItemPeer;
						break;
					}
				}
			}
		}
	}

	// Corresponds to CreateItemAutomationPeerImpl
	internal ItemAutomationPeer CreateItemAutomationPeerImpl(object item)
	{
		if (item != null)
		{
			ItemAutomationPeer itemPeer = null;
			bool foundInCache = false;

			GetItemPeerFromItemContainerCache(item, out itemPeer, out foundInCache);

			if (itemPeer == null)
			{
				GetItemPeerFromChildrenCache(item, out itemPeer);
			}

			if (itemPeer == null)
			{
				itemPeer = OnCreateItemAutomationPeerProtected(item);
			}

			if (itemPeer == null) return null;

			AutomationPeer containerItemPeer = itemPeer.GetContainerPeer() as AutomationPeer;
			if (containerItemPeer != null)
			{
				containerItemPeer.EventsSource = itemPeer;
			}

			if (!foundInCache)
			{
				var itemsControl = Owner as ItemsControl;
				bool isGrouping = itemsControl != null && itemsControl.IsGrouping;

				if (isGrouping && containerItemPeer == null)
				{
					// We are in a grouped scenario but the panel is not created yet...
					// Don't cache if this is the case.
				}
				else
				{
					if (_itemPeerStorageForPattern == null)
						_itemPeerStorageForPattern = new List<ItemAutomationPeer>();

					_itemPeerStorageForPattern.Add(itemPeer);
				}
			}

			return itemPeer;
		}

		return null;
	}

	public int GetPositionInSetHelper(UIElement pItemContainer)
	{
		var spItemsControl = Owner as ItemsControl;
		if (spItemsControl == null) return -1;

		int itemIndex = -1;
		var spContainerAsDO = pItemContainer as DependencyObject;

		if (spContainerAsDO == null) return -1;

		itemIndex = spItemsControl.IndexFromContainer(spContainerAsDO);

		if (itemIndex != -1)
		{
			bool isGrouping = spItemsControl.IsGrouping;

			if (isGrouping)
			{
				var spItemsHostPanel = spItemsControl.ItemsPanelRoot; // Assuming access to this
				var spModernPanel = ModernCollectionBasePanel.AsGeneratingPanel(spItemsHostPanel); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).

				if (spModernPanel != null)
				{
					int indexOfGroup = -1;
					int indexInsideGroup = -1;
					int countInGroup = -1;

					spModernPanel.GetGroupInformationFromItemIndex(itemIndex, out indexOfGroup, out indexInsideGroup, out countInGroup);
					itemIndex = indexInsideGroup;
				}
				else
				{
					// set to -2 so eventually it's default as we do not support old style grouping atm
					itemIndex = -2;
				}
			}

			// As index is 0 based and position is 1 based
			return itemIndex + 1;
		}

		return -1;
	}

	public int GetSizeOfSetHelper(UIElement pItemContainer)
	{
		var spItemsControl = Owner as ItemsControl;
		if (spItemsControl == null) return -1;

		int count = -1;
		bool isGrouping = spItemsControl.IsGrouping;

		if (!isGrouping)
		{
			var spItems = spItemsControl.Items;
			if (spItems != null)
			{
				count = spItems.Count;
				return count;
			}
		}
		else
		{
			var spItemsHostPanel = spItemsControl.ItemsPanelRoot;
			var spModernPanel = ModernCollectionBasePanel.AsGeneratingPanel(spItemsHostPanel); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).

			if (spModernPanel != null)
			{
				int itemIndex = -1;
				int indexOfGroup = -1;
				int indexInsideGroup = -1;
				int countInGroup = -1;
				var spContainerAsDO = pItemContainer as DependencyObject;

				if (spContainerAsDO != null)
				{
					itemIndex = spItemsControl.IndexFromContainer(spContainerAsDO);
					spModernPanel.GetGroupInformationFromItemIndex(itemIndex, out indexOfGroup, out indexInsideGroup, out countInGroup);

					return countInGroup;
				}
			}
		}

		return -1;
	}

	internal void RemoveItemAutomationPeerFromStorage(ItemAutomationPeer pItemPeer, bool forceRemoveItemPeer)
	{
		// Note: C++ uses ctl::addref_interface(this) to prevent destruction. 
		// In C# managed memory handles this, provided the stack holds a reference.

		bool removeItemAP = true;

		if (pItemPeer != null && !forceRemoveItemPeer)
		{
			var containerAP = pItemPeer.GetContainerPeer() as FrameworkElementAutomationPeer;

			if (containerAP != null)
			{
				// Logic to check ListViewItemAutomationPeer and IsControlElement
				// Assuming Uno specific interfaces or casting
				var listViewItemAutomationPeer = containerAP as ListViewItemAutomationPeer;

				if (listViewItemAutomationPeer != null)
				{
					bool isControlElement = containerAP.IsControlElement();

					if (!isControlElement)
					{
						var ownerElement = containerAP.Owner as UIElement;

						if (ownerElement != null)
						{
							// CoreImports::FocusManager_GetFirstFocusableElement
							// Mapping to Uno equivalent:
							var focusableItemChildStop = Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(ownerElement);

							if (focusableItemChildStop != null)
							{
								// Internal method on ListViewItemAP?
								// listViewItemAutomationPeer.SetRemovableItemAutomationPeer(pItemPeer);
								removeItemAP = false;
							}
						}
					}
				}
			}
		}

		if (_itemPeerStorageForPattern != null && removeItemAP)
		{
			int index = _itemPeerStorageForPattern.IndexOf(pItemPeer);
			bool found = index != -1;

			if (found)
			{
				bool foundInStorage = false;
				if (_itemPeerStorage != null)
				{
					foundInStorage = _itemPeerStorage.Contains(pItemPeer);
				}

				// if foundInStorage is TRUE, that means ItemsControlAP still referring to the Peer.
				if (!foundInStorage && pItemPeer != null)
				{
					// pItemPeer.ReleaseEventsSourceLink(); // Internal cleanup
					// pItemPeer.ReleaseItemAndParent();  // Internal cleanup
				}
				_itemPeerStorageForPattern.RemoveAt(index);
			}
		}
	}

	internal void ReleaseItemPeerStorage(IList<ItemAutomationPeer> pItemPeerStorage)
	{
		if (_itemPeerStorage != null && _itemPeerStorage.Count > 0)
		{
			// Create a copy to iterate safely if modifying
			var storageCopy = new List<ItemAutomationPeer>(_itemPeerStorage);

			foreach (var pItemPeer in storageCopy)
			{
				bool found = false;
				if (pItemPeerStorage != null)
				{
					found = pItemPeerStorage.Contains(pItemPeer);
				}

				if (!found && _itemPeerStorageForPattern != null)
				{
					found = _itemPeerStorageForPattern.Contains(pItemPeer);
				}

				if (!found)
				{
					// Internal C++ Cleanup calls
					// pItemPeer.ReleaseEventsSourceLink();
					// pItemPeer.ReleaseItemAndParent();
				}
			}
		}

		_itemPeerStorage?.Clear();
	}

	internal void AddItemAutomationPeerToItemPeerStorage(ItemAutomationPeer pItemPeer)
	{
		if (pItemPeer == null) return;

		if (_itemPeerStorage == null)
		{
			_itemPeerStorage = new List<ItemAutomationPeer>();
		}

		if (!_itemPeerStorage.Contains(pItemPeer))
		{
			_itemPeerStorage.Add(pItemPeer);
		}
	}

	internal void GenerateEventsSourceForContainerItemPeer(FrameworkElementAutomationPeer pItemContainerAP)
	{
		ItemsControl pOwner = Owner as ItemsControl;
		if (pOwner == null || pItemContainerAP == null) return;

		UIElement pItemContainer = pItemContainerAP.Owner;
		DependencyObject pItemContainerAsDO = pItemContainer as DependencyObject;
		if (pItemContainerAsDO == null) return;

		// GetItemOrContainerFromContainer -> Internal ItemsControl method
		object pItem = pOwner.ItemFromContainer(pItemContainerAsDO);

		AutomationPeer pOldEventsSource = pItemContainerAP.EventsSource;
		if (pOldEventsSource != null)
		{
			var pOldItemPeer = pOldEventsSource as ItemAutomationPeer;
			if (pOldItemPeer != null)
			{
				if (Equals(pOldItemPeer.Item, pItem))
				{
					return;
				}
			}
		}

		if (pItem != null)
		{
			ItemAutomationPeer pItemPeer = null;
			bool foundInCache = false;

			GetItemPeerFromItemContainerCache(pItem, out pItemPeer, out foundInCache);

			if (pItemPeer == null)
				GetItemPeerFromChildrenCache(pItem, out pItemPeer);

			if (pItemPeer == null)
				pItemPeer = OnCreateItemAutomationPeerProtected(pItem);

			if (pItemPeer != null)
			{
				pItemContainerAP.EventsSource = pItemPeer;
				if (!foundInCache)
				{
					if (_itemPeerStorageForPattern == null) _itemPeerStorageForPattern = new List<ItemAutomationPeer>();
					_itemPeerStorageForPattern.Add(pItemPeer);
				}
			}
		}
	}

	public static void GenerateAutomationPeerEventsSourceStatic(FrameworkElementAutomationPeer pItemContainerAP, AutomationPeer pAPParent)
	{
		ItemsControlAutomationPeer spParentItemsControl = pAPParent as ItemsControlAutomationPeer;

		if (spParentItemsControl == null)
		{
			var spScrollViewerAP = pAPParent as ScrollViewerAutomationPeer;
			if (spScrollViewerAP != null)
			{
				var spEventsSourceAP = spScrollViewerAP.EventsSource;
				spParentItemsControl = spEventsSourceAP as ItemsControlAutomationPeer;

				if (spParentItemsControl == null)
				{
					var spScrollViewerAsUie = spScrollViewerAP.Owner;
					var spScrollViewerAsFE = spScrollViewerAsUie as FrameworkElement;
					var spTemplatedParent = spScrollViewerAsFE?.GetTemplatedParent();
					var spTemplatedParentAsIC = spTemplatedParent as ItemsControl;

					if (spTemplatedParentAsIC != null)
					{
						spEventsSourceAP = FrameworkElementAutomationPeer.CreatePeerForElement(spTemplatedParentAsIC);
						// Or GetOrCreateAutomationPeer logic

						if (spEventsSourceAP != null)
						{
							spScrollViewerAP.EventsSource = spEventsSourceAP;
							spParentItemsControl = spEventsSourceAP as ItemsControlAutomationPeer;
						}
					}
				}
			}
			else
			{
				// Logic for ListViewBaseHeaderItemAutomationPeer or GroupItemAutomationPeer
				// These are internal interfaces usually (IListViewBaseHeaderItemAutomationPeer)

				// Note: Simplified logic assuming internal accessors exist:
				// var headerPeer = pAPParent as ListViewBaseHeaderItemAutomationPeer;
				// if (headerPeer != null) spParentItemsControl = headerPeer.ParentItemsControlAutomationPeer;
			}
		}

		if (spParentItemsControl != null)
		{
			spParentItemsControl.GenerateEventsSourceForContainerItemPeer(pItemContainerAP);
		}
	}

	// Note: ProviderFromPeer and PeerFromProvider are inherited from AutomationPeer base class
}