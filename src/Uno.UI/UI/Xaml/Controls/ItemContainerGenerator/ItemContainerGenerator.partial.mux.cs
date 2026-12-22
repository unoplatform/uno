// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemContainerGenerator_Partial.cpp, commit 502893e0a

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.Helpers.Boxes;
using Windows.Foundation;
using Windows.Foundation.Collections;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls;

partial class ItemContainerGenerator
{
	private ItemContainerGenerator()
	{
		m_pGenerator = null;
		m_pItemMap = null;
		m_iStartIndexForUIFromItem = 0;
		m_nLevel = 0;
		m_bIsGrouping = false;

		// TODO Uno: Handlers are removed by method group, so the registration tokens are not needed.
		// Original C++:
		// m_ObservableHostItemsChangedToken.value = 0;
		// m_ObservableItemsSourceChangedToken.value = 0;
		// m_GroupStyleChangedToken.value = 0;

		// Special value indicating "not in use".
		m_PositionFromNotify.Index = -1;
		m_PositionFromNotify.Offset = -1;
	}

#if HAS_UNO
	// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
	// Move this logic into an explicit teardown (e.g. when the host drops the generator) to avoid leaks.

	// Original destructor logic (not executed):
	// ItemContainerGenerator::~ItemContainerGenerator()
	// {
	//     IGNOREHR(ClearBlocks(/*bRecycle*/ FALSE));
	//
	//     if (auto peg = m_tpObservableHostItems.TryMakeAutoPeg())
	//     {
	//         IGNOREHR(m_tpObservableHostItems->remove_VectorChanged(m_ObservableHostItemsChangedToken));
	//         m_tpObservableHostItems.Clear();
	//     }
	//
	//     auto spObservableItemsSource = m_tpObservableItemsSource.GetSafeReference();
	//     if (spObservableItemsSource)
	//     {
	//         IGNOREHR(spObservableItemsSource->remove_VectorChanged(m_ObservableItemsSourceChangedToken));
	//     }
	//
	//     if (auto peg = m_tpGroupStyle.TryMakeAutoPeg())
	//     {
	//         IGNOREHR(m_tpGroupStyle.Cast<GroupStyle>()->remove_PropertyChanged(m_GroupStyleChangedToken));
	//     }
	//
	//     auto spRecyclableContainers = m_tpRecyclableContainers.GetSafeReference();
	//     if (spRecyclableContainers)
	//     {
	//         IGNOREHR(spRecyclableContainers->Clear());
	//     }
	//
	//     auto spSharedRecyclableContainers = m_tpSharedRecyclableContainers.GetSafeReference();
	//     if (spSharedRecyclableContainers)
	//     {
	//         IGNOREHR(spSharedRecyclableContainers->Clear());
	//     }
	//
	//     delete m_pGenerator;
	//     m_pGenerator = NULL;
	// }
#endif

	internal static ItemContainerGenerator CreateGenerator(
		IGeneratorHost pHost)
	{
		ItemContainerGenerator spGenerator;
		IList<object> spView;
		IObservableVector<object> spObservableVector;
		TrackerCollection<DependencyObject> spRecyclableContainers;

		ArgumentNullException.ThrowIfNull(pHost);

		spRecyclableContainers = new TrackerCollection<DependencyObject>();

		spGenerator = CreateGenerator(null, pHost, null, spRecyclableContainers, 0);

		spView = pHost.View;
		spObservableVector = (IObservableVector<object>)spView;
		if (spObservableVector != null)
		{
			// TODO Uno: Investigate potential leak: the host's item collection holds the generator strongly.
			spObservableVector.VectorChanged += spGenerator.OnItemCollectionChanged;

			spGenerator.m_tpObservableHostItems = spObservableVector;
		}

		return spGenerator;
	}

	private static ItemContainerGenerator CreateGenerator(
		ItemContainerGenerator pParent,
		GroupItem pGroupItem,
		IList<DependencyObject> pRecyclableContainers)
	{
		IGeneratorHost spHost = null;

		pParent.m_wrHost?.TryGetTarget(out spHost);
		return CreateGenerator(pParent, spHost, pGroupItem, pRecyclableContainers, pParent.m_nLevel + 1);
	}

	private static ItemContainerGenerator CreateGenerator(
		ItemContainerGenerator pParent,
		IGeneratorHost pHost,
		GroupItem pPeer,
		IList<DependencyObject> pRecyclableContainers,
		uint nLevel)
	{
		ItemContainerGenerator spGenerator;

		if (pHost is null)
		{
			throw new InvalidOperationException();
		}

		if (pRecyclableContainers is null)
		{
			throw new InvalidOperationException();
		}

		spGenerator = new ItemContainerGenerator();
		spGenerator.m_tpRecyclableContainers = pRecyclableContainers;

		spGenerator.m_wrParent = pParent is not null ? new WeakReference<ItemContainerGenerator>(pParent) : null;
		spGenerator.m_wrPeer = pPeer is not null ? new WeakReference<GroupItem>(pPeer) : null;

		spGenerator.m_nLevel = nLevel;

		spGenerator.m_wrHost = new WeakReference<IGeneratorHost>(pHost);

		spGenerator.OnRefresh();

		return spGenerator;
	}

	/// <summary>
	/// Returns the ItemContainerGenerator appropriate for use by the specified panel.
	/// </summary>
	/// <param name="panel">The panel for which to return an appropriate ItemContainerGenerator.</param>
	/// <returns>An ItemContainerGenerator appropriate for use by the specified panel.</returns>
	// Return the ItemContainerGenerator appropriate for use by the given panel
	public ItemContainerGenerator GetItemContainerGeneratorForPanel(Panel panel)
	{
		DependencyObject spTemplatedParent;
		ItemContainerGenerator returnValue = null;

		if (panel is null)
		{
			return returnValue;
		}

		bool isItemsHost = false;
		isItemsHost = panel.IsItemsHost;

		// TODO: Report Error Resx.ItemContainerGenerator_PanelIsNotItemsHost
		// Bug#95997
		if (!isItemsHost)
		{
			throw new InvalidOperationException();
		}

		spTemplatedParent = panel.GetTemplatedParent();
		// if panel came from a style, use the main generator
		if (spTemplatedParent != null)
		{
			returnValue = this;
		}
		// otherwise the panel doesn't have a generator

		return returnValue;
	}

	/// <summary>
	/// Prepares the generator to generate items, starting at the specified GeneratorPosition, and in the specified GeneratorDirection,
	/// and controlling whether or not to start at a generated (realized) item.
	/// </summary>
	/// <param name="position">A GeneratorPosition that specifies the position of the item to start generating items at.</param>
	/// <param name="direction">Specifies the position of the item to start generating items at.</param>
	/// <param name="allowStartAtRealizedItem">Specifies whether to start at a generated (realized) item.</param>
	// Begin generating at the given position and direction
	// This method must be called before calling GenerateNext.  It returns an
	// IDisposable object that tracks the lifetime of the generation loop.
	// This method sets the generator's status to GeneratingContent;  when
	// the IDisposable is disposed, the status changes to ContentReady or
	// Error, as appropriate.
	public void StartAt(
		GeneratorPosition position,
		GeneratorDirection direction,
		bool allowStartAtRealizedItem)
	{
		Generator pGenerator = null;
		IList<object> spView;
		uint nCount = 0;

		// TODO: Report Error Resx.ItemContainerGenerator_GenerationInProgress
		// Bug#95997
		if (m_pGenerator != null)
		{
			throw new InvalidOperationException();
		}

		spView = View;
		nCount = (uint)spView.Count;

		pGenerator = new Generator(this, nCount, position, direction, allowStartAtRealizedItem);

		m_pGenerator = pGenerator;
		pGenerator = null;

		// TODO Uno: The unused generator is garbage collected.
		// Original C++:
		// Cleanup:
		//     delete pGenerator;
	}

	/// <summary>
	/// Returns the container element used to display the next item, and whether the container element has been newly generated (realized).
	/// </summary>
	/// <param name="isNewlyRealized">True if the returned DependencyObject is newly generated (realized); otherwise, false.</param>
	/// <returns>A DependencyObject that is the container element that is used to display the next item.</returns>
	// Return the container element used to display the next item.
	// When the next item has not been realized, this method returns a container
	// and sets isNewlyRealized to true.  When the next item has been realized,
	// this method returns the existing container and sets isNewlyRealized to
	// false.
	// This method must be called after a previous call to StartAt.
	public DependencyObject GenerateNext(out bool isNewlyRealized)
	{
		// WARNING_IGNORES_FAILURES
		DependencyObject returnValue = null;
		isNewlyRealized = false;

		// TODO: Report Error Resx.ItemContainerGenerator_GenerationNotInProgress
		// Bug#95997
		if (m_pGenerator != null)
		{
			// TODO Uno: WinUI also swallows failures raised by Generator::GenerateNext; exceptions propagate here.
			returnValue = m_pGenerator.GenerateNext(out isNewlyRealized);
		}

		return returnValue;
	}

	/// <summary>
	/// Disposes the generator.
	/// </summary>
	// Dispose the generator
	public void Stop()
	{
		if (m_pGenerator is null)
		{
			throw new InvalidOperationException();
		}

		// delete m_pGenerator;
		m_pGenerator = null;
	}

	/// <summary>
	/// Prepares the specified element as the container for the corresponding item.
	/// </summary>
	/// <param name="container">The container to prepare. Normally, container is the result of the previous call to GenerateNext.</param>
	// Prepare the given element to act as the container for the
	// corresponding item.  This includes applying the container style,
	// forwarding information from the host control (ItemTemplate, etc.),
	// and other small adjustments.
	// This method must be called after the element has been added to the
	// visual tree, so that resource references and inherited properties
	// work correctly.
	public void PrepareItemContainer(DependencyObject container)
	{
		IGeneratorHost spHost = null;

		object spItem;

		spItem = container.ReadLocalValue(ItemForItemContainerProperty);
		m_wrHost?.TryGetTarget(out spHost);

		if (spHost != null)
		{
			spHost.PrepareItemContainer(container, spItem);
		}
	}

	/// <summary>
	/// Removes one or more generated (realized) items.
	/// </summary>
	/// <param name="position">The index of the element to remove. position must refer to a previously generated (realized) item, which means its offset must be zero.</param>
	/// <param name="count">The number of elements to remove, starting at position.</param>
	// Remove generated elements.
	public void Remove(
		GeneratorPosition position,
		int count) => Remove(position, count, /*isRecycling = */false);

