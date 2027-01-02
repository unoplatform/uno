// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;
using System.Text;
using DirectUI;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Xaml.Controls;

//  Abstract:
//      ListViewBase displays a rich, interactive collection of items.
partial class ListViewBase
{
	/// <summary>
	/// Used to inform the data source of the items it is tracking
	/// in this function, we collect the data
	/// </summary>
	private void InitializeDataSourceSelectionInfo()
	{
#if false // Uno specific: fix setting a new ItemsSource not cleaning up previous ItemsSource
		if (ItemsSource is ISelectionInfo spItemsSourceAsSI)
		{
			DataSourceAsSelectionInfo = spItemsSourceAsSI;
		}
#else
		DataSourceAsSelectionInfo = ItemsSource as ISelectionInfo;
#endif
	}

#nullable enable
	// MUX Reference ListViewBase_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc (OnLoaded, ScheduleDeferredScrollCommand,
	// ExecuteDeferredScrollCommand and OnItemsHostAvailable).

	// Called when the ListViewBase has been constructed and added to the visual
	// tree.
	private protected override void OnLoaded()
	{
#if HAS_UNO
		// TODO Uno specific: WinUI subscribes to its own Loaded event in Initialize; Uno overrides OnLoaded.
		base.OnLoaded();
#endif

#if !HAS_UNO
		// TODO Uno: Incremental visualization (ContainerContentChanging phases, BuildTree work) is not ported.
		RegisterIfWorkPending();
#endif

		if (m_deferredPoint == DeferPoint.ListViewBaseLoaded)
		{
			ExecuteDeferredScrollCommand();
		}
	}

	// Schedules a deferred scroll command.
	private void ScheduleDeferredScrollCommand(
		Action<object?> command,
		object? pScrollToItem,
		DeferPoint deferUntil)
	{
		// It only makes sense to schedule the most recent
		// scroll command because that's what decide where we
		// are going to end up in the list anyways.
		// We make sure, however, that we clear all the tracker
		// pointers related to deferred scrolling once we execute
		// the command.

		m_tpDeferredScrollToItem = pScrollToItem;
		m_deferredScrollCommand = command;

		m_deferredPoint = deferUntil;
	}

	// Executes a deferred scroll command (if any) and clears it.
	private void ExecuteDeferredScrollCommand()
	{
		try
		{
			if (m_deferredScrollCommand is not null)
			{
				m_deferredScrollCommand(m_tpDeferredScrollToItem);
				m_isDeferredElementFooter = false;
			}
		}
		finally
		{
			// Make sure we clear any 'global' state related
			// to deferred scrolling.
			m_tpDeferredScrollToItem = null;
			m_deferredScrollCommand = null;
		}
	}

	private void OnItemsHostAvailable()
	{
#if !HAS_UNO
		// TODO Uno: ItemsControl has no OnItemsHostAvailable; on Uno this method is called from OnItemsPanelRootPrepared (below).
		base.OnItemsHostAvailable();
#endif

		// if we have a pending deferred command and the command wants to
		// scroll to the footer, don't delay load the footer
		if (m_isDeferredElementFooter)
		{
#if !HAS_UNO
			// TODO Uno: ItemsPresenter does not delay load its footer, so there is nothing to load.
			var spItemsPresenter = ItemsPresenter;

			if (spItemsPresenter is not null)
			{
				spItemsPresenter.LoadFooter(false /* updateLayout */);
			}
#endif
		}

		if (m_deferredPoint == DeferPoint.ItemsHostAvailable)
		{
			ExecuteDeferredScrollCommand();
		}
	}

#if HAS_UNO
	// TODO Uno specific: WinUI calls OnItemsHostAvailable as soon as the items panel registers itself and its panels accept a
	// scroll request before their first measure. Uno's ScrollIntoView needs a measured panel, so OnItemsHostAvailable runs after
	// the first layout pass that follows the creation of the items panel.
	private protected override void OnItemsPanelRootPrepared()
	{
		base.OnItemsPanelRootPrepared();

		if (m_deferredScrollCommand is not null)
		{
			LayoutUpdated -= OnItemsPanelRootFirstLayoutUpdated;
			LayoutUpdated += OnItemsPanelRootFirstLayoutUpdated;
		}
	}

	private void OnItemsPanelRootFirstLayoutUpdated(object? sender, object e)
	{
		LayoutUpdated -= OnItemsPanelRootFirstLayoutUpdated;

		OnItemsHostAvailable();
	}
#endif
}
