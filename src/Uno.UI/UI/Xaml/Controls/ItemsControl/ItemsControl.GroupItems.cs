#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.CompilerServices;
using DirectUI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;
using Uno.UI.Helpers.Boxes;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

// What WinUI's ItemContainerGenerator does for a panel that doesn't generate its own containers: the panel gets one
// GroupItem per group, and the panel in that GroupItem's template gets the group's item containers.
// Uno has no generator, so how it is done is Uno-only: GroupItem.Containers, and keeping the containers of a group across
// a change by position and then by item identity.
partial class ItemsControl
{
	private static readonly object s_nullItem = new();

	private ItemsControlGroupHeaderMapping? _groupHeaderMapping;

	// The collection of the group whose change is being applied, when the change is one group's.
	private object? _changedGroupSource;

	private protected virtual bool SupportsGroupItems => true;

	// Not GetGroupStyle(), which asks a GroupStyleSelector about a null group.
	private bool UsesGroupItems
		=> SupportsGroupItems
			&& CustomItemsHost is null
			&& CollectionGroups is not null
			&& (GroupStyle.Count > 0 || GroupStyleSelector is not null);

	// The GroupItem that has this items control as its template part.
	internal GroupItem? HostingGroupItem { private get; set; }

	private GroupItem? OwningGroupItem
		=> HostingGroupItem is { ItemsOwner: not null } groupItem && groupItem.GetTemplatedItemsControl() == this
			? groupItem
			: null;

	private bool HasGroupItems
		=> ItemsPanelRoot is { } panel && panel.Children.Count > 0 && IsOwnGroupItem(panel.Children[0]);

	private bool IsOwnGroupItem(DependencyObject element)
		=> element is GroupItem groupItem && groupItem.ItemsOwner == this;

	private IEnumerable<GroupItem> GeneratedGroupItems
		=> ItemsPanelRoot?.Children.OfType<GroupItem>().Where(IsOwnGroupItem) ?? Enumerable.Empty<GroupItem>();

	private void UpdateGroupItems(NotifyCollectionChangedEventArgs? args)
	{
		var panel = ItemsPanelRoot;

		var previous = new Dictionary<ICollectionViewGroup, GroupItem>();
		foreach (var child in panel.Children.ToArray())
		{
			if (child is GroupItem groupItem && IsOwnGroupItem(groupItem) && groupItem.GetCollectionViewGroup() is { } group)
			{
				previous[group] = groupItem;
				continue;
			}

			// Left from before the source or the group style made this control group.
			panel.Children.Remove(child);
			if (child.IsOwnContainer)
			{
				// The element is the item: cleaning up would otherwise take its content for one.
				CleanUpContainer(child, child);
			}
			else
			{
				CleanUpContainer(child);
			}

			child.ClearValue(IndexForItemContainerProperty);
		}

		var groupItems = new List<GroupItem>();
		GroupItem? changedGroupItem = null;
		foreach (var group in CollectionGroups.OfType<ICollectionViewGroup>())
		{
			if (!previous.Remove(group, out var groupItem))
			{
				groupItem = new GroupItem { IsGeneratedContainer = true };
			}

			if (_changedGroupSource is { } source && (ReferenceEquals(group.GroupItems, source) || ReferenceEquals(group.Group, source)))
			{
				changedGroupItem = groupItem;
			}

			groupItem.PrepareItemContainer(group, this, ((IGeneratorHost)this).GetGroupStyle(group, 0));
			groupItems.Add(groupItem);
		}

		foreach (var groupItem in previous.Values)
		{
			ReleaseGroupItem(groupItem);
			panel.Children.Remove(groupItem);
		}

		var insertedIndex = 0;
		var insertedCount = 0;
		if (args is null or { Action: NotifyCollectionChangedAction.Reset })
		{
			// New templates, or a reset: the containers it concerns are generated again.
			foreach (var groupItem in groupItems)
			{
				if (changedGroupItem is null || groupItem == changedGroupItem)
				{
					ReleaseGroupContainers(groupItem);
				}
			}
		}
		else if (changedGroupItem is not null)
		{
			// Equal items can only be told apart by their position, which the change reports.
			if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
			{
				var index = args.Action == NotifyCollectionChangedAction.Remove ? args.OldStartingIndex : args.NewStartingIndex;
				ReleaseGroupContainersAt(changedGroupItem, index, args.OldItems?.Count ?? 0);
			}

			if (args.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Replace && args.NewStartingIndex >= 0)
			{
				insertedIndex = args.NewStartingIndex;
				insertedCount = args.NewItems?.Count ?? 0;
			}
		}

		// Before any group gets a new item: one that is its own container can only be in one panel at a time.
		foreach (var groupItem in groupItems)
		{
			ReleaseRemovedContainers(groupItem);
		}

		SyncChildren(panel, groupItems);

		// The containers are indexed in the flat view of all the groups.
		var startIndex = 0;
		foreach (var groupItem in groupItems)
		{
			var isChanged = groupItem == changedGroupItem;
			ReconcileGroupContainers(
				groupItem,
				groupItem.GetTemplatedItemsControl(),
				startIndex,
				isChanged ? insertedIndex : 0,
				isChanged ? insertedCount : 0);

			startIndex += groupItem.GetCollectionViewGroup()?.GroupItems.Count ?? 0;
		}
	}

