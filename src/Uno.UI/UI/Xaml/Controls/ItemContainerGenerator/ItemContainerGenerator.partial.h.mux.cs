// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemContainerGenerator_Partial.h, commit 502893e0a

using System;
using System.Collections.Generic;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

// TODO Uno: DeferredUnlinkActionPayload is already ported to src/Uno.UI/DirectUI/DeferredUnlinkActionPayload.cs.

// <summary>
// An ItemContainerGenerator is responsible for generating the UI on behalf of
// its host (e.g. ItemsControl).  It maintains the association between the items in
// the control's data view and the corresponding
// UIElements.  The control's item-host can ask the ItemContainerGenerator for
// a Generator, which does the actual generation of UI.
// </summary>
partial class ItemContainerGenerator
{
	// Detach host. An ICG is created by default for an ItemsControl, but when using a
	// ModernCollectionPanel, the ICG is detached at the ItemsControl end. This method
	// also detaches the ICG's WeakRef to the IC, to ensure it doesn't try to access it.
	internal void DetachHost()
	{
		m_wrHost = null;

#if HAS_UNO // TODO Uno: WinUI's reference counting destroys a detached generator, and its subscriptions with it. Here they have to be dropped.
		if (m_tpObservableHostItems is not null)
		{
			m_tpObservableHostItems.VectorChanged -= OnItemCollectionChanged;
			m_tpObservableHostItems = null;
		}

		if (m_tpObservableItemsSource is not null)
		{
			m_tpObservableItemsSource.VectorChanged -= OnItemCollectionChanged;
			m_tpObservableItemsSource = null;
		}

		if (m_tpGroupStyle is not null)
		{
			m_tpGroupStyle.PropertyChanged -= OnGroupStylePropertyChanged;
			m_tpGroupStyle = null;
		}
#endif
	}

	internal void Refresh() => OnRefresh();

	// cached state of the factory's item map (updated by factory)
	// used to speed up calls to Generate
	private struct GeneratorState
	{
		internal ItemBlock Block;    // some block in the map (most recently used)
		internal int Offset;    // offset with the block
		internal int Count;     // cumulative item count of blocks before the cached one
		internal int ItemIndex; // index of current item
	}

	internal void ClearRecyclingQueue()
	{
		if (m_tpRecyclableContainers != null)
		{
			m_tpRecyclableContainers.Clear();
		}
	}

	// weak reference to IGeneratorHost
	private IObservableVector<object> m_tpObservableHostItems;
	private WeakReference<IGeneratorHost> m_wrHost;
	private IList<object> m_tpView;
	private IObservableVector<object> m_tpObservableItemsSource;

	internal GroupStyle m_tpGroupStyle;
	internal bool m_bIsGrouping;

	// TODO: This ComPtr will not cause implicit pegging that could lead to a a reference tracker
	// leak since EventSource derives from ComBase only (not WeakReferenceSourceNoThreadID) and has no reference tracking functionality.
	// This will get cleaned up when we move event sources in general to be managed using std::shared_ptr<> - see TFS 993969.
	// TODO Uno: The ItemsChangedEventSourceType event source is a C# event.
	// Original C++:
	// ctl::ComPtr<ItemsChangedEventSourceType> m_spEventSource;

	/// <summary>
	/// Occurs when the contents of the items collection changes.
	/// </summary>
	public event ItemsChangedEventHandler ItemsChanged;

	// TODO Uno: Handlers are removed by method group, so the registration tokens are not needed.
	// Original C++:
	// EventRegistrationToken m_ObservableHostItemsChangedToken;
	// EventRegistrationToken m_ObservableItemsSourceChangedToken;
	// EventRegistrationToken m_GroupStyleChangedToken;

	private GeneratorPosition m_PositionFromNotify;

	private ItemBlock m_pItemMap; // Abstract Node for Head block

	private int m_iStartIndexForUIFromItem;
	// weak reference to IGroupItem
	private WeakReference<GroupItem> m_wrPeer;
	private uint m_nLevel;
	internal WeakReference<ItemContainerGenerator> m_wrParent;
	private IList<DependencyObject> m_tpRecyclableContainers;
	private IList<DependencyObject> m_tpSharedRecyclableContainers;

	//------------------------------------------------------
	//
	//  Private Nested Class -  ItemContainerGenerator.Generator
	//
	//------------------------------------------------------

	//     Generator is the object that generates UI on behalf of an ItemsControl,
	//     working under the supervision of an ItemContainerGenerator.
	//     Note that the generated UI can be different from
	private partial class Generator
	{
		//------------------------------------------------------
		//
		//  Private Fields
		//
		//------------------------------------------------------