	// Remove generated elements.
	private void Remove(
		GeneratorPosition position,
		int count,
		bool isRecycling)
	{
		RealizedItemBlock pBlockLeft = null;
		RealizedItemBlock pBlockRight = null;
		RealizedItemBlock pRealizedBlock = null;
		UnrealizedItemBlock pBlockTarget = null;
		ItemBlock pPredecessorBlock = null;
		RealizedItemBlock pExtraBlock = null;
		object spIsRecycling = null;

		// TODO: Report Error Resx.ItemContainerGenerator_RemoveRequiresOffsetZero
		// Bug#95997
		if (!(position.Offset == 0))
		{
			throw new InvalidOperationException();
		}

		// TODO: Report Error Resx.ItemContainerGenerator_RemoveRequiresPositiveCount
		// Bug#95997
		if (!(count > 0))
		{
			throw new InvalidOperationException();
		}

		if (isRecycling)
		{
			spIsRecycling = BoolBoxes.True;
		}

		int index = position.Index;
		ItemBlock pBlock = null;

		// find the leftmost item to remove
		int offsetL = index;
		for (pBlock = m_pItemMap.m_pNextBlock; pBlock != m_pItemMap; pBlock = pBlock.m_pNextBlock)
		{
			if (offsetL < pBlock.ContainerCount)
			{
				break;
			}

			offsetL -= pBlock.ContainerCount;
		}

		pBlockLeft = pBlock.AsRealizedBlock();

		// find the rightmost item to remove
		int offsetR = offsetL + count - 1;
		for (; pBlock != m_pItemMap; pBlock = pBlock.m_pNextBlock)
		{
			// TODO: Report Error Resx.ItemContainerGenerator_CannotRemoveUnrealizedItems
			// Bug#95997
			if (pBlock.AsRealizedBlock() is null)
			{
				throw new InvalidOperationException();
			}

			if (offsetR < pBlock.ContainerCount)
			{
				break;
			}

			offsetR -= pBlock.ContainerCount;
		}

		pBlockRight = pBlock.AsRealizedBlock();

		// de-initialize the containers that are being removed
		pRealizedBlock = pBlockLeft;
		int offset = offsetL;

		DependencyProperty pIsRecycledContainerProperty = IsRecycledContainerProperty;

		while (pRealizedBlock != pBlockRight || offset <= offsetR)
		{
			DependencyObject spContainer;

			spContainer = pRealizedBlock.GetContainerAt(offset);

			if (isRecycling)
			{
				// need to let the container know it is being recycled
				spContainer.SetValue(pIsRecycledContainerProperty, spIsRecycling);
			}

			UnlinkContainerFromItem(spContainer, isRecycling);

			if (isRecycling)
			{
#if DEBUG
				bool bFound = m_tpRecyclableContainers.IndexOf(spContainer) >= 0;
				MUX_ASSERT(!bFound, "Trying to add a container to the collection twice");
#endif
				//    if (_containerType == null)
				//    {
				//        _containerType = container.GetType();
				//    }
				//    else if (_containerType != container.GetType())
				//    {
				//        throw new InvalidOperationException(Resx.GetString(
				//            Resx.ItemContainerGenerator_CannotRecyleHeterogeneousTypes));
				//    }

				m_tpRecyclableContainers.Add(spContainer);

				// We do not want to tab into the recycled elements.
#if HAS_UNO
				// TODO Uno: Uno has no separate core object, so there is no null handle to check.
				((UIElement)spContainer).SetSkipFocusSubtree(true);
#else
				if (spContainer.Cast<UIElement>().GetHandle() is not null)
				{
					((CUIElement)spContainer.Cast<UIElement>().GetHandle()).SetSkipFocusSubtree(true);
				}
#endif

				if (spContainer is GroupItem)
				{
					((GroupItem)spContainer).Recycle();
				}
			}

			if (++offset >= pRealizedBlock.ContainerCount && pRealizedBlock != pBlockRight)
			{
				pRealizedBlock = pRealizedBlock.m_pNextBlock.AsRealizedBlock();
				offset = 0;
			}
		}

		// see whether the range hits the edge of a block on either side,
		// and whether the a`butting block is an unrealized gap
		bool edgeL = (offsetL == 0);
		bool edgeR = (offsetR == pBlockRight.m_nItemCount - 1);
		bool abutL = edgeL && (pBlockLeft.m_pPrevBlock.AsUnrealizedBlock() != null);
		bool abutR = edgeR && (pBlockRight.m_pNextBlock.AsUnrealizedBlock() != null);

		// determine the target (unrealized) block,
		// the offset within the target at which to insert items,
		// and the initial change in cumulative item count
		int offsetT = 0;
		int deltaCount = 0;

		if (abutL)
		{
			pBlockTarget = pBlockLeft.m_pPrevBlock.AsUnrealizedBlock();
			offsetT = pBlockTarget.m_nItemCount;
			deltaCount = -pBlockTarget.m_nItemCount;
		}
		else if (abutR)
		{
			pBlockTarget = pBlockRight.m_pNextBlock.AsUnrealizedBlock();
			offsetT = 0;
			deltaCount = offsetL;
		}
		else
		{
			pBlockTarget = new UnrealizedItemBlock();

			offsetT = 0;
			deltaCount = offsetL;

			// remember where the new block goes, so we can insert it later
			pPredecessorBlock = (edgeL) ? pBlockLeft.m_pPrevBlock : pBlockLeft;
		}

		// move items within the range to the target block
		for (pBlock = pBlockLeft; pBlock != pBlockRight; pBlock = pBlock.m_pNextBlock)
		{
			int itemCount = pBlock.m_nItemCount;
			MoveItems(pBlock, offsetL, itemCount - offsetL,
						pBlockTarget, offsetT, deltaCount);
			offsetT += itemCount - offsetL;
			offsetL = 0;
			deltaCount -= itemCount;
			if (pBlock.m_nItemCount == 0)
			{
				ItemBlock pTemp = pBlock.m_pPrevBlock;
				pBlock.Remove();
				pBlock = pTemp;
			}
		}

		// the last block in the range is a little special...
		// Move the last unrealized piece.
		int remaining = pBlock.m_nItemCount - 1 - offsetR;
		MoveItems(pBlock, offsetL, offsetR - offsetL + 1,
					pBlockTarget, offsetT, deltaCount);

		// Move the remaining realized items
		pExtraBlock = pBlockRight;
		if (!edgeR)
		{
			if (pBlockLeft == pBlockRight && !edgeL)
			{
				pExtraBlock = new RealizedItemBlock();
			}

			MoveItems(pBlock, offsetR + 1, remaining,
						pExtraBlock, 0, offsetR + 1);
		}

		// if we created any new blocks, insert them in the list
		if (pPredecessorBlock != null)
		{
			pBlockTarget.InsertAfter(pPredecessorBlock);
		}

		if (pExtraBlock != pBlockRight)
		{
			pExtraBlock.InsertAfter(pBlockTarget);
		}

		RemoveAndCoalesceBlocksIfNeeded(pBlock);
	}

	private void ClearBlocks(
		bool bRecycle)
	{
		ItemBlock pItemMap = m_pItemMap;
		m_pItemMap = null;

		// de-initialize the containers that are being removed
		if (pItemMap != null)
		{
			do
			{
				ItemBlock pBlock = pItemMap.m_pNextBlock;
				RealizedItemBlock pRealizedBlock = pBlock.AsRealizedBlock();

				if (pRealizedBlock != null)
				{
					for (int offset = 0; offset < pRealizedBlock.ContainerCount; ++offset)
					{
						DependencyObject pContainerNoRef = null;

						// Get a direct reference to the IDependencyObject.  If we call get_ContainerAt, it will attempt an
						// AddRef, which could fail during destruction due to the controlling unknown having already been
						// fully released.

						pContainerNoRef = pRealizedBlock.GetContainerAtNoRef(offset);

						// If we can't get a peg on the container, it means the container isn't reachable, and we needn't clean
						// it up.
#if HAS_UNO
						// TODO Uno: Managed references keep the container alive, so there is no peg to take.
						var peggedContainer = pContainerNoRef is not null;
#else
						auto peggedContainer = ctl::try_make_autopeg(static_cast<DependencyObject*>(pContainerNoRef));
#endif
						if (peggedContainer)
						{
							UnlinkContainerFromItem(pContainerNoRef, /*isRecycling*/false);
							if (bRecycle)
							{
								m_tpRecyclableContainers.Add(pContainerNoRef);
							}
						}
					}
				}
				if (pBlock != pItemMap)
				{
					pBlock.Remove();
				}
			}
			while (pItemMap != pItemMap.m_pNextBlock);
			// delete pItemMap;
		}
	}

	/// <summary>
	/// Removes all generated (realized) items.
	/// </summary>
	// Remove all generated elements.
	public void RemoveAll()
	{
		IList<object> spView;
		uint nCount = 0;
		bool isRecycling = false;
		bool isUnsetValue = false;

		// Clear recycling queue only for Level0 generator
		if (0 == m_nLevel)
		{
			m_tpRecyclableContainers.Clear();
		}
		else
		{
			GroupItem spGroupItem = null;

			m_wrPeer?.TryGetTarget(out spGroupItem);
			if (spGroupItem != null)
			{
				object spIsRecycling;

				spIsRecycling = spGroupItem.ReadLocalValue(IsRecycledContainerProperty);
				isUnsetValue = spIsRecycling == DependencyProperty.UnsetValue;

				if (!isUnsetValue)
				{
					isRecycling = (bool)spIsRecycling;
				}
			}
		}

		ClearBlocks(isRecycling);

		PrepareGrouping();

		// re-initialize the data structure
		m_pItemMap = new ItemBlock();

		m_pItemMap.m_pPrevBlock = m_pItemMap.m_pNextBlock = m_pItemMap;

		UnrealizedItemBlock uib = new UnrealizedItemBlock();

		uib.InsertAfter(m_pItemMap);

		spView = View;
		nCount = (uint)spView.Count;

		uib.m_nItemCount = (int)nCount;

		// tell generators what happened
		if (m_pGenerator != null)
		{
			m_pGenerator.OnMapChanged(null, -1, 0, uib, 0, 0);
		}
	}

	/// <summary>
	/// Disassociates item containers from their data items and saves the containers so they can be reused later for other data items.
	/// </summary>
	/// <param name="position">The zero-based index of the first element to reuse. position must refer to a previously generated (realized) item.</param>
	/// <param name="count">The number of elements to reuse, starting at position.</param>
	// Primitives::IRecyclingItemContainerGenerator
	public void Recycle(
		GeneratorPosition position,
		int count) => Remove(position, count, /*isRecyling = */true);

