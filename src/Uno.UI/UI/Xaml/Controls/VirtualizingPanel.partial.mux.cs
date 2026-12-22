// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VirtualizingPanel_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

partial class VirtualizingPanel
{
	/// <summary>
	/// Initializes a new instance of the VirtualizingPanel class.
	/// </summary>
	public VirtualizingPanel()
	{
	}

#if HAS_UNO
	// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
	// The timer is stopped by its first tick (FillBuffers).

	// Original destructor logic (not executed):
	// auto spFillBuffersTimer = m_tpFillBuffersTimer.GetSafeReference();
	// if (spFillBuffersTimer)
	// {
	//     ASSERT(m_fillBufferTimerTickToken.value);
	//     IGNOREHR(spFillBuffersTimer->remove_Tick(m_fillBufferTimerTickToken));
	//     IGNOREHR(spFillBuffersTimer->Stop());
	// }
#endif

	// The generator associated with this panel.
	private protected ItemContainerGenerator? GetItemContainerGenerator(
		ItemsControl? pItemsControlHint)
	{
		ItemContainerGenerator? pValue = null;
		var spGenerator = GetGenerator(pItemsControlHint);
		if (spGenerator is not null)
		{
			if (!m_bGeneratorHooked)
			{
				// TODO Uno: Investigate potential leak: the generator holds this panel strongly, WinUI's ClassMemberEventHandler does not.
				spGenerator.ItemsChanged += OnItemsChangedHandler;
				spGenerator.RemoveAll();
			}

			m_bGeneratorHooked = true;
			pValue = spGenerator;
		}

		return pValue;
	}

	// public api version
	/// <summary>
	/// Gets the generator associated with this panel.
	/// </summary>
	public ItemContainerGenerator? ItemContainerGenerator => GetItemContainerGenerator(null);

	// we don't wont to depent on ItemContainerGenerator type
	// thus we allow to create any type to use as generator for item's container
	private ItemContainerGenerator? GetGenerator(
		ItemsControl? pItemsControlHint = null)
	{
		ItemsControl? spOwner;

		// this method is on a very hot path and getting the ItemsHost is very expensive.
		if (pItemsControlHint is not null)
		{
			// fast path is giving out hints
			spOwner = pItemsControlHint;
		}
		else
		{
			// have to do a slow lookup.
			spOwner = ItemsControl.GetItemsOwner(this);
		}

		// TODO: Check owner is NULL
		// Report Error VirtualizingPanel_ItemsControlNotFound
		// Bug#95997
		if (spOwner is null)
		{
			throw new InvalidOperationException();
		}

		return spOwner.ItemContainerGenerator;
	}

	private void OnItemsChangedHandler(
		object sender,
		ItemsChangedEventArgs args)
	{
		// OnItemsChangedHandler can only be raised from the ItemsContainerGenerator
		// thus if we're not an ItemsHost anymore then there's nothing for this panel
		// todo
		if (!IsItemsHost)
		{
			return;
		}

		OnItemsChangedInternal(sender, args);
		InvalidateMeasure();
	}

	private protected virtual void OnItemsChangedInternal(
		object sender,
		ItemsChangedEventArgs args)
	{
		var action = (CollectionChange)args.Action;

		switch (action)
		{
			case CollectionChange.Reset:
				{
					var spChildren = Children;
					var nChildrenCount = spChildren.Count;
					if (nChildrenCount > 0)
					{
						spChildren.Clear();
						var spGenerator = GetGenerator();
						spGenerator!.RemoveAll();
						OnClearChildrenInternal();
					}

					// reset the startup loading optimization
					m_bShouldMeasureBuffers = false;
				}
				break;

			default:
				break;
		}

		OnItemsChanged(sender, args);
	}

	/// <summary>
	/// Adds the specified UIElement to the Children collection of a VirtualizingPanel element.
	/// </summary>
	/// <param name="child">The UIElement to add to the collection.</param>
	protected void AddInternalChild(UIElement child) => Children.Add(child);