	// For a template part that gets its panel, or has it reset, after its GroupItem was generated.
	private void UpdateGroupContainers(GroupItem groupItem, ItemsControl itemsControl)
	{
		if (groupItem.GetCollectionViewGroup() is not { } group || CollectionGroups is not { } groups)
		{
			return;
		}

		ReleaseRemovedContainers(groupItem);

		var startIndex = groups
			.OfType<ICollectionViewGroup>()
			.TakeWhile(other => other != group)
			.Sum(other => other.GroupItems.Count);

		ReconcileGroupContainers(groupItem, itemsControl, startIndex, 0, 0);
	}

	// Gives each item of the group its container, keeping the ones already there. The inserted range gets new ones.
	private void ReconcileGroupContainers(GroupItem groupItem, ItemsControl? itemsControl, int startIndex, int insertedIndex, int insertedCount)
	{
		if (groupItem.GetCollectionViewGroup() is not { } group || itemsControl?.ItemsPanelRoot is not { } panel)
		{
			return;
		}

		var items = group.GroupItems;
		if (insertedCount == 0 && HoldsItems(groupItem, items, panel))
		{
			// Only where the group starts in the flat view can have changed.
			var held = groupItem.Containers;
			for (var i = 0; i < held.Count; i++)
			{
				var container = held[i].Container;
				if (container.GetValue(IndexForItemContainerProperty) is not int index || index != startIndex + i)
				{
					container.SetValue(IndexForItemContainerProperty, Boxer.Box(startIndex + i));
				}
			}

			return;
		}

		var old = groupItem.Containers.ToArray();
		var kept = new DependencyObject?[items.Count];
		var used = new bool[old.Length];
		bool IsInserted(int i) => i >= insertedIndex && i < insertedIndex + insertedCount;

		for (var i = 0; i < items.Count; i++)
		{
			var j = i < insertedIndex ? i : i - insertedCount;
			if (!IsInserted(i) && j < old.Length && IsSameItem(old[j].Item, items[i]))
			{
				kept[i] = old[j].Container;
				used[j] = true;
			}
		}

		// Then the items that moved.
		var unused = new Dictionary<object, Queue<DependencyObject>>(ItemIdentityComparer.Instance);
		for (var j = 0; j < old.Length; j++)
		{
			if (used[j])
			{
				continue;
			}

			var key = old[j].Item ?? s_nullItem;
			if (!unused.TryGetValue(key, out var queue))
			{
				unused[key] = queue = new();
			}

			queue.Enqueue(old[j].Container);
		}

		for (var i = 0; i < items.Count; i++)
		{
			if (kept[i] is null && !IsInserted(i) && unused.TryGetValue(items[i] ?? s_nullItem, out var queue) && queue.TryDequeue(out var container))
			{
				kept[i] = container;
			}
		}

		foreach (var (item, queue) in unused)
		{
			while (queue.TryDequeue(out var container))
			{
				ReleaseGroupContainer(item == s_nullItem ? null : item, container);
			}
		}

		var containers = new List<(object? Item, DependencyObject Container)>(items.Count);
		for (var i = 0; i < items.Count; i++)
		{
			var index = startIndex + i;
			if (kept[i] is { } container)
			{
				container.SetValue(IndexForItemContainerProperty, Boxer.Box(index));
			}
			else
			{
				container = GetContainerForIndex(index);
				PrepareContainerForIndex(container, index);
			}

			containers.Add((items[i], container));
		}

		// Replaced at once, so that preparing a container still finds the ones that are being reused.
		groupItem.Containers.Clear();
		groupItem.Containers.AddRange(containers);

		SyncChildren(panel, containers.Select(entry => entry.Container).OfType<UIElement>().Distinct().ToList());
	}

	// Whether the panel has the group's containers, one per item and in order.
	private static bool HoldsItems(GroupItem groupItem, IObservableVector<object> items, Panel panel)
	{
		var containers = groupItem.Containers;
		if (panel.Children.Count != containers.Count || !MatchesItems(containers, items))
		{
			return false;
		}

		for (var i = 0; i < containers.Count; i++)
		{
			if (!ReferenceEquals(panel.Children[i], containers[i].Container))
			{
				return false;
			}
		}

		return true;
	}

	private static bool MatchesItems(List<(object? Item, DependencyObject Container)> containers, IObservableVector<object> items)
	{
		if (containers.Count != items.Count)
		{
			return false;
		}

		for (var i = 0; i < containers.Count; i++)
		{
			if (!IsSameItem(containers[i].Item, items[i]))
			{
				return false;
			}
		}

		return true;
	}