	/// <summary>
	/// Returns the GeneratorPosition object that maps to the item at the specified index.
	/// </summary>
	/// <param name="itemIndex">The index of desired item.</param>
	/// <returns>An object that maps to the item at the specified index.</returns>
	// IItemContainerGenerator

	// Map an index into the items collection to a GeneratorPosition.
	public GeneratorPosition GeneratorPositionFromIndex(int itemIndex)
	{
		GeneratorPosition position = new GeneratorPosition { Index = -1, Offset = 0 };
		ItemBlock pItemBlock = null;
		int offsetFromBlockStart = 0;

		GeneratorPosition returnValue = position;

		if (itemIndex < 0)
		{
			if (itemIndex == -1)
			{
				return returnValue;
			}
			else
			{
				throw new ArgumentException(null, nameof(itemIndex));
			}
		}

		GetBlockAndPosition((uint)itemIndex, out position, out pItemBlock, out offsetFromBlockStart);
		returnValue = position;

		return returnValue;
	}

	/// <summary>
	/// Returns the index that maps to the specified GeneratorPosition.
	/// </summary>
	/// <param name="position">The index of desired item.</param>
	/// <returns>An Int32 that is the index which maps to the specified GeneratorPosition.</returns>
	// Map a GeneratorPosition to an index into the items collection.
	public int IndexFromGeneratorPosition(GeneratorPosition position)
	{
		int returnValue = -1;

		int index = position.Index;

		if (index == -1)
		{
			// offset is relative to the fictitious boundary item
			if (position.Offset >= 0)
			{
				returnValue = position.Offset - 1;
			}
			else
			{
				IList<object> spView;

				uint nCount = 0;
				spView = View;
				nCount = (uint)spView.Count;

				returnValue = (int)nCount + position.Offset;
			}
			return returnValue;
		}

		if (m_pItemMap != null)
		{
			int itemIndex = 0;      // number of items we've skipped over

			// locate container at the given index
			for (ItemBlock pBlock = m_pItemMap.m_pNextBlock; pBlock != m_pItemMap; pBlock = pBlock.m_pNextBlock)
			{
				if (index < pBlock.ContainerCount)
				{
					// container is within this block.  return the answer
					returnValue = itemIndex + index + position.Offset;
					return returnValue;
				}

				// skip over this block
				itemIndex += pBlock.m_nItemCount;
				index -= pBlock.ContainerCount;
			}
		}

		return returnValue;
	}

	/// <summary>
	/// Returns the item that corresponds to the specified, generated container.
	/// </summary>
	/// <param name="container">The DependencyObject that corresponds to the item to be returned.</param>
	/// <returns>The contained item, or the container if it does not contain an item.</returns>
	// Return the item corresponding to the given UI element.
	// If the element was not generated as a container for this generator's
	// host, the method returns DependencyProperty.UnsetValue.
	public object ItemFromContainer(DependencyObject container)
	{
		bool isUnsetValue = false;
		object spItem;

		ArgumentNullException.ThrowIfNull(container);

		spItem = container.ReadLocalValue(ItemForItemContainerProperty);
		isUnsetValue = spItem == DependencyProperty.UnsetValue;

		if (!isUnsetValue)
		{
			bool isHost = false;
			IGeneratorHost spHost = null;

			m_wrHost?.TryGetTarget(out spHost);
			if (spHost != null)
			{
				isHost = spHost.IsHostForItemContainer(container);
			}
			if (!isHost)
			{
				spItem = DependencyProperty.UnsetValue;
			}
		}

		return spItem;
	}

	/// <summary>
	/// Returns the container corresponding to the specified item.
	/// </summary>
	/// <param name="item">The item to retrieve the container for.</param>
	/// <returns>A container that corresponds to the specified item, if the item has a container and exists in the collection; otherwise, null.</returns>
	// Return the UI element corresponding to the given item.
	// Returns null if the item does not belong to the item collection,
	// or if no UI has been generated for it.
	public DependencyObject ContainerFromItem(object item)
	{
		DependencyObject returnValue = null;

		DoLinearSearch(ref returnValue, item, null);

		return returnValue;
	}

	/// <summary>
	/// Returns the index to an item that corresponds to the specified, generated container.
	/// </summary>
	/// <param name="container">The DependencyObject that corresponds to the item to which the index is returned.</param>
	/// <returns>An Int32 that is the index to an item that corresponds to the specified, generated container, or -1 if container is not found.</returns>
	// Given a generated UI element, return the index of the corresponding item
	// within the ItemCollection.
	public int IndexFromContainer(DependencyObject container)
	{
		StrongBox<int> returnValue = new();
		ArgumentNullException.ThrowIfNull(container);

		DoLinearSearch(ref container, null, returnValue);

		return returnValue.Value;
	}

	//     Performs a linear search.

	//     There's no avoiding a linear search, which leads to O(n^2) performance
	//     if someone calls ContainerFromItem or IndexFromContainer for every item.
	//     To mitigate this, we start each search at _startIndexForUIFromItem, and
	//     heuristically set this in various places to where we expect the next
	//     call to occur.

	//     For example, after a successul search, we set it to the resulting
	//     index, hoping that the next call will query either the same item or
	//     the one after it.  And after inserting a new item, we expect a query
	//     about the new item.  Etc.

	//     Saving this as an index instead of a (block, offset) pair, makes it
	//     more robust during insertions/deletions.  If the index ends up being
	//     wrong, the worst that happens is a full search (as opposed to following
	//     a reference to a block that's no longer in use).

	//     To re-use the search code for two methods, please read the description
	//     of the parameters.

	// <param name="container">
	//     If non-null, then searches for the container.
	//     Otherwise, updated with container for the item.
	// </param>
	// <param name="item">
	//     If non-null, then searches for the item.
	//     Otherwise, updated with the item that the container represents.
	// </param>
	// <param name="itemIndex">
	//     If a container or item is found, then updated with its index.
	//     Otherwise, set to -1.
	// </param>
	private void DoLinearSearch(
		ref DependencyObject ppContainer,
		object pItem,
		StrongBox<int> pItemIndex,
		StrongBox<bool> found = null)
	{
		if (pItemIndex != null)
		{
			pItemIndex.Value = 0;
		}

		if (m_pItemMap is null)
		{
			// _itemMap can be null if we re-enter the generator.  Scenario:  user calls RemoveAll(), we Unlink every container, fire
			// ClearContainerForItem for each, and someone overriding ClearContainerForItem decides to look up the container.
			return;
		}

		if (found != null)
		{
			found.Value = false;
		}

		// Move to the starting point of the search
		ItemBlock pStartBlock = m_pItemMap.m_pNextBlock;
		int index = 0;      // index of first item in current block
		RealizedItemBlock pRealizedBlock = null;
		int startOffset = 0;

		while (index <= m_iStartIndexForUIFromItem && pStartBlock != m_pItemMap)
		{
			index += pStartBlock.m_nItemCount;
			pStartBlock = pStartBlock.m_pNextBlock;
		}
		pStartBlock = pStartBlock.m_pPrevBlock;
		index -= pStartBlock.m_nItemCount;
		pRealizedBlock = pStartBlock.AsRealizedBlock();

		if (pRealizedBlock != null)
		{
			startOffset = m_iStartIndexForUIFromItem - index;
			if (startOffset >= pRealizedBlock.m_nItemCount)
			{
				// we can get here if items get removed since the last
				// time we saved m_iStartIndexForUIFromItem - so the
				// saved offset is no longer meaningful.  To make the
				// search work, we need to make sure the first loop
				// does at least one iteration.  Setting startOffset to 0
				// does exactly that.
				startOffset = 0;
			}
		}
		else
		{
			startOffset = 0;
		}

		// search for the desired item, wrapping around the end
		ItemBlock pBlock = pStartBlock;
		int offset = startOffset;
		int endOffset = pStartBlock.m_nItemCount;
		while (true)
		{
			// search the current block (only need to search realized blocks)
			if (pRealizedBlock != null)
			{
				for (; offset < endOffset; ++offset)
				{
					DependencyObject spContainer;
					object spLocalItem;
					bool tempFound = false;

					if (ppContainer != null)
					{
						spContainer = pRealizedBlock.GetContainerAt(offset);
						if (spContainer == ppContainer)
						{
							tempFound = true;
						}
					}
					else
					{
						spLocalItem = pRealizedBlock.GetItemAt(offset);
						tempFound = PropertyValue.AreEqualImpl(spLocalItem, pItem);
						if (tempFound)
						{
							spContainer = pRealizedBlock.GetContainerAt(offset);
							ppContainer = spContainer;
						}
					}

					if (m_bIsGrouping && !tempFound)
					{
						spLocalItem = pRealizedBlock.GetItemAt(offset);
						if (spLocalItem is ICollectionViewGroup)
						{
							GroupItem spGroupItem;

							spContainer = pRealizedBlock.GetContainerAt(offset);
							spGroupItem = (GroupItem)spContainer;
							StrongBox<bool> tempFoundBox = new(tempFound);
							((ItemContainerGenerator)spGroupItem.m_tpGenerator).DoLinearSearch(ref ppContainer, pItem, pItemIndex, tempFoundBox);
							tempFound = tempFoundBox.Value;
						}
					}

					if (tempFound)
					{
						// found the item;  update state and return
						m_iStartIndexForUIFromItem = index + offset;
						if (pItemIndex != null)
						{
							int realizedCount = 0;
							int blockCount = 0;
							realizedCount = GetRealizedItemBlockCount(pRealizedBlock, offset);
							blockCount = GetCount(pBlock);
							pItemIndex.Value += realizedCount + blockCount;
						}
						if (found != null)
						{
							found.Value = true;
						}
						return;
					}
				}

				// check for termination
				if (pBlock == pStartBlock && offset == startOffset)
				{
					if (pItemIndex != null)
					{
						pItemIndex.Value = -1;
					}
					return;
				}
			}

			// advance to next block
			index += pBlock.m_nItemCount;
			offset = 0;
			pBlock = pBlock.m_pNextBlock;

			// if we've reached the end, wrap around
			if (pBlock == m_pItemMap)
			{
				pBlock = pBlock.m_pNextBlock;
				index = 0;
			}

			// prepare to search the block
			endOffset = pBlock.m_nItemCount;
			pRealizedBlock = pBlock.AsRealizedBlock();

			// check for termination
			if (pBlock == pStartBlock)
			{
				if (pRealizedBlock != null)
				{
					endOffset = startOffset;    // search first part of block
				}
				else
				{
					if (pItemIndex != null)
					{
						pItemIndex.Value = -1;
					}
					return;
				}
			}
		}
	}

	private int GetCount() => GetCount(m_pItemMap);