	/// <summary>
	/// Adds the specified UIElement to the collection of a VirtualizingPanel element at the specified index position.
	/// </summary>
	/// <param name="index">The index position within the collection at which the child element is inserted.</param>
	/// <param name="child">The UIElement to add to the collection.</param>
	protected void InsertInternalChild(int index, UIElement child) => Children.Insert(index, child);

	/// <summary>
	/// Removes child elements from the Children collection.
	/// </summary>
	/// <param name="index">The beginning index position within the collection at which the first child element is removed.</param>
	/// <param name="range">The total number of child elements to remove from the collection.</param>
	protected void RemoveInternalChildRange(int index, int range)
	{
		var spChildren = Children;
		for (var i = index + range; i > index;)
		{
			spChildren.RemoveAt(--i);
		}
	}

	// Called when the Items collection associated with the containing ItemsControl changes.
	/// <summary>
	/// Called when the Items collection that is associated with the ItemsControl for this Panel changes.
	/// </summary>
	/// <param name="sender">The object that raised the event.</param>
	/// <param name="args">Provides data for the ItemsChanged event.</param>
	protected virtual void OnItemsChanged(object sender, ItemsChangedEventArgs args)
	{
		// should be overridden by concrete class.
	}

	// Called when the UI collection of children is cleared by the base Panel class.
	/// <summary>
	/// Called when the collection of child elements is cleared by the base Panel class.
	/// </summary>
	protected virtual void OnClearChildren()
	{
		// should be overridden by concrete class.
	}

	// Generates the item at the specified index and calls BringIntoView on it.
	/// <summary>
	/// Generates the item at the specified index location and makes it visible.
	/// </summary>
	/// <param name="index">The index position of the item that is generated and made visible.</param>
	protected virtual void BringIndexIntoView(int index)
	{
		// should be overridden by concrete class.
	}

	// need access from ItemsControl
	internal virtual void OnClearChildrenInternal() => OnClearChildren();

	// Get the index of the item from group view.
	// Returns the group index + fractional position within the group.
	private protected double GetIndexInGroupView(uint index)
	{
		uint totalItemsTraversed = 0;
		uint nCurrentGroupItemCount = 0;
		double groupIndex = index;

		var spGenerator = ItemContainerGenerator!;
		if (spGenerator.m_bIsGrouping)
		{
			groupIndex = 0;
			var spView = spGenerator.View;
			do
			{
				var spCurrentItem = spView[(int)groupIndex];
				// TODO Uno: ItemContainerGenerator.GetItemsCount has to become internal.
				nCurrentGroupItemCount = ItemContainerGenerator.GetItemsCount(spCurrentItem);
				totalItemsTraversed += nCurrentGroupItemCount;
				groupIndex++;
			}
			while (totalItemsTraversed < index);

			groupIndex--;
			if (nCurrentGroupItemCount > 0)
			{
				groupIndex += (double)(index - totalItemsTraversed + nCurrentGroupItemCount) / nCurrentGroupItemCount;
			}
		}

		return groupIndex;
	}

	// Buffers are not filled during the first measure pass to faster startup.
	// Instead we dispatch InvalidateMeasure to trigger filling buffers after first layout is complete.
	private protected void SetFillBuffersTimer()
	{
		if (!m_bShouldMeasureBuffers)
		{
			m_bShouldMeasureBuffers = true;

			if (m_tpFillBuffersTimer is not null)
			{
				m_tpFillBuffersTimer.Stop();
			}
			else
			{
				DispatcherTimer spNewDispatcherTimer = new();

				spNewDispatcherTimer.Tick += FillBuffers;

				spNewDispatcherTimer.Interval = default;

				m_tpFillBuffersTimer = spNewDispatcherTimer;
			}

			m_tpFillBuffersTimer.Start();
		}
	}

	private void FillBuffers(
		object? pUnused1,
		object pUnused2)
	{
		m_tpFillBuffersTimer!.Stop();
		InvalidateMeasure();
	}

	private protected void SetupItemBoundsClip()
	{
		var spItemsControl = ItemsControl.GetItemsOwner(this);
		if (spItemsControl is ListViewBase spListViewBase)
		{
			spListViewBase.UpdateClip();
		}
	}
}
