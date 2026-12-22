#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Data;
using Uno.Extensions;
using Uno.Foundation.Logging;

namespace Microsoft.UI.Xaml.Controls;

partial class GroupItem
{
	private WeakReference<ItemsControl>? _itemsOwner;

	public GroupItem()
	{
		DefaultStyleKey = typeof(GroupItem);
	}

	// The control whose group this one presents, null for a GroupItem that the app declares itself.
	internal ItemsControl? ItemsOwner => _itemsOwner is not null && _itemsOwner.TryGetTarget(out var owner) ? owner : null;

	// Uno-only: WinUI's ItemContainerGenerator keeps track of the containers of a group, and Uno has none.
	// The group's item containers, which the owner generates into the panel of the template's ItemsControl.
	internal List<(object? Item, DependencyObject Container)> Containers { get; } = new();

	private void OnItemsControlPartApplied(ItemsControl? previous)
	{
		if (ItemsOwner is not { } owner)
		{
			return;
		}

		if (previous is not null && previous != m_tpItemsControl)
		{
			// The containers move to the panel of the new part.
			owner.ReleaseGroupContainers(this);
		}

		if (m_tpItemsControl is { } itemsControl)
		{
			itemsControl.HostingGroupItem = this;
		}
		else if (this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn("The GroupItem template has no ItemsControl named 'ItemsControl', so the items of its group aren't shown.");
		}
	}

	// MUX Reference GroupItem_Partial.cpp, PrepareItemContainer.
	// TODO Uno: there is no ItemContainerGenerator to take the GroupStyle from, and GroupStyle.ContainerStyle is not
	// implemented (#168).
	internal void PrepareItemContainer(ICollectionViewGroup group, ItemsControl itemsControl, GroupStyle? groupStyle)
	{
		_itemsOwner ??= new(itemsControl);
		m_wrParentListViewBaseWeakRef = itemsControl is ListViewBase listViewBase ? new(listViewBase) : null;

		// The template's ItemsControl binds to GroupItems.
		DataContext = group;
		SetCollectionViewGroup(group);
		Content = group.Group;
		ContentTemplate = groupStyle?.HeaderTemplate;
		ContentTemplateSelector = groupStyle?.HeaderTemplateSelector;

		if (groupStyle is { HidesIfEmpty: true } && group.GroupItems.Count == 0)
		{
			Visibility = Visibility.Collapsed;
		}
		else
		{
			ClearValue(VisibilityProperty);
		}
	}

	// MUX Reference GroupItem_Partial.cpp, ClearContainerForItem.
	internal void ClearContainerForItem()
	{
		m_wrParentListViewBaseWeakRef = null;
		SetCollectionViewGroup(null);

		// Null rather than cleared: the inherited DataContext would be bound to GroupItems while still in the panel.
		DataContext = null;
		ClearValue(ContentProperty);
		ClearValue(ContentTemplateProperty);
		ClearValue(ContentTemplateSelectorProperty);
	}
}