	private int GetCount(
		ItemBlock pStopBlock)
	{
		IList<object> spView;
		uint nCurrentGroupItemCount = 0;
		uint currentIndex = 0;

		int count = 0;
		ItemBlock pStartBlock = m_pItemMap;
		ItemBlock pBlock = pStartBlock.m_pNextBlock;

		spView = View;
		while (pBlock != pStopBlock)
		{
			RealizedItemBlock pRealizedBlock = pBlock.AsRealizedBlock();
			if (pRealizedBlock != null)
			{
				int realizedCount = 0;
				realizedCount = GetRealizedItemBlockCount(pRealizedBlock, pBlock.m_nItemCount);
				count += realizedCount;
				currentIndex += (uint)pBlock.m_nItemCount;
			}
			else if (!m_bIsGrouping)
			{
				count += pBlock.m_nItemCount;
				currentIndex += (uint)pBlock.m_nItemCount;
			}
			else
			{
				for (int i = 0; i < pBlock.m_nItemCount; i++)
				{
					object spCurrentItem;
					spCurrentItem = spView[(int)currentIndex];
					nCurrentGroupItemCount = GetItemsCount(spCurrentItem);
					count += (int)nCurrentGroupItemCount;
					currentIndex++;
				}
			}

			pBlock = pBlock.m_pNextBlock;
		}

		return count;
	}

	internal static uint GetItemsCount(
		object pItem)
	{
		ICollectionViewGroup spCurrentCollectionViewGroup;
		uint nGroupSize = 0;
		uint nCurrentGroupItemCount = 0;

		uint nItemCount = 1;

		spCurrentCollectionViewGroup = pItem as ICollectionViewGroup;

		if (spCurrentCollectionViewGroup != null)
		{
			IList<object> spGroupView;
			IObservableVector<object> spGroupItems;

			nItemCount = 0;
			spGroupItems = spCurrentCollectionViewGroup.GroupItems;
			spGroupView = spGroupItems;
			nGroupSize = (uint)spGroupView.Count;
			for (uint i = 0; i < nGroupSize; i++)
			{
				object spCurrentItem;
				spCurrentItem = spGroupView[(int)i];
				nCurrentGroupItemCount = GetItemsCount(spCurrentItem);
				nItemCount += nCurrentGroupItemCount;
			}
		}

		return nItemCount;
	}

	private int GetRealizedItemBlockCount(
		RealizedItemBlock pRealizedBlock,
		int end)
	{
		object spItem;
		DependencyObject spContainer;
		GroupItem spGroupItem;
		int count;

		if (!m_bIsGrouping)
		{
			// when the UI is not grouping, each item counts as 1,
			// even groups
			count = end;
			return count;
		}

		count = 0;
		for (int offset = 0; offset < end; ++offset)
		{
			spItem = pRealizedBlock.GetItemAt(offset);
			if (spItem is ICollectionViewGroup)
			{
				// found a group, count the group
				int realizedCount = 0;
				spContainer = pRealizedBlock.GetContainerAt(offset);
				spGroupItem = (GroupItem)spContainer;
				realizedCount = ((ItemContainerGenerator)spGroupItem.m_tpGenerator).GetCount();
				count += realizedCount;
			}
			else
			{
				count++;
			}
		}

		return count;
	}

	// Return the UI element corresponding to the item at the given index
	// within the current level.
	internal DependencyObject ContainerFromGroupIndex(
		int index)
	{
		DependencyObject spContainer = null;

		// search the table for the item
		for (ItemBlock pBlock = m_pItemMap.m_pNextBlock; pBlock != m_pItemMap; pBlock = pBlock.m_pNextBlock)
		{
			if (index < pBlock.m_nItemCount)
			{
				spContainer = pBlock.GetContainerAt(index);
				break;
			}

			index -= pBlock.m_nItemCount;
		}

		return spContainer;
	}

	/// <summary>
	/// Returns the container for the item at the specified index within the ItemCollection.
	/// </summary>
	/// <param name="index">The index of the item to retrieve.</param>
	/// <returns>The container for the item at the specified index within the item collection, if the item has a container; otherwise, null.</returns>
	// Return the UI element corresponding to the item at the given index
	// within the ItemCollection.
	public DependencyObject ContainerFromIndex(int index)
	{
		DependencyObject spContainer = null;
		IList<object> spView = null;

		int entryIndex = 0;
		uint groupIndex = 0;
		uint groupsCount = 0;

		if (m_bIsGrouping)
		{
			spView = View;
			groupsCount = (uint)spView.Count;
			if (groupsCount == 0)
			{
				// If there aren't any groups then nothing to do
				return null;
			}
		}

		// search the table for the item
		for (ItemBlock pBlock = m_pItemMap.m_pNextBlock; pBlock != m_pItemMap;)
		{
			if (m_bIsGrouping)
			{
				ICollectionViewGroup spGroup;

				if (entryIndex < pBlock.m_nItemCount)
				{
					spContainer = pBlock.GetContainerAt(entryIndex);
					if (spContainer != null)
					{
						GroupItem spGroupItem = spContainer as GroupItem;

						if (spGroupItem != null)
						{
							groupIndex++;

							int count = 0;
							count = ((ItemContainerGenerator)spGroupItem.m_tpGenerator).GetCount();
							if (index < count)
							{
								spContainer = spGroupItem.m_tpGenerator.ContainerFromIndex(index);
								break;
							}
							else
							{
								index -= count;
							}
						}
						else
						{
							index--;
						}
					}
					else
					{
						object spItemGroup;
						if (!(groupsCount > groupIndex))
						{
							throw new InvalidOperationException();
						}
						spItemGroup = spView[(int)groupIndex];
						spGroup = spItemGroup as ICollectionViewGroup;

						if (spGroup != null)
						{
							uint nGroupCount = 0;
							IList<object> spGroupView;
							IObservableVector<object> spGroupItems;

							groupIndex++;

							spGroupItems = spGroup.GroupItems;
							spGroupView = spGroupItems;
							nGroupCount = (uint)spGroupView.Count;
							index -= (int)nGroupCount;
						}
						else
						{
							index--;
						}
					}

					if (index < 0)
					{
						break;
					}
					entryIndex++;
				}
				else
				{
					entryIndex = 0;
					pBlock = pBlock.m_pNextBlock;
				}
			}
			else
			{
				if (index < pBlock.m_nItemCount)
				{
					spContainer = pBlock.GetContainerAt(index);
					break;
				}

				index -= pBlock.m_nItemCount;
				pBlock = pBlock.m_pNextBlock;
			}
		}

		return spContainer;
	}

	// The ItemsChanged event is raised by a ItemContainerGenerator to inform
	// layouts that the items collection has changed.
	// TODO Uno: The event source is the ItemsChanged C# event declared in ItemContainerGenerator.partial.h.mux.cs.
	// Original C++:
	// _Check_return_
	// HRESULT
	// ItemContainerGenerator::GetItemsChangedEventSourceNoRef(
	//     _Outptr_ ItemsChangedEventSourceType** ppEventSource)
	// {
	//     HRESULT hr = S_OK;
	//
	//     IFCPTR(ppEventSource);
	//     *ppEventSource = NULL;
	//
	//     if (!m_spEventSource)
	//     {
	//         IFC(ctl::make(&m_spEventSource));
	//         m_spEventSource->Initialize(KnownEventIndex::ItemContainerGenerator_ItemsChanged, this, FALSE);
	//     }
	//
	//     *ppEventSource = m_spEventSource.Get();
	//
	// Cleanup:
	//     RRETURN(hr);
	// }

	// The read only view of items
	internal IList<object> View
	{
		get
		{
			if (m_tpView is null)
			{
				throw new InvalidOperationException();
			}

			return m_tpView;
		}
	}

	private partial class Generator
	{
		//     Generator is the object that generates UI on behalf of an ItemsControl,
		//     working under the supervision of an ItemContainerGenerator.
		internal Generator(
			ItemContainerGenerator pFactory,
			uint nItemsCount,
			GeneratorPosition position,
			GeneratorDirection direction,
			bool allowStartAtRealizedItem)
		{
			m_pFactory = pFactory;
			m_direction = direction;

			m_pFactory.MoveToPosition(position, direction, allowStartAtRealizedItem, nItemsCount, out m_cachedState);
			m_bDone = (nItemsCount == 0);
		}