		private ItemContainerGenerator m_pFactory;
		private GeneratorDirection m_direction;
		private bool m_bDone;
		private GeneratorState m_cachedState;
	}

	private Generator m_pGenerator;

	//------------------------------------------------------
	//
	//  Private Nested Classes
	//
	//------------------------------------------------------

	private partial class DeferredGeneratorUnlinkActionPayload : DeferredUnlinkActionPayload
	{
		internal DeferredGeneratorUnlinkActionPayload()
		{
			m_isRecycling = false;
		}

		private ItemContainerGenerator m_tpGenerator;
		private bool m_isRecycling;
	}

	// The ItemContainerGenerator uses the following data structure to maintain
	// the correspondence between items and their containers.  It's a doubly-linked
	// list of ItemBlocks, with a sentinel node serving as the header.
	// Each node maintains two counts:  the number of items it holds, and
	// the number of containers.
	//
	// There are two kinds of blocks - one holding only "realized" items (i.e.
	// items that have been generated into containers) and one holding only
	// unrealized items.  The container count of a realized block is the same
	// as its item count (one container per item);  the container count of an
	// unrealized block is zero.
	//
	// Unrealized blocks can hold any number of items.  We only need to know
	// the count.  Realized blocks have a fixed-sized array (BlockSize) so
	// they hold up to that many items and their corresponding containers.  When
	// a realized block fills up, it inserts a new (empty) realized block into
	// the list and carries on.
	//
	// This data structure was chosen with virtualization in mind.  The typical
	// state is a long block of unrealized items (the ones that have scrolled
	// off the top), followed by a moderate number (<50?) of realized items
	// (the ones in view), followed by another long block of unrealized items
	// (the ones that have not yet scrolled into view).  So the list will contain
	// an unrealized block, followed by 3 or 4 realized blocks, followed by
	// another unrealized block.  Fewer than 10 blocks altogether, so linear
	// searching won't cost that much.  Thus we don't need a more sophisticated
	// data structure.  (If profiling reveals that we do, we can always replace
	// this one.  It's totally private to the ItemContainerGenerator and its
	// Generators.)

	// represents a block of items
	private class ItemBlock
	{
		internal const int BlockSize = 16;

		internal ItemBlock()
		{
			m_pNextBlock = null;
			m_pPrevBlock = null;
			m_nItemCount = 0;
		}

#if HAS_UNO
		// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
		// Blocks are unlinked by Remove(), so nothing needs to run here.

		// Original destructor logic (not executed):
		// virtual ~ItemBlock()
		// {
		//     m_pNextBlock = NULL;
		//     m_pPrevBlock = NULL;
		//     m_nItemCount = 0;
		// }
#endif

		internal virtual int ContainerCount => int.MaxValue;

		internal virtual DependencyObject GetContainerAt(int index) => null;

		internal virtual object GetItemAt(int index) => null;

		internal virtual UnrealizedItemBlock AsUnrealizedBlock() => null;

		internal virtual RealizedItemBlock AsRealizedBlock() => null;

		internal virtual bool IsMoveAllowed(bool allowMovePastRealizedItem) => true;

		internal void InsertAfter(ItemBlock prev)
		{
			m_pNextBlock = prev.m_pNextBlock;
			m_pPrevBlock = prev;

			m_pPrevBlock.m_pNextBlock = this;
			m_pNextBlock.m_pPrevBlock = this;
		}

		internal void InsertBefore(ItemBlock next) => InsertAfter(next.m_pPrevBlock);

		internal void Remove()
		{
			m_pPrevBlock.m_pNextBlock = m_pNextBlock;
			m_pNextBlock.m_pPrevBlock = m_pPrevBlock;
			// TODO Uno: The unlinked block is garbage collected.
			// Original C++:
			// delete this;
		}

		internal void StepForward(ref GeneratorState state, bool allowMovePastRealizedItem)
		{
			int offset = 1;
			MoveToForward(ref state, ref offset, allowMovePastRealizedItem);
		}

		internal void StepBackward(ref GeneratorState state, bool allowMovePastRealizedItem)
		{
			int offset = -1;
			MoveToBackward(ref state, ref offset, allowMovePastRealizedItem);
		}

		// offset positive
		internal void MoveToForward(ref GeneratorState state, ref int offset, bool allowMovePastRealizedItem)
		{
			if (IsMoveAllowed(allowMovePastRealizedItem))
			{
				if (state.Offset + offset < m_nItemCount)
				{
					state.ItemIndex += offset;
					state.Offset += offset;
					offset = 0;
				}
				else
				{
					int index = m_nItemCount - state.Offset;
					index = index > 1 ? index : 1;
					state.ItemIndex += index;
					offset -= index;
					state.Count += m_nItemCount;

					state.Block = m_pNextBlock;
					state.Offset = 0;
				}
			}
		}