	private static bool IsSameItem(object? x, object? y)
		=> ItemIdentityComparer.Instance.Equals(x ?? s_nullItem, y ?? s_nullItem);

	private void ReleaseRemovedContainers(GroupItem groupItem)
	{
		if (groupItem.GetCollectionViewGroup() is not { } group
			|| groupItem.Containers.Count == 0
			|| MatchesItems(groupItem.Containers, group.GroupItems))
		{
			return;
		}

		var items = new Dictionary<object, int>(ItemIdentityComparer.Instance);
		foreach (var item in group.GroupItems)
		{
			var key = item ?? s_nullItem;
			items[key] = items.GetValueOrDefault(key) + 1;
		}

		for (var i = 0; i < groupItem.Containers.Count; i++)
		{
			var (item, container) = groupItem.Containers[i];
			var key = item ?? s_nullItem;
			if (items.GetValueOrDefault(key) > 0)
			{
				items[key]--;
			}
			else
			{
				groupItem.Containers.RemoveAt(i--);
				ReleaseGroupContainer(item, container);
			}
		}
	}

	private void ReleaseGroupContainer(object? item, DependencyObject container)
	{
		// Not GetVisualTreeParent: a SelectorItem answers that with its Selector.
		if (container is UIElement element && VisualTreeHelper.GetParent(element) is Panel parent)
		{
			parent.Children.Remove(element);
		}

		CleanUpContainer(container, item);
		container.ClearValue(IndexForItemContainerProperty);
	}

	private void ReleaseGroupContainersAt(GroupItem groupItem, int index, int count)
	{
		for (; count > 0 && index >= 0 && index < groupItem.Containers.Count; count--)
		{
			var (item, container) = groupItem.Containers[index];
			groupItem.Containers.RemoveAt(index);
			ReleaseGroupContainer(item, container);
		}
	}

	internal void ReleaseGroupContainers(GroupItem groupItem)
		=> ReleaseGroupContainersAt(groupItem, 0, groupItem.Containers.Count);

	private void ReleaseGroupItem(GroupItem groupItem)
	{
		ReleaseGroupContainers(groupItem);
		groupItem.ClearContainerForItem();
	}

	private void ReleaseGroupItems()
	{
		foreach (var groupItem in GeneratedGroupItems.ToArray())
		{
			ReleaseGroupItem(groupItem);
			ItemsPanelRoot.Children.Remove(groupItem);
		}
	}

	// Makes the panel's children the given elements, moving rather than re-adding the ones it already has.
	private static void SyncChildren(Panel panel, IReadOnlyList<UIElement> elements)
	{
		var children = panel.Children;
		for (var i = 0; i < elements.Count; i++)
		{
			var element = elements[i];
			if (i < children.Count && children[i] == element)
			{
				continue;
			}

			var current = children.IndexOf(element);
			if (current >= 0)
			{
				children.Move((uint)current, (uint)i);
			}
			else
			{
				(VisualTreeHelper.GetParent(element) as Panel)?.Children.Remove(element);
				children.Insert(i, element);
			}
		}

		while (children.Count > elements.Count)
		{
			children.RemoveAt(children.Count - 1);
		}
	}

	// Values such as strings and numbers are the same item when equal, objects only when they are the same instance.
	private sealed class ItemIdentityComparer : IEqualityComparer<object>
	{
		public static ItemIdentityComparer Instance { get; } = new();

		public new bool Equals(object? x, object? y) => x is string or ValueType ? x.Equals(y) : ReferenceEquals(x, y);

		public int GetHashCode(object obj) => obj is string or ValueType ? obj.GetHashCode() : RuntimeHelpers.GetHashCode(obj);
	}

	// The group header lookups that ListViewBase's keyboard navigation needs from a panel that isn't a custom items host.
	private sealed class ItemsControlGroupHeaderMapping(ItemsControl owner) : IGroupHeaderMapping
	{
		public object? GroupFromHeader(DependencyObject header)
			=> owner.IsOwnGroupItem(header) ? ((GroupItem)header).GetCollectionViewGroup() : null;

		public DependencyObject? HeaderFromGroup(object? group)
			=> owner.GeneratedGroupItems.FirstOrDefault(groupItem => groupItem.GetCollectionViewGroup() == group);

		public int IndexFromHeader(DependencyObject header, bool excludeHiddenEmptyGroups)
		{
			var index = 0;
			foreach (var groupItem in owner.GeneratedGroupItems)
			{
				if (groupItem == header)
				{
					return index;
				}

				if (!excludeHiddenEmptyGroups || groupItem.Visibility == Visibility.Visible)
				{
					index++;
				}
			}

			return -1;
		}

		public DependencyObject? HeaderFromIndex(int index)
			=> owner.GeneratedGroupItems.ElementAtOrDefault(index);

		public DependencyObject? GroupHeaderContainerFromItemContainer(DependencyObject itemContainer)
			=> owner.GeneratedGroupItems.FirstOrDefault(groupItem => groupItem.Containers.Any(c => c.Container == itemContainer));
	}
}