		// Generate UI for the next item or group
		internal DependencyObject GenerateNext(
			out bool isNewlyRealized)
		{
			// TODO Uno: ETW tracing is not available.
			// Original C++:
			// TraceGenerateContainerBegin();
			DependencyObject spContainer = null;
			IGeneratorHost spHost = null;
			DependencyProperty pIsRecycledContainerProperty = IsRecycledContainerProperty;
			DependencyObject returnValue = null;

			isNewlyRealized = false;

			m_pFactory.m_wrHost?.TryGetTarget(out spHost);
			if (spHost is null)
			{
				throw new InvalidOperationException();
			}

			while (spContainer is null)
			{
				IList<object> spView;

				UnrealizedItemBlock uBlock = m_cachedState.Block.AsUnrealizedBlock();
				int itemIndex = m_cachedState.ItemIndex;
				uint nCount = 0;

				returnValue = null;

				spView = m_pFactory.View;


				nCount = (uint)spView.Count;

				if (m_cachedState.Block == m_pFactory.m_pItemMap)
				{
					m_bDone = true;            // we've reached the end of the list
				}

				if (itemIndex < 0 || itemIndex >= (int)nCount)
				{
					m_bDone = true;
				}

				if (m_bDone)
				{
					goto Cleanup;
				}

				if (uBlock != null)
				{
					uint nRecyclingCount = 0;
					object spItem = null;
					ICollectionViewGroup spGroup;
					DependencyObject spRecycledContainer = null;

					isNewlyRealized = true;

					// We don't have a realized container for this item.  Try to use a recycled container
					// if possible, otherwise generate a new container.
					nRecyclingCount = (uint)m_pFactory.m_tpRecyclableContainers.Count;

					if (nRecyclingCount > 0)
					{
						bool isOwnContainer = false;
						isOwnContainer = spHost.IsItemItsOwnContainer(spItem);
						if (!isOwnContainer)
						{
							spRecycledContainer = m_pFactory.m_tpRecyclableContainers[0];
#if DEBUG
							bool isTransitioning = false;
							CoreImports.UIElement_GetHasTransition((UIElement)spRecycledContainer, out isTransitioning, out _);
							MUX_ASSERT(!isTransitioning, "we should not have put a transitioning item in the recycle queue");
#endif

							m_pFactory.m_tpRecyclableContainers.RemoveAt(0);
							spRecycledContainer.ClearValue(pIsRecycledContainerProperty);  // no longer in recycle queue

#if HAS_UNO
							// TODO Uno: Uno has no separate core object, so there is no null handle to check.
							// It is okay to tab into this element.
							((UIElement)spRecycledContainer).SetSkipFocusSubtree(false);
#else
							if (spRecycledContainer.Cast<UIElement>().GetHandle() is not null)
							{
								// It is okay to tab into this element.
								((CUIElement)spRecycledContainer.Cast<UIElement>().GetHandle()).SetSkipFocusSubtree(false);
							}
#endif

							// When the container is coming from recycling queue we should mark it as not newly realized.
							// It tells to the panel that the container is in the visual tree. But in level1 and higher generators
							// we remove containers from the visual tree and just share them between generators. Thus we should treat them as
							// newly created containers.
							if (0 == m_pFactory.m_nLevel)
							{
								isNewlyRealized = false;
							}
						}
					}

					spItem = spView[itemIndex];
					spGroup = spItem as ICollectionViewGroup;

					if (spGroup is null || !m_pFactory.m_bIsGrouping)
					{
						// generate container for an item
						spContainer = spHost.GetContainerForItem(spItem, spRecycledContainer);
						m_pFactory.LinkContainerToItem(spContainer, spItem);
					}
					else
					{
						// generate container for a group
						spContainer = m_pFactory.ContainerForGroup(spGroup, spRecycledContainer);
					}

					// add the (item, container) to the current block
					if (spContainer != null)
					{
						uBlock = m_cachedState.Block.AsUnrealizedBlock();
						if (uBlock is null)
						{
							throw new InvalidOperationException();
						}
						m_pFactory.Realize(uBlock, m_cachedState.Offset, spItem, spContainer);
					}

				}
				else
				{
					// return existing realized container
					isNewlyRealized = false;
					RealizedItemBlock rib = m_cachedState.Block.AsRealizedBlock();
					spContainer = rib.GetContainerAt(m_cachedState.Offset);
				}

				// advance to the next item
				m_cachedState.ItemIndex = itemIndex;
				if (m_direction == GeneratorDirection.Forward)
				{
					m_cachedState.Block.StepForward(ref m_cachedState, true);
				}
				else
				{
					m_cachedState.Block.StepBackward(ref m_cachedState, true);
				}
			}

			returnValue = spContainer;

		Cleanup:
			// TraceGenerateContainerEnd();
			return returnValue;
		}

		// The map data structure has changed, so the state must change accordingly.
		// This is called in various different ways.
		//  A. Items were moved within the data structure, typically because
		//  items were realized or un-realized.  In this case, the args are:
		//      block - the block from where the items were moved
		//      offset - the offset within the block of the first item moved
		//      count - how many items moved
		//      newBlock - the block to which the items were moved
		//      newOffset - the offset within the new block of the first item moved
		//      deltaCount - the difference between the cumululative item counts
		//                  of newBlock and block
		//  B. An item was added or removed from the data structure.  In this
		//  case the args are:
		//      block - null  (to distinguish case B from case A)
		//      offset - the index of the changed item, w.r.t. the entire item list
		//      count - +1 for insertion, -1 for deletion
		//      others - unused
		//  C. Refresh: all items are returned to a single unrealized block.
		//  In this case, the args are:
		//      block - null
		//      offset - -1 (to distinguish case C from case B)
		//      newBlock = the single unrealized block
		//      others - unused
		internal void OnMapChanged(
			ItemBlock pBlock,
			int offset,
			int count,
			ItemBlock pNewBlock,
			int newOffset,
			int deltaCount)
		{
			// Case A.  Items were moved within the map data structure
			if (pBlock != null)
			{
				// if the move affects this generator, update the cached state
				if (pBlock == m_cachedState.Block && offset <= m_cachedState.Offset &&
					m_cachedState.Offset < offset + count)
				{
					m_cachedState.Block = pNewBlock;
					m_cachedState.Offset += newOffset - offset;
					m_cachedState.Count += deltaCount;
				}
			}
			// Case B.  An item was inserted or deleted
			else if (offset >= 0)
			{
				// if the item occurs before my block, update my item count
				if (offset < m_cachedState.Count)
				{
					m_cachedState.Count += count;
					m_cachedState.ItemIndex += count;
				}
				// if the item occurs within my block before my item, update my offset
				else if (offset < m_cachedState.Count + m_cachedState.Offset)
				{
					m_cachedState.Offset += count;
					m_cachedState.ItemIndex += count;
				}
				// if an insert occurs at my position, update my offset
				else if (offset == m_cachedState.Count + m_cachedState.Offset &&
					count > 0)
				{
					m_cachedState.Offset += count;
					m_cachedState.ItemIndex += count;
				}
			}
			// Case C.  Refresh
			else
			{
				m_cachedState.Block = pNewBlock;
				m_cachedState.Offset += m_cachedState.Count;
				m_cachedState.Count = 0;
			}
		}
	}

	private void MoveToPosition(
		GeneratorPosition position,
		GeneratorDirection direction,
		bool allowStartAtRealizedItem,
		uint nItemsCount,
		out GeneratorState state)
	{
		ItemBlock pBlock = m_pItemMap;
		int itemIndex = 0;

		// first move to the indexed (realized) item
		if (position.Index != -1)
		{
			// find the right block
			int itemCount = 0;
			int index = position.Index;
			pBlock = pBlock.m_pNextBlock;
			while (index >= pBlock.ContainerCount)
			{
				itemCount += pBlock.m_nItemCount;
				index -= pBlock.ContainerCount;
				itemIndex += pBlock.m_nItemCount;
				pBlock = pBlock.m_pNextBlock;
			}

			// set the position
			state.Block = pBlock;
			state.Offset = index;
			state.Count = itemCount;
			state.ItemIndex = itemIndex + index;
		}
		else
		{
			state.Block = m_pItemMap;
			state.Offset = 0;
			state.Count = 0;
			state.ItemIndex = -1;
		}

		// adjust the offset - we always set the state so it points to the next
		// item to be generated.
		int offset = position.Offset;
		if (offset == 0 && (!allowStartAtRealizedItem || state.Block == m_pItemMap))
		{
			offset = (direction == GeneratorDirection.Forward) ? 1 : -1;
		}

		// advance the state according to the offset
		if (offset > 0)
		{
			do
			{
				state.Block.MoveToForward(ref state, ref offset, allowStartAtRealizedItem);
			}
			while (offset > 0 && state.Block != m_pItemMap);
		}
		else if (offset < 0)
		{
			if (state.Block == m_pItemMap)
			{
				state.ItemIndex = state.Count = (int)nItemsCount;
			}
			do
			{
				state.Block.MoveToBackward(ref state, ref offset, allowStartAtRealizedItem);
			}
			while (offset > 0 && state.Block != m_pItemMap);
		}
	}

	// "Realize" the item in a block at the given offset, to be
	// the given item with corresponding container.  This means updating
	// the item map data structure so that the item belongs to a Realized block.
	// It also requires updating the state of every generator to track the
	// changes we make here.
	private void Realize(
		UnrealizedItemBlock pBlock,
		int offset,
		object pItem,
		DependencyObject pContainer)
	{
		RealizedItemBlock prevR = null;
		RealizedItemBlock nextR = null;

		RealizedItemBlock newBlock = null; // new location of the target item
		int newOffset = 0;                  // its offset within the new block

		// if we're realizing the leftmost item and there's room in the
		// previous block, move it there
		if (offset == 0 &&
			(prevR = pBlock.m_pPrevBlock.AsRealizedBlock()) != null &&
			prevR.m_nItemCount < ItemBlock.BlockSize)
		{
			newBlock = prevR;
			newOffset = prevR.m_nItemCount;
			MoveItems(pBlock, offset, 1, newBlock, newOffset, -prevR.m_nItemCount);
			MoveItems(pBlock, 1, pBlock.m_nItemCount, pBlock, 0, +1);
		}

		// if we're realizing the rightmost item and there's room in the
		// next block, move it there
		else if (offset == pBlock.m_nItemCount - 1 &&
			(nextR = pBlock.m_pNextBlock.AsRealizedBlock()) != null &&
			nextR.m_nItemCount < ItemBlock.BlockSize)
		{
			newBlock = nextR;
			newOffset = 0;
			MoveItems(newBlock, 0, newBlock.m_nItemCount, newBlock, 1, -1);
			MoveItems(pBlock, offset, 1, newBlock, newOffset, offset);
		}

		// otherwise we need a new block for the target item
		else
		{
			newBlock = new RealizedItemBlock();

			newOffset = 0;

			// if target is leftmost item, insert it before remaining items
			if (offset == 0)
			{
				newBlock.InsertBefore(pBlock);
				MoveItems(pBlock, offset, 1, newBlock, newOffset, 0);
				MoveItems(pBlock, 1, pBlock.m_nItemCount, pBlock, 0, +1);
			}

			// if target is rightmost item, insert it after remaining items
			else if (offset == pBlock.m_nItemCount - 1)
			{
				newBlock.InsertAfter(pBlock);
				MoveItems(pBlock, offset, 1, newBlock, newOffset, offset);
			}

			// otherwise split the block into two, with the target in the middle
			else
			{
				UnrealizedItemBlock newUBlock = new UnrealizedItemBlock();

				newUBlock.InsertAfter(pBlock);
				newBlock.InsertAfter(pBlock);
				MoveItems(pBlock, offset + 1, pBlock.m_nItemCount - offset - 1, newUBlock, 0, offset + 1);
				MoveItems(pBlock, offset, 1, newBlock, 0, offset);
			}
		}

		RemoveAndCoalesceBlocksIfNeeded(pBlock);

		// add the new target to the map
		newBlock.RealizeItem(newOffset, pItem, pContainer);
	}

	private void RemoveAndCoalesceBlocksIfNeeded(
		ItemBlock pBlock)
	{
		if (pBlock != null && pBlock != m_pItemMap && pBlock.m_nItemCount == 0)
		{
			// coalesce adjacent unrealized blocks
			if (pBlock.m_pPrevBlock.AsUnrealizedBlock() != null && pBlock.m_pNextBlock.AsUnrealizedBlock() != null)
			{
				MoveItems(pBlock.m_pNextBlock, 0, pBlock.m_pNextBlock.m_nItemCount, pBlock.m_pPrevBlock, pBlock.m_pPrevBlock.m_nItemCount, -pBlock.m_pPrevBlock.m_nItemCount - 1);
				pBlock.m_pNextBlock.Remove();
			}

			pBlock.Remove();
		}
	}