		// offset negative
		internal void MoveToBackward(ref GeneratorState state, ref int offset, bool allowMovePastRealizedItem)
		{
			if (IsMoveAllowed(allowMovePastRealizedItem))
			{
				if (state.Offset + offset >= 0)
				{
					state.ItemIndex += offset;
					state.Offset += offset;
					offset = 0;
				}
				else
				{
					int index = m_nItemCount + state.Offset;
					index = index > 1 ? index : 1;
					state.ItemIndex -= index;
					offset += index;
					state.Count -= m_nItemCount;

					state.Block = m_pPrevBlock;
					state.Offset = m_pPrevBlock.m_nItemCount - 1;
				}
			}
		}

		internal int m_nItemCount;
		internal ItemBlock m_pPrevBlock;
		internal ItemBlock m_pNextBlock;
	}

	// represents a block of unrealized (un-generated) items
	private class UnrealizedItemBlock : ItemBlock
	{
		internal override int ContainerCount => 0;

		internal override UnrealizedItemBlock AsUnrealizedBlock() => this;
	}

	// an entry in the table maintained by RealizedItemBlock
	private struct BlockEntry
	{
		internal object _item;
		internal DependencyObject _container;
	}

	// represents a block of realized (generated) items
	private sealed class RealizedItemBlock : ItemBlock
	{
		internal RealizedItemBlock()
		{
			// _entry initializes itself
		}

#if HAS_UNO
		// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
		// The entries are released together with the block.

		// Original destructor logic (not executed):
		// ~RealizedItemBlock() override
		// {
		//     for (UINT index = 0; index < BlockSize; ++index)
		//     {
		//         _entry[index]._item.Clear();
		//         _entry[index]._container.Clear();
		//     }
		// }
#endif

		internal override int ContainerCount => m_nItemCount;

		internal override RealizedItemBlock AsRealizedBlock() => this;

		//TODO TrackerPtr CopyTo
		internal override DependencyObject GetContainerAt(int index) => _entry[index]._container;

		// This is a special version of get_ContainerAtNoRef that doesn't do an AddRef.
		// During destruction, an AddRef might not be possible, because the controlling unknown
		// may be gone.
		internal DependencyObject GetContainerAtNoRef(int index) => _entry[index]._container;

		internal override object GetItemAt(int index) => _entry[index]._item;

		internal override bool IsMoveAllowed(bool allowMovePastRealizedItem) => allowMovePastRealizedItem;

		internal void CopyEntries(RealizedItemBlock src, int offset, int count, int newOffset)
		{
			// choose which direction to copy so as not to clobber existing
			// entries (in case the source and destination blocks are the same)
			if (offset < newOffset)
			{
				// copy right-to-left
				for (int i = count - 1; i >= 0; --i)
				{
					_entry[newOffset + i]._container = null;
					_entry[newOffset + i]._item = null;

					_entry[newOffset + i]._container = src._entry[offset + i]._container;
					_entry[newOffset + i]._item = src._entry[offset + i]._item;

					src._entry[offset + i]._container = null;
					src._entry[offset + i]._item = null;
				}
			}
			else
			{
				// copy left-to-right
				for (int i = 0; i < count; ++i)
				{
					_entry[newOffset + i]._container = null;
					_entry[newOffset + i]._item = null;

					_entry[newOffset + i]._container = src._entry[offset + i]._container;
					_entry[newOffset + i]._item = src._entry[offset + i]._item;

					src._entry[offset + i]._container = null;
					src._entry[offset + i]._item = null;
				}
			}
		}

		internal void ClearEntries(int offset, int count)
		{
			for (int i = 0; i < count; ++i)
			{
				_entry[offset + i]._item = null;
				_entry[offset + i]._container = null;
			}
		}

		internal void RealizeItem(
			int index,
			object pItem,
			DependencyObject pContainer)
		{
			_entry[index]._item = pItem;
			_entry[index]._container = pContainer;
		}

		internal int OffsetOfItem(object item)
		{
			int nOffset = -1;

			for (int i = 0; i < m_nItemCount; ++i)
			{
				bool areEqual = PropertyValue.AreEqualImpl(_entry[i]._item, item);
				if (areEqual)
				{
					nOffset = i;
					break;
				}
			}

			return nOffset;
		}

		internal readonly BlockEntry[] _entry = new BlockEntry[BlockSize];
	}
}