	// Move 'count' items starting at position 'offset' in block 'block'
	// to position 'newOffset' in block 'newBlock'.  The difference between
	// the cumulative item counts of newBlock and block is given by 'deltaCount'.
	private void MoveItems(
		ItemBlock pBlock,
		int offset,
		int count,
		ItemBlock pNewBlock,
		int newOffset,
		int deltaCount)
	{
		RealizedItemBlock ribSrc = pBlock.AsRealizedBlock();
		RealizedItemBlock ribDst = pNewBlock.AsRealizedBlock();

		// when both blocks are Realized, entries must be physically copied
		if (ribSrc != null && ribDst != null)
		{
			ribDst.CopyEntries(ribSrc, offset, count, newOffset);
		}
		// when the source block is Realized, clear the vacated entries -
		// to avoid leaks.  (No need if it's now empty - the block will get GC'd).
		else if (ribSrc != null && ribSrc.m_nItemCount > count)
		{
			ribSrc.ClearEntries(offset, count);
		}

		// update block information
		pBlock.m_nItemCount -= count;
		pNewBlock.m_nItemCount += count;

		// tell generators what happened
		if (m_pGenerator != null)
		{
			m_pGenerator.OnMapChanged(pBlock, offset, count, pNewBlock, newOffset, deltaCount);
		}
	}

	// create a group item for the given group
	private DependencyObject ContainerForGroup(
		ICollectionViewGroup pGroup)
	{
		bool shouldHide = false;
		GroupItem spGroupItem;
		ItemContainerGenerator spGenerator;
		TrackerCollection<DependencyObject> spRecyclableContainers;

		shouldHide = ShouldHide(pGroup);

		// normal group - link a new GroupItem]
		spGroupItem = new GroupItem();

		LinkContainerToItem(spGroupItem, pGroup);

		// create the generator
		spRecyclableContainers = new TrackerCollection<DependencyObject>();
		spGenerator = ItemContainerGenerator.CreateGenerator(this, spGroupItem, spRecyclableContainers);
		spGroupItem.SetGenerator(spGenerator);

		if (shouldHide)
		{
			spGroupItem.Hide();
		}

		return spGroupItem;
	}

	// create a group item for the given group using recycled group item if possible
	private DependencyObject ContainerForGroup(
		ICollectionViewGroup pGroup,
		DependencyObject pRecycledContainer)
	{
		bool shouldHide = false;
		GroupItem spGroupItem;

		shouldHide = ShouldHide(pGroup);

		// normal group - link a new GroupItem
		if (pRecycledContainer is null)
		{
			spGroupItem = new GroupItem();
		}
		else
		{
			GroupItem spAbstractItem;
			spAbstractItem = (GroupItem)pRecycledContainer;
			spGroupItem = spAbstractItem;
		}

		LinkContainerToItem(spGroupItem, pGroup);

		// create the generator
		if (pRecycledContainer is null)
		{
			ItemContainerGenerator spGenerator;
			if (m_tpSharedRecyclableContainers is null)
			{
				TrackerCollection<DependencyObject> spSharedRecyclableContainers;
				spSharedRecyclableContainers = new TrackerCollection<DependencyObject>();
				m_tpSharedRecyclableContainers = spSharedRecyclableContainers;
			}
			spGenerator = ItemContainerGenerator.CreateGenerator(this, spGroupItem, m_tpSharedRecyclableContainers);
			spGroupItem.SetGenerator(spGenerator);
		}
		else
		{
			if (spGroupItem.m_tpGenerator is null)
			{
				throw new InvalidOperationException();
			}
			((ItemContainerGenerator)spGroupItem.m_tpGenerator).Refresh();
		}

		if (shouldHide)
		{
			spGroupItem.Hide();
		}

		return spGroupItem;
	}

	private void GetBlockAndPosition(
		uint itemIndex,
		out GeneratorPosition position,
		out ItemBlock pItemBlock,
		out int offsetFromBlockStart)
	{
		int containerIndex = 0;

		pItemBlock = null;
		offsetFromBlockStart = (int)itemIndex;
		position = default;
		position.Index = -1;
		position.Offset = 0;

		for (pItemBlock = m_pItemMap.m_pNextBlock; pItemBlock != m_pItemMap; pItemBlock = pItemBlock.m_pNextBlock)
		{
			if (offsetFromBlockStart >= pItemBlock.m_nItemCount)
			{
				// item belongs to a later block, increment the containerIndex
				containerIndex += pItemBlock.ContainerCount;
				offsetFromBlockStart -= pItemBlock.m_nItemCount;
			}
			else
			{
				// item belongs to this block.  Determine the container index and offset
				if (pItemBlock.ContainerCount > 0)
				{
					// block has realized items
					position.Index = containerIndex + offsetFromBlockStart;
					position.Offset = 0;
				}
				else
				{
					// block has unrealized items
					position.Index = containerIndex - 1;
					position.Offset = offsetFromBlockStart + 1;
				}

				break;
			}
		}

		if (pItemBlock == m_pItemMap)
		{
			// itemIndex out of the range of items.
			throw new ArgumentException(null, nameof(itemIndex));
		}
	}

	// prepare the grouping information.  Called from RemoveAll.
	private void PrepareGrouping()
	{
		IGeneratorHost spHost = null;
		GroupStyle spGroupStyle = null;
		IList<object> spView;
		IObservableVector<object> spObservableItems = null;
		IList<object> spHostView;

		m_wrHost?.TryGetTarget(out spHost);
		if (spHost is null)
		{
			throw new InvalidOperationException();
		}

		spView = spHost.View;
		spHostView = spView;

		if (m_nLevel == 0)
		{
			bool isGrouping = false;

			spGroupStyle = spHost.GetGroupStyle(null, m_nLevel);

			if (spGroupStyle != null)
			{
				ICollectionView spCollectionView;

				spCollectionView = spHost.CollectionView;
				if (spCollectionView != null)
				{
					spObservableItems = spCollectionView.CollectionGroups;
					if (spObservableItems != null) // if collection groups are null we default to no grouping even if the GroupStyle is set.
					{
						spView = spObservableItems;
						isGrouping = true;
					}
				}
			}

			spHost.SetIsGrouping(isGrouping);
		}
		else
		{
			object spItem;
			GroupItem spGroupItem = null;
			ICollectionViewGroup spGroup;

			m_wrPeer?.TryGetTarget(out spGroupItem);

			spItem = spGroupItem.ReadLocalValue(ItemForItemContainerProperty);
			spGroup = spItem as ICollectionViewGroup;

			if (spGroup != null)
			{
				spGroupStyle = spHost.GetGroupStyle(spGroup, m_nLevel);
				spObservableItems = spGroup.GroupItems;
				spView = spObservableItems;
				spHostView = spView;
			}
		}

		if (m_tpObservableItemsSource != spObservableItems)
		{
			if (m_tpObservableItemsSource != null)
			{
				m_tpObservableItemsSource.VectorChanged -= OnItemCollectionChanged;
			}

			m_tpObservableItemsSource = spObservableItems;

			if (m_tpObservableItemsSource != null)
			{
				// TODO Uno: Investigate potential leak: the observed collection holds the generator strongly.
				m_tpObservableItemsSource.VectorChanged += OnItemCollectionChanged;
			}
		}

		if (m_tpGroupStyle != spGroupStyle)
		{
			if (m_tpGroupStyle != null)
			{
				m_tpGroupStyle.PropertyChanged -= OnGroupStylePropertyChanged;
			}

			m_tpGroupStyle = spGroupStyle;

			if (m_tpGroupStyle != null)
			{
				// TODO Uno: Investigate potential leak: a shared GroupStyle holds the generator strongly.
				m_tpGroupStyle.PropertyChanged += OnGroupStylePropertyChanged;
			}
		}

		m_bIsGrouping = (spView != spHostView);

		m_tpView = spView;
	}

	// should the given group be hidden?
	private bool ShouldHide(
		ICollectionViewGroup pGroup)
	{
		uint nItemsCount = 0;
		bool returnValue;

		if (m_tpGroupStyle is null)
		{
			throw new InvalidOperationException();
		}
		returnValue = m_tpGroupStyle.HidesIfEmpty; // user asked to hide
		if (returnValue)
		{
			IObservableVector<object> spGroupItems;
			IList<object> spGroupItemsVector;

			spGroupItems = pGroup.GroupItems;
			spGroupItemsVector = spGroupItems;
			nItemsCount = (uint)spGroupItemsVector.Count;
			returnValue = nItemsCount == 0; // group is empty
		}

		return returnValue;
	}

	// Called when any property of GroupStyle changes.
	private void OnGroupStylePropertyChanged(
		object pSender,
		global::System.ComponentModel.PropertyChangedEventArgs e) => OnRefresh();

	// establish the link from the container to the corresponding item
	private void LinkContainerToItem(
		DependencyObject pContainer,
		object pItem)
	{
		DependencyObject spDOInterface;
		FrameworkElement spContainerAsFE;

		ArgumentNullException.ThrowIfNull(pContainer);

		// always set the ItemForItemContainer property
		pContainer.SetValue(ItemForItemContainerProperty, pItem);


		spDOInterface = pItem as DependencyObject;
		if (spDOInterface == pContainer)
		{
			return;
		}

		// for non-direct items, set the DataContext property
		spContainerAsFE = (FrameworkElement)pContainer;
		spContainerAsFE.DataContext = pItem;
	}

	// unlink the container from the corresponding item
	private void UnlinkContainerFromItem(
		DependencyObject pContainer,
		bool isRecycling,
		bool isFinishingDeferredAction = false)
	{
		ArgumentNullException.ThrowIfNull(pContainer);

		// If we're part of a graph that got GC'ed, then don't worry about doing the following
		// cleanup. All of these objects will be removed from memory soon anyway.
		{
#if HAS_UNO
			// TODO Uno: Managed references keep the container alive, so there is no peg to take.
			var peggedContainer = true;
#else
			auto peggedContainer = ctl::try_make_autopeg(static_cast<DependencyObject*>(pContainer));
#endif

			if (peggedContainer)
			{
				bool isTransitioning = false;
				object spItem;
				UIElement spContainerAsUI;
				DependencyProperty pItemForItemContainerProperty = ItemForItemContainerProperty;
				TransitionTrigger trigger = TransitionTrigger.Layout;
				DeferredGeneratorUnlinkActionPayload spPayload;

				spContainerAsUI = pContainer as UIElement;

				spItem = pContainer.GetValue(pItemForItemContainerProperty);

#if HAS_UNO
				// TODO Uno: Uno has no separate core object, so there is no null handle to check.
				CoreImports.UIElement_GetHasTransition(spContainerAsUI, out isTransitioning, out trigger);
#else
				if (spContainerAsUI.GetHandle() != null) // Note: GetHandle can return NULL during shutdown.
				{
					CoreImports.UIElement_GetHasTransition((CUIElement)spContainerAsUI.GetHandle(), out isTransitioning, out trigger);
				}
#endif

				// only defer if we are unloading (recycling will have cancelled all other types)
				if (!isFinishingDeferredAction && isTransitioning && trigger == TransitionTrigger.Unload)
				{
					spPayload = new DeferredGeneratorUnlinkActionPayload();
					spPayload.InitializePayload(this, isRecycling);

#if HAS_UNO
					// TODO Uno: the payload goes through the setter instead of the DeferredUnlinkingPayload property.
					CoreImports.UIElement_SetDeferUnlinkContainer((UIElement)pContainer, spPayload);
#else
					pContainer.SetValue(DeferredUnlinkingPayloadProperty, spPayload);

					CoreImports.UIElement_SetDeferUnlinkContainer((CUIElement)((UIElement)pContainer).GetHandle());
#endif
				}
				else
				{
					IGeneratorHost spHost = null;

					pContainer.ClearValue(pItemForItemContainerProperty);

					if (m_wrHost is not null && m_wrHost.TryGetTarget(out spHost) && (spHost is not null))
					{
						spHost.ClearContainerForItem(pContainer, spItem);
					}
				}

				if (spContainerAsUI != null)
				{
					spContainerAsUI.SetIsLocationValid(false);
				}
			}
		}
	}

	// ItemsControl informs the generator when collection is going to fire Collection changed event.
	// Called  when items collection changes, before Selector is called.
	// This method won't be called for pure ItemsControl which is template part of GroupItem
	internal void NotifyOfSourceChanged(
		IObservableVector<object> pSender,
		IVectorChangedEventArgs e)
	{
		CollectionChange action;
		uint nIndex;

		ArgumentNullException.ThrowIfNull(pSender);
		ArgumentNullException.ThrowIfNull(e);
		action = e.CollectionChange;

		// if we get reset event from parent collection we should handle it to refresh items in the group.
		if (CollectionChange.Reset != action && m_bIsGrouping && m_tpObservableItemsSource != pSender)
		{
			return;
		}

		switch (action)
		{
			case CollectionChange.ItemInserted:

				// Do stage 0 here so that it happens before the rest of Selector::NotifyOfSourceChanged().
				// This is only necessary when not grouping.
				// When we recycle GroupItem its generator will still get NotifyOfSourceChanged call from
				// collection which we used to listen. In ItemsControl we are no disconnecting from that collection due to
				// performance reasons but we are disconnecting from it in ItemContainerGenerator, thus m_tpObservableItemsSource
				// after disconnection is NULL.
				//
				// We know that in grouping scenario we have just level 0 generator so for non-grouping scenario we still call OnItemAdd.
				// For grouping scenarios m_tpObservableItemsSource will be not null for main collection - collection of groups,
				// m_tpObservableItemsSource will be not null for inner collections - items of group, but it will be null as we recycle it.
				// Thus checking m_tpObservableItemsSource is not always sufficient.
				if (m_tpObservableItemsSource is null && m_nLevel == 0)
				{
					nIndex = e.Index;
					// Do "stage 0" of item insertion now, to insure that the generator has a slot for the new
					// item before the rest of Selector::NotifyOfSourceChanged() runs.
					OnItemAdded(nIndex);
				}

				break;

			case CollectionChange.ItemRemoved:
				// nothing in stage 0; OnItemRemoved() happens in stage 1.
				break;

			case CollectionChange.ItemChanged:
				// nothing in stage 0; OnItemReplaced() happens in stage 1.
				break;

			case CollectionChange.Reset:
				// nothing in stage 0; OnRefresh() happens in stage 1.
				break;

			default:
				// Impossible to get here:
				// TODO Uno: __assume(0) has no C# equivalent.
				break;
		}
	}

	// Called  when items collection changes, after Selector is called.
	private void OnItemCollectionChanged(
		IObservableVector<object> pSender,
		IVectorChangedEventArgs e)
	{
		CollectionChange action;
		uint nIndex = 0;

		ArgumentNullException.ThrowIfNull(pSender);
		ArgumentNullException.ThrowIfNull(e);
		action = e.CollectionChange;

		// if we get reset event from parent collection we should handle it to refresh items in the group.
		if (CollectionChange.Reset != action && m_bIsGrouping && m_tpObservableItemsSource != pSender)
		{
			return;
		}

		switch (action)
		{
			case CollectionChange.ItemInserted:

				// In grouping mode, stage 0 won't have happened yet, so do stage 0 here.
				if (m_PositionFromNotify.Index == -1 && m_PositionFromNotify.Offset == -1)
				{
					// Do "stage 0" here (instead of in NotifyOfSourceChanged(), which never got called).

					nIndex = e.Index;
					OnItemAdded(nIndex);
				}

				// Most of CollectionChange_ItemInserted happened in "stage 0".

				// By this point, "stage 0" must have filled out m_PositionFromNotify, which means it
				// isn't equal to the "not in use" special value.
				MUX_ASSERT(!(m_PositionFromNotify.Index == -1 && m_PositionFromNotify.Offset == -1));

				// Tell layout what happened.  This is "stage 1".
				RaiseItemsChanged(action, m_PositionFromNotify, 1, 0);

				// Now m_PositionFromNotify is no longer in use, so set it back to the
				// "not in use" special value.
				m_PositionFromNotify.Index = -1;
				m_PositionFromNotify.Offset = -1;

				break;

			case CollectionChange.ItemRemoved:

				// Most of CollectionChange_ItemRemoved happens here (not in stage 0).

				nIndex = e.Index;
				OnItemRemoved(nIndex);

				break;

			case CollectionChange.ItemChanged:

				// Most of CollectionChange_ItemChanged happens here (not in stage 0).

				nIndex = e.Index;
				OnItemReplaced(nIndex);

				break;

			case CollectionChange.Reset:

				// Most of CollectionChange_Reset happens here (not in stage 0).

				OnRefresh();
				HideGroupItemIfEmpty();

				break;

			default:
				// impossible to get here:
				// TODO Uno: __assume(0) has no C# equivalent.
				break;
		}
	}

	private void OnItemAdded(uint nIndex)
	{
		GeneratorPosition position = new GeneratorPosition { Index = -1, Offset = 0 };

		ItemBlock pBlock = m_pItemMap.m_pNextBlock;
		int offset = (int)nIndex;
		while (pBlock != m_pItemMap && offset >= pBlock.m_nItemCount)
		{
			offset -= pBlock.m_nItemCount;
			position.Index += pBlock.ContainerCount;
			pBlock = pBlock.m_pNextBlock;
		}

		position.Offset = offset + 1;

		// if it's an unrealized block, add the item by bumping the count
		UnrealizedItemBlock uib = pBlock.AsUnrealizedBlock();
		if (uib != null)
		{
			MoveItems(uib, offset, 1, uib, offset + 1, 0);
			++uib.m_nItemCount;
		}

		// if the item can be added to a previous unrealized block, do so
		else if ((offset == 0 || pBlock == m_pItemMap) &&
			((uib = pBlock.m_pPrevBlock.AsUnrealizedBlock()) != null))
		{
			position.Offset = ++uib.m_nItemCount;
		}

		// otherwise, create a new unrealized block
		else
		{
			uib = new UnrealizedItemBlock();
			uib.m_nItemCount = 1;

			// split the current realized block, if necessary
			RealizedItemBlock rib = null;
			if (offset > 0 && (rib = pBlock.AsRealizedBlock()) != null)
			{
				RealizedItemBlock newBlock = new RealizedItemBlock();

				MoveItems(rib, offset, rib.m_nItemCount - offset, newBlock, 0, offset);
				newBlock.InsertAfter(rib);
				position.Index += pBlock.ContainerCount;
				position.Offset = 1;
				pBlock = newBlock;
			}

			uib.InsertBefore(pBlock);
		}

		// tell generators what happened
		if (m_pGenerator != null)
		{
			m_pGenerator.OnMapChanged(null, (int)nIndex, +1, null, 0, 0);
		}

		// Remember the position from "stage 0" for use by "stage 1", and assert that
		// "stage 0" and "stage 1" of item insertion happen in pairs like they should.
		MUX_ASSERT(m_PositionFromNotify.Index == -1 && m_PositionFromNotify.Offset == -1);
		m_PositionFromNotify = position;
		MUX_ASSERT(!(m_PositionFromNotify.Index == -1 && m_PositionFromNotify.Offset == -1));
	}

	private void OnItemRemoved(uint nIndex)
	{
		GeneratorPosition position = new GeneratorPosition { Index = (int)nIndex, Offset = 0 };
		DependencyObject spContainer = null;    // the corresponding container
		int containerCount = 0;

		// search for the deleted item
		ItemBlock pBlock = null;
		int offsetFromBlockStart = 0;
		GetBlockAndPosition(nIndex, out position, out pBlock, out offsetFromBlockStart);

		RealizedItemBlock rib = pBlock.AsRealizedBlock();
		if (rib != null)
		{
			containerCount = 1;
			spContainer = rib.GetContainerAt(offsetFromBlockStart);
		}

		// remove the item, and remove the block if it's now empty
		if (rib != null && rib.m_nItemCount - 1 == offsetFromBlockStart)
		{
			// There's no entries in the block behind this one with which to overwrite it.
			// Instead, we just need to clear it.
			rib.ClearEntries(offsetFromBlockStart, 1);
		}
		else
		{
			MoveItems(pBlock, offsetFromBlockStart + 1, pBlock.m_nItemCount - offsetFromBlockStart - 1, pBlock, offsetFromBlockStart, 0);
		}
		--pBlock.m_nItemCount;

		RemoveAndCoalesceBlocksIfNeeded(pBlock);

		// tell generators what happened
		if (m_pGenerator != null)
		{
			m_pGenerator.OnMapChanged(null, (int)nIndex, -1, null, 0, 0);
		}

		// tell layout what happened
		RaiseItemsChanged(CollectionChange.ItemRemoved, position, 1, (uint)containerCount);

		// unhook the container.  Do this after layout has (presumably) removed it from
		// the UI, so that it doesn't inherit DataContext falsely.
		if (spContainer != null)
		{
			UnlinkContainerFromItem(spContainer, false);
		}

		// Check if a group has become empty and notify the parent if so, so it can be hidden.
		HideGroupItemIfEmpty();
	}

	private void OnItemReplaced(uint nIndex)
	{
		GeneratorPosition position = new GeneratorPosition { Index = (int)nIndex, Offset = 0 };

		// search for the replaced item
		ItemBlock pBlock = null;
		int offsetFromBlockStart = 0;
		GetBlockAndPosition(nIndex, out position, out pBlock, out offsetFromBlockStart);

		// If the item is in an UnrealizedItemBlock, then this change need not
		// be made to the _itemsMap as we are replacing an unrealized item with another unrealized
		// item in the same place.
		RealizedItemBlock rib = pBlock.AsRealizedBlock();
		if (rib != null)
		{
			IGeneratorHost spHost = null;
			IList<object> spView;
			object spNewItem;
			DependencyObject spOldContainer;
			SelectorItem spOldContainerAsSelectorItem;
			bool oldContainerIsPlaceholder = false;

			m_wrHost?.TryGetTarget(out spHost);
			if (spHost is null)
			{
				throw new InvalidOperationException();
			}

			spView = View;
			spNewItem = spView[(int)nIndex];

			spOldContainer = rib.GetContainerAt(offsetFromBlockStart);

			// behavior of replacing is to remove the old container and
			// insert a new container.
			// However, if the current container is a placeholder, we should be able
			// to re-use it. This is kind of a problem, because now we forego the
			// possibility of choosing a different container based on the item that
			// is being set. However, performance wise this is the only option that we should
			// offer.

			// find if the current container is a placeholder
			// this is marked on the selectorItem class. We should consider moving this to a much much
			// lower type, something like FE or UIE even.
			// Not only would that break this weird dependency, but it would open up the
			// coupling of selectoritem to placeholder functionality.
			spOldContainerAsSelectorItem = spOldContainer as SelectorItem;
			if (spOldContainerAsSelectorItem != null)
			{
				oldContainerIsPlaceholder = spOldContainerAsSelectorItem.GetIsPlaceholder();
			}

			if (oldContainerIsPlaceholder)
			{
				// if we are a placeholder, we should just unlink the container from the current item
				// and link it to the new one

				UnlinkContainerFromItem(spOldContainer, false); // todo: this actually sets the location is invalid.. which is not true
				LinkContainerToItem(spOldContainer, spNewItem);

				spHost.PrepareItemContainer(spOldContainer, spNewItem);
			}
			else
			{
				DependencyObject spNewContainer;
				ICollectionViewGroup spGroup;

				spGroup = spNewItem as ICollectionViewGroup;
				if (spGroup is null || !m_bIsGrouping)
				{
					spNewContainer = spHost.GetContainerForItem(spNewItem, null);
					MUX_ASSERT(spNewContainer != null);

					// replace the old item with the new one
					rib.RealizeItem(offsetFromBlockStart, spNewItem, spNewContainer);

					// hook up the container to the new item
					LinkContainerToItem(spNewContainer, spNewItem);
				}
				else
				{
					spNewContainer = ContainerForGroup(spGroup);
					MUX_ASSERT(spNewContainer != null);

					// replace the old item with the new one
					rib.RealizeItem(offsetFromBlockStart, spNewItem, spNewContainer);
				}

				// tell layout what happened
				RaiseItemsChanged(CollectionChange.ItemChanged, position, 1, 1);

				UnlinkContainerFromItem(spOldContainer, false);

				spHost.PrepareItemContainer(spNewContainer, spNewItem);
			}
		}
	}

	private void HideGroupItemIfEmpty()
	{
		int itemsCount = 0;

		if (m_nLevel > 0)
		{
			itemsCount = GetCount();
			if (itemsCount == 0)
			{
				GroupItem spGroupItem = null;

				// This may be an empty subgroup.
				m_wrPeer?.TryGetTarget(out spGroupItem);

				if (spGroupItem != null)
				{
					bool shouldHide = false;
					object spItem;
					ICollectionViewGroup spGroup;
					ItemContainerGenerator spParent = null;

					spItem = spGroupItem.ReadLocalValue(ItemForItemContainerProperty);
					spGroup = spItem as ICollectionViewGroup;

					m_wrParent?.TryGetTarget(out spParent);

					// The group could be null if the parent generator has already unhooked its container.
					if (spGroup != null &&
						spParent != null)
					{
						shouldHide = spParent.ShouldHide(spGroup);
					}

					if (shouldHide)
					{
						spGroupItem.Hide();
					}
				}
			}
		}
	}

	private void OnRefresh()
	{
		GeneratorPosition position = new GeneratorPosition { Index = -1, Offset = 0 };

		RaiseItemsChanged(CollectionChange.Reset, position, 0, 0);
		RemoveAll();
	}

	private void RaiseItemsChanged(
	CollectionChange action,
	GeneratorPosition position,
	uint nItemsCount,
	uint nContainersCount)
	{
		GeneratorPosition oldPosition = new GeneratorPosition { Index = -1, Offset = 0 };
		ItemsChangedEventArgs spArgs;

		// TODO Uno: WinUI checks that the event source was created, which happens on the first subscription.
		if (ItemsChanged is { } m_spEventSource)
		{
			// Create the args
			spArgs = new ItemsChangedEventArgs();

			spArgs.Action = (int)action;
			spArgs.Position = position;
			spArgs.OldPosition = oldPosition;
			spArgs.ItemCount = (int)nItemsCount;
			spArgs.ItemUICount = (int)nContainersCount;

			// Raise the event
			m_spEventSource(this, spArgs);
		}
	}

	// IReferenceTrackerInternal
	// TODO Uno: Reference tracking is not needed in managed code.
	//private void OnReferenceTrackerWalk(INT walkType) // final
	//{
	//	// Do the standard walk first.
	//	ItemContainerGeneratorGenerated.OnReferenceTrackerWalk(walkType);
	//
	//	EReferenceTrackerWalkType walkTypeAsEnum = static_cast<EReferenceTrackerWalkType>(walkType);
	//
	//	m_tpObservableItemsSource.ReferenceTrackerWalk(walkTypeAsEnum);
	//
	//	// Forward walk to the event source
	//	if (m_spEventSource)
	//	{
	//		m_spEventSource.ReferenceTrackerWalk(walkTypeAsEnum);
	//	}
	//
	//	// Now walk any objects not tracked by the live tree.
	//	ItemBlock* pItemMap = m_pItemMap;
	//	if (pItemMap != NULL)
	//	{
	//		do
	//		{
	//			RealizedItemBlock* pRealizedBlock = pItemMap.AsRealizedBlock();
	//
	//			if (pRealizedBlock != NULL)
	//			{
	//				for (int offset = 0; offset < pRealizedBlock.get_ContainerCount(); ++offset)
	//				{
	//					pRealizedBlock._entry[offset]._container.ReferenceTrackerWalk(walkTypeAsEnum);
	//					pRealizedBlock._entry[offset]._item.ReferenceTrackerWalk(walkTypeAsEnum);
	//				}
	//			}
	//
	//			pItemMap = pItemMap.m_pNextBlock;
	//		} while (pItemMap != m_pItemMap);
	//	}
	//}

	private partial class DeferredGeneratorUnlinkActionPayload
	{
		internal void InitializePayload(ItemContainerGenerator pGenerator, bool isRecycling)
		{
			m_tpGenerator = pGenerator;
			m_isRecycling = isRecycling;
		}

		internal override void Execute(UIElement pContainer) => m_tpGenerator.UnlinkContainerFromItem(pContainer, m_isRecycling, true);
	}

	//static
	internal static void ExecuteDeferredUnlinkAction(UIElement nativeTarget)
	{
		object spPayload;
#if HAS_UNO
		// TODO Uno: Uno has no core/peer split and keeps the payload on the layout transition storage
		// (see UIElementCollection.crossruntime.cs, which already runs it).
		UIElement spContainer = nativeTarget;
		spPayload = spContainer.m_pLayoutTransitionStorage?.m_deferredUnlinkingPayload;
#else
		DependencyProperty pDeferredUnlinkingPayloadProperty = DeferredUnlinkingPayloadProperty;

		DependencyObject spContainer;
		spContainer = DXamlCore.GetCurrent().GetPeer(nativeTarget);

		spPayload = spContainer.GetValue(pDeferredUnlinkingPayloadProperty);
#endif

		if (spPayload != null)
		{
			((DeferredUnlinkActionPayload)spPayload).Execute((UIElement)spContainer);
		}

#if HAS_UNO
		if (spContainer.m_pLayoutTransitionStorage is { } pStorage)
		{
			pStorage.m_deferredUnlinkingPayload = null;
		}
#else
		spContainer.ClearValue(pDeferredUnlinkingPayloadProperty);
#endif
	}

	// Protected implementation of IItemContainerMapping
	// TODO Uno: IItemContainerMapping is declared on the class, so no QueryInterface override is needed.
	// Original C++:
	// HRESULT
	//     ItemContainerGenerator::QueryInterfaceImpl(
	//     _In_ REFIID iid,
	//     _Outptr_ void** ppObject)
	// {
	//     if (InlineIsEqualGUID(iid, __uuidof(IItemContainerMapping)))
	//     {
	//         *ppObject = static_cast<IItemContainerMapping*>(this);
	//     }
	//     else
	//     {
	//         RRETURN(ItemContainerGeneratorGenerated::QueryInterfaceImpl(iid, ppObject));
	//     }
	//
	//     AddRefOuter();
	//     RRETURN(S_OK);
	// }

	object IItemContainerMapping.ItemFromContainer(
		DependencyObject container) => ItemFromContainer(container);

	DependencyObject IItemContainerMapping.ContainerFromItem(
		object item) => ContainerFromItem(item);

	int IItemContainerMapping.IndexFromContainer(
		DependencyObject container) => IndexFromContainer(container);

	DependencyObject IItemContainerMapping.ContainerFromIndex(
		int index) => ContainerFromIndex(index);

	// Return true if the requested item index is in the range of the available item count.
	internal bool IsIndexInRange(
		int itemIndex)
	{
		bool isInRange = false;

		// The requested index value must be in the range of the stored item map.
		if (itemIndex >= 0)
		{
			ItemBlock pItemBlock = null;
			int offsetFromBlockStart = itemIndex;

			for (pItemBlock = m_pItemMap.m_pNextBlock; pItemBlock != m_pItemMap; pItemBlock = pItemBlock.m_pNextBlock)
			{
				if (offsetFromBlockStart >= pItemBlock.m_nItemCount)
				{
					// The itemIndex belongs to a later block, decrease the offsetFromBlockStart
					offsetFromBlockStart -= pItemBlock.m_nItemCount;
				}
				else
				{
					break;
				}
			}

			if (pItemBlock != m_pItemMap)
			{
				isInRange = true;
			}
		}

		return isInRange;
	}
}
