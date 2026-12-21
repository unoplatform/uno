// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListViewBase_Partial_SemanticZoomInformation.cpp

#nullable enable

using System;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Foundation.Collections;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls;

partial class ListViewBase
{
	// Prepare the view for a zoom transition.
	private void InitializeViewChangeImpl()
	{
		SemanticZoom? spSemanticZoomOwner;

		// block scrollbars from showing during sezo operation
		if (m_tpScrollViewer is not null)
		{
#if !HAS_UNO
			// TODO Uno: ScrollViewer has no BlockIndicatorsFromShowing.
			m_tpScrollViewer.BlockIndicatorsFromShowing();
#else
			// TODO Uno specific: Block the indicators of the ScrollViewer's scroll bars directly, which is what
			// BlockIndicatorsFromShowing does besides going to the NoIndicator state.
			m_tpScrollViewer.ElementHorizontalScrollBar?.BlockIndicatorFromShowing();
			m_tpScrollViewer.ElementVerticalScrollBar?.BlockIndicatorFromShowing();
#endif
		}

		// need to precalculate the focusstate our item is going to be in
		// since the sezo will lose the trigger state soon
		spSemanticZoomOwner = SemanticZoomOwner;

		if (spSemanticZoomOwner is not null)
		{
			SemanticZoom spSemanticZoomOwnerConcrete = spSemanticZoomOwner;
			m_semanticZoomCompletedFocusState = FocusState.Programmatic;

			if (spSemanticZoomOwnerConcrete.GetIsProcessingKeyboardInput() ||
				spSemanticZoomOwnerConcrete.GetIsProcessingPointerInput())
			{
				// will set focus to the destination element using either keyboard or pointer focus depending on what
				// triggered the statechange.
				m_semanticZoomCompletedFocusState =
					spSemanticZoomOwnerConcrete.GetIsProcessingKeyboardInput() ?
					FocusState.Keyboard :
					FocusState.Pointer;
			}
		}
	}

	// Cleanup the view after a zoom transition.
	private void CompleteViewChangeImpl()
	{
		// unblock scrollbars from showing during sezo operation
		if (m_tpScrollViewer is not null)
		{
#if !HAS_UNO
			// TODO Uno: ScrollViewer has no ResetBlockIndicatorsFromShowing.
			m_tpScrollViewer.ResetBlockIndicatorsFromShowing();
#else
			// TODO Uno specific: Unblock the indicators of the ScrollViewer's scroll bars directly (see InitializeViewChangeImpl).
			m_tpScrollViewer.ElementHorizontalScrollBar?.ResetBlockIndicatorFromShowing();
			m_tpScrollViewer.ElementVerticalScrollBar?.ResetBlockIndicatorFromShowing();
#endif
		}
	}

	// Forces content to scroll until the coordinate space of the SemanticZoomLocation is
	// visible.
	private void MakeVisibleImpl(
		SemanticZoomLocation pItem)
	{
		object? spItem;
		SemanticZoomLocation spSemanticLocation = pItem;
		bool isJumpListEnabled = false;
		bool isZoomedInView = false;

		SemanticZoom? spSemanticZoomOwner = SemanticZoomOwner;
		if (spSemanticZoomOwner is not null)
		{
			isJumpListEnabled = true;

			// For threshold, the jumplist behavior of aligning the items in zoomed out view and zoomed in view
			// is the converged behavior
			isZoomedInView = IsZoomedInView;
		}

		spItem = spSemanticLocation.Item;
		if (spItem is not null)
		{
			ItemCollection spItems;

			// Get the index of the corresponding item
			spItems = Items;

			if (m_tpScrollViewer is not null)
			{
				bool canScrollIntoView = false;
				canScrollIntoView = CanScrollIntoView();
				if (canScrollIntoView)
				{
					DependencyObject? spContainer = null;
					uint groupItemIndex = 0;
					bool foundGroup = false;

					// this could be a group, let's try that first
					GetGroupItemIndex(spItem, out groupItemIndex, out foundGroup);

					// On the phone when exiting the JumpList, we want to force top alignment for the selected group
					ScrollIntoViewAlignment alignment = ScrollIntoViewAlignment.Default;
					if (isJumpListEnabled && isZoomedInView && foundGroup)
					{
						alignment = ScrollIntoViewAlignment.Leading;
					}

					// whether spItem is a group or an actual item, this should work
#if !HAS_UNO
					ScrollIntoView(spItem, alignment);
#else
					// TODO Uno specific: Uno's ScrollIntoView ignores group keys (Uno does not realize group headers), so the first
					// item of the group stands in for the group (see GetGroupHeaderStandInIndex).
					int groupHeaderStandInIndex = foundGroup ? GetGroupHeaderStandInIndex(groupItemIndex) : -1;
					ScrollIntoView(groupHeaderStandInIndex >= 0 ? spItems[groupHeaderStandInIndex] : spItem, alignment);
#endif
					UpdateLayout(); // need to flush layout to get the container into view

					// let's get the position relative to the root
					// this is how we communicated the location of the source itemcontainer

					if (foundGroup)
					{
#if !HAS_UNO
						// TODO Uno: Uno does not realize group header containers (no HeaderFromIndexImpl).
						spContainer = HeaderFromIndexImpl(groupItemIndex);
#else
						// TODO Uno specific: The container of the group's first item stands in for the group header container.
						if (groupHeaderStandInIndex >= 0)
						{
							spContainer = ContainerFromIndex(groupHeaderStandInIndex);
						}
#endif
					}
					else
					{
						// fallback to expecting just a regular item
						bool found = false;
						int index = 0;

						// Get the index of the corresponding item
						index = spItems.IndexOf(spItem);
						found = index >= 0;

						if (found)
						{
							spContainer = ContainerFromIndex(index);
						}
					}

					if (spContainer is not null)
					{
						FrameworkElement? spContainerLVI;

						spContainerLVI = spContainer as FrameworkElement;

						if (spContainerLVI is not null)
						{
							GeneralTransform spTransform;
							float amountToScroll = 0;
							double width = 0;
							double height = 0;
							double viewportWidth = 0;
							double viewportHeight = 0;
							Point destinationContainerLocation = default;
							Rect destinationContainerNewLocation = default;
							bool shouldScrollHorizontally = true;
							bool shouldScrollVertically = true;
							bool readLocationFromISZL = true;
							double scrollableAmount = 0;
							SemanticZoomLocation? spSezoLocationConcrete;

							// current destination location
							spTransform = spContainerLVI.TransformToVisual(this);
							destinationContainerLocation = spTransform.TransformPoint(destinationContainerLocation);

							// If we are following jumplist behavior, we may want the item to be bottom aligned:
							//   (a) if we are in a JumpList scenario
							//   (b) and we are the ZoomedOut view
							if (isJumpListEnabled && (!isZoomedInView))
							{
								destinationContainerNewLocation.X = destinationContainerLocation.X;
								if (spSemanticLocation.GetIsBottomAlignment())
								{
									double lvwHeight = 0.0;
									double containerHeight = 0.0;

									lvwHeight = ActualHeight;
									containerHeight = spContainerLVI.ActualHeight;
									destinationContainerNewLocation.Y = (float)(lvwHeight - containerHeight);
								}
								else
								{
									destinationContainerNewLocation.Y = 0;
								}
								readLocationFromISZL = false;
							}

							if (readLocationFromISZL)
							{
								// the location where we really want this container to live
								destinationContainerNewLocation = spSemanticLocation.Bounds;
							}

							// need to take care of both horizontal and vertical based on the modes of our ScrollViewer
							scrollableAmount = m_tpScrollViewer.ScrollableHeight;
							shouldScrollVertically = scrollableAmount > 0;
							scrollableAmount = m_tpScrollViewer.ScrollableWidth;
							shouldScrollHorizontally = scrollableAmount > 0;

							viewportWidth = m_tpScrollViewer.ComputePixelViewportWidth(null, false);
							viewportHeight = m_tpScrollViewer.ComputePixelViewportHeight(null, false);

							width = spContainerLVI.ActualWidth;
							height = spContainerLVI.ActualHeight;

							while (shouldScrollHorizontally || shouldScrollVertically)
							{
								double originalOffset = 0.0f;
								// offset we wish to be at:
								amountToScroll = (float)(shouldScrollHorizontally ? destinationContainerNewLocation.X - destinationContainerLocation.X : destinationContainerNewLocation.Y - destinationContainerLocation.Y);

								// we should not scroll further then the edge of our viewport
								// the remainer will be done using a rendertransform on the view by the sezo

								// limit to the left: a container can be placed flush against the left of the viewport
								amountToScroll = (float)Math.Max(amountToScroll, (shouldScrollHorizontally ? -1 * destinationContainerLocation.X : -1 * destinationContainerLocation.Y));

								// limit to the right: a container can be placed against the right of the viewport,taking into account its width or height so it is fully visible.
								amountToScroll = (float)Math.Min(amountToScroll,
																	(shouldScrollHorizontally ?
																	viewportWidth - destinationContainerLocation.X - width :
																	viewportHeight - destinationContainerLocation.Y - height));
								if (shouldScrollHorizontally)
								{
#if !HAS_UNO
									// TODO Uno: ScrollViewer has no GetPixelHorizontalOffset; its offsets are already in pixels.
									originalOffset = m_tpScrollViewer.GetPixelHorizontalOffset();
#else
									originalOffset = m_tpScrollViewer.HorizontalOffset;
#endif
								}
								else
								{
#if !HAS_UNO
									// TODO Uno: ScrollViewer has no GetPixelVerticalOffset; its offsets are already in pixels.
									originalOffset = m_tpScrollViewer.GetPixelVerticalOffset();
#else
									originalOffset = m_tpScrollViewer.VerticalOffset;
#endif
								}

								// Note that ScrollByPixelDelta uses the 2nd argument for non-logical scrolling scenarios (say, with StackPanels), while
								// it uses the 3d argument for logical scrolling scenarios.
								// Both the 2nd and 3rd arguments need to be expressed in pixels.
#if !HAS_UNO
								// TODO Uno: ScrollViewer has no ScrollByPixelDelta.
								m_tpScrollViewer.ScrollByPixelDelta(
									shouldScrollHorizontally,
									originalOffset - amountToScroll,
									-1 * amountToScroll,
									false /*isDManipInput*/);
#else
								// TODO Uno specific: Uno's ScrollViewer never scrolls logically, so the 2nd argument (the new pixel offset) applies.
								if (shouldScrollHorizontally)
								{
									m_tpScrollViewer.ScrollToHorizontalOffset(originalOffset - amountToScroll);
								}
								else
								{
									m_tpScrollViewer.ScrollToVerticalOffset(originalOffset - amountToScroll);
								}
#endif

								// setup for next iteration
								if (shouldScrollHorizontally)
								{
									shouldScrollHorizontally = false;
								}
								else
								{
									shouldScrollVertically = false;
								}
							}   // end of the while loop that handles both horizontal and vertical scrolling

							spSezoLocationConcrete = spSemanticLocation;
							if (spSezoLocationConcrete is not null)
							{
								// communicate where the destination container actually ended up
								// this allows the SeZo to apply extra transforms
								UpdateLayout(); // need to flush layout to get the container in the right position
								spTransform = spContainerLVI.TransformToVisual(this);
								destinationContainerLocation.X = destinationContainerLocation.Y = 0;
								// point of the container will be relative to this listview
								destinationContainerLocation = spTransform.TransformPoint(destinationContainerLocation);
								destinationContainerNewLocation.X -= destinationContainerLocation.X;
								destinationContainerNewLocation.Y -= destinationContainerLocation.Y;
								destinationContainerNewLocation.Width = (float)width;
								destinationContainerNewLocation.Height = (float)height;
								// put the delta in the remainder field - this is the remainder that we were unable to scroll
								// we are currently in lockdown phase, so no new api is allowed.
								// ofcourse, we would like to make this public and put the remainder field in the IDL or
								// have some better mechanism to pass this value.
								spSezoLocationConcrete.Remainder = destinationContainerNewLocation;
							}
						}
					}
				}
			}
			else
			{
				m_deferredAlignment = (spSemanticLocation.GetIsBottomAlignment()
									   ? ScrollIntoViewAlignment.Default
									   : ScrollIntoViewAlignment.Leading);
				ScheduleDeferredScrollCommand((object? scrollToItem) =>
				{
					if (scrollToItem is not null && m_tpScrollViewer is not null)
					{
						Panel? spPanel;
						spPanel = ItemsPanelRoot;
						if (spPanel is not null)
						{
#if !HAS_UNO
							ScrollIntoView(scrollToItem, m_deferredAlignment);
#else
							// TODO Uno specific: Uno's ScrollIntoView ignores group keys, so the first item of the group stands in
							// for the group (see GetGroupHeaderStandInIndex).
							GetGroupItemIndex(scrollToItem, out var deferredGroupIndex, out var deferredFoundGroup);
							var deferredStandInIndex = deferredFoundGroup ? GetGroupHeaderStandInIndex(deferredGroupIndex) : -1;
							ScrollIntoView(deferredStandInIndex >= 0 ? Items[deferredStandInIndex] : scrollToItem, m_deferredAlignment);
#endif
						}
					}
				},
				spItem,
				DeferPoint.ItemsHostAvailable);
			}
		}
	}

	// When this ListViewBase is the active view and we're changing to the other
	// view, optionally provide the source and destination items.
	//
	// Two modes:
	//  1. user has tapped an item and this listview has decided to toggle a semantic zoom based on that
	//  2. user has used a DM gesture such as pinch or zoomout and SemanticZoom has decided to perform a semantic zoom
	//
	//  in the first case we can use the focused element
	//  in the second case we need to find out what the closest element is to the center point
	private void StartViewChangeFromImpl(
		SemanticZoomLocation pSource,
		SemanticZoomLocation pDestination)
	{
		object? spItem = null;
		bool isGrouping = false;
		int sourceIndex = -1;
		// the container that represents our source.
		DependencyObject? spContainer = null;

		try
		{
			if (pSource is not null)
			{
				spItem = pSource.Item;
				if (spItem is null)
				{
					Point zoomPoint = default;
					bool validZoomPoint = false;
					bool jumpListAlignmentBehavior = false;

					zoomPoint = pSource.ZoomPoint;

					validZoomPoint = zoomPoint.X != 0 || zoomPoint.Y != 0;

					// only use zoompoint if there was a gesture that got us to a zoompoint
					if (validZoomPoint)
					{
						// scenario 2: the user has zoomed with DM or used ctrl-mousewheel and that is why we are doing this viewchange
						Panel? spItemsHost;
#if !HAS_UNO
						IItemLookupPanel? spItemsHostAsItemLookupPanel;
#else
						// TODO Uno specific: StackPanel is the only Uno panel that implements the IItemLookupPanel lookup (GetClosestElementInfo).
						StackPanel? spItemsHostAsItemLookupPanel;
#endif
						spItemsHost = ItemsPanelRoot;
						if (spItemsHost is null)
						{
							// IFCCHECK(spItemsHost): fails the whole view change, as SemanticZoom::ChangeViews calls this through IFC.
							throw new InvalidOperationException();
						}
#if !HAS_UNO
						spItemsHostAsItemLookupPanel = spItemsHost as IItemLookupPanel;
#else
						spItemsHostAsItemLookupPanel = spItemsHost as StackPanel;
#endif

						Point zoomPointToFirstPanel = zoomPoint;
						GeneralTransform spTransformFromLVBtoPanel;

						spTransformFromLVBtoPanel = TransformToVisual(spItemsHost);
						zoomPointToFirstPanel = spTransformFromLVBtoPanel.TransformPoint(zoomPoint);

						if (spItemsHostAsItemLookupPanel is not null)
						{
							bool isViewGrouping = false;
							(int m_childIndex, bool m_childIsHeader) elementInfo = (-1, false);

							spItemsHostAsItemLookupPanel.GetClosestElementInfo(zoomPointToFirstPanel, out elementInfo);
							sourceIndex = elementInfo.m_childIndex;

							isViewGrouping = IsGrouping;
							if (elementInfo.m_childIsHeader)
							{
								MUX_ASSERT(isViewGrouping);

								// fallback to the group. The sourceindex still points to the view property
								// instead of an actual item.

								var spCollectionView = GetItems() as ICollectionView;
								if (spCollectionView is not null)
								{
									var spGroups = spCollectionView.CollectionGroups;
									if (spGroups is not null)
									{
										spItem = spGroups[sourceIndex];
									}
								}
							}

							if (isViewGrouping)
							{
#if !HAS_UNO
								// TODO Uno: Uno does not generate GroupItems (nor their nested ItemsControls) for grouped data; its panels lay out
								// the flattened items like the modern panels do, so only the modern panel branch below applies.
								if (spItemsHost is not IModernCollectionBasePanel)
								{
									// so we now have an index that points to a group. That is not what we need, we want
									// to figure out which item was zoomed at.
									// we will have to look at this group, find the itemscontrol over there, find the panel
									// and then get a better index.
									// NOTE: this will change as we get a different grouping panel
									GroupItem? spGroupItem = null;

									spContainer = HeaderFromIndexImpl(sourceIndex);
									if (spContainer is not null)
									{
										spGroupItem = spContainer as GroupItem;
									}

									if (spGroupItem is not null)
									{
										ItemsControl? spItemsControl;
										(int m_childIndex, bool m_childIsHeader) innerElementInfo = (-1, false);
										spItemsControl = spGroupItem.GetTemplatedItemsControl();
										if (spItemsControl is not null)
										{
											spItemsHost = spItemsControl.ItemsPanelRoot;

											if (spItemsHost is not null)
											{
												// we found a panel. This panel might be arbitrarily positioned inside of our moco.
												// ZoomPoint is relative to the moco, it would be good to transform that point to
												// the panels coordinate space.
												Point zoomPointToNestedPanel = zoomPoint;

												spTransformFromLVBtoPanel = TransformToVisual(spItemsHost);
												zoomPointToNestedPanel = spTransformFromLVBtoPanel.TransformPoint(zoomPoint);

												// try to use the optimized IITemLookup version
												spItemsHostAsItemLookupPanel = spItemsHost as IItemLookupPanel;
												if (spItemsHostAsItemLookupPanel is not null)
												{
													spItemsHostAsItemLookupPanel.GetClosestElementInfo(zoomPointToNestedPanel, out innerElementInfo);
												}
												else
												{
													// fallback to a naive and slow (full iteration) implementation of all the
													// arranged children
													innerElementInfo.m_childIndex = PanelGetClosestIndexSlow(spItemsHost, zoomPointToNestedPanel);
												}

												// nice, now we have a sourceindex that belongs to another itemscontrol
												// what we need is an index into our original itemscollection.
												// Grouping does not support virtualization.
												ItemCollection? spInnerItems;
												bool found = false;
												spInnerItems = spItemsControl.Items;

												if (spInnerItems is not null)
												{
													uint innerItemsCount = 0;
													uint i = 0; // will keep either sourceindex or innersourceindex
													innerItemsCount = (uint)spInnerItems.Count;

													// correct the sourceindex to point to the view
													// we are mixing up our UINT and INT's unfortunately. The IItemLookupPanel uses INT's
													// but collections use UINT. To be honest, we cannot support an INT amount of children
													// so i'm not afraid here.
													if (innerElementInfo.m_childIndex >= 0 && innerElementInfo.m_childIndex < (int)innerItemsCount)
													{
														ItemCollection spItems = Items;

														// use inner information
														spItem = spInnerItems[innerElementInfo.m_childIndex];
														i = (uint)spItems.IndexOf(spItem);
														found = (int)i >= 0;
														// assign the actual sourceIndex as it is within the outer collection
														sourceIndex = (int)i;
														// clear out the container since we should try and find a new container
														spContainer = null;
													}
													else
													{
														// fallback to the group. The sourceindex still points to the view property
														// instead of an actual item.
														var spView = ItemContainerGenerator.View;

														if (spView is not null)
														{
															spItem = spView[sourceIndex];
														}
													}
												}
											}
										}
									}
								}
								else
#endif
								{
									if (elementInfo.m_childIsHeader)
									{
#if !HAS_UNO
										// TODO Uno: Uno does not realize group header containers (no HeaderFromIndexImpl).
										spContainer = HeaderFromIndexImpl(sourceIndex);
#endif
									}
									else
									{
										spContainer = ContainerFromIndex(sourceIndex);
									}
								}
							}
						}
						else
						{
							// fallback to a naieve and slow (full iteration) implementation of all the
							// arranged children
							sourceIndex = PanelGetClosestIndexSlow(spItemsHost, zoomPoint);
#if HAS_UNO
							// TODO Uno specific: The children of Uno's virtualizing panels are the realized containers, in no particular
							// order, so map the closest child to the index of its item.
							if (sourceIndex >= 0 && spItemsHost.Children[sourceIndex] is { } closestChild)
							{
								var closestChildItemIndex = IndexFromContainer(closestChild);
								if (closestChildItemIndex >= 0)
								{
									sourceIndex = closestChildItemIndex;
								}
							}
#endif
						}
					}
					else
					{
						bool isZoomedInView = false;

						// Let's check if we are in a jump list situation
						SemanticZoom? spSemanticZoomOwner = SemanticZoomOwner;
						if (spSemanticZoomOwner is not null)
						{
							jumpListAlignmentBehavior = true;

							// SemanticZoom checks other conditions than the apiset such as type of ZI/ZO views,
							// popup in template, etc
							isZoomedInView = IsZoomedInView;
							if (!isZoomedInView)
							{
								// We are the Zoomed Out View
								if (spSemanticZoomOwner.GetIsCancellingJumpList())
								{
									// Cancel: don't set a destination item
									return; // goto Cleanup
								}
							}
						}

						if (jumpListAlignmentBehavior && isZoomedInView)
						{
							// We are the ZoomedInView
							uint startIndex = 0;
							bool bottomAlignment = false;
							if (m_tpSZRequestingItem is not null)
							{
								// If a group has requested the change, let's take it as reference
								int groupIndex = -1;
								DependencyObject? spDO;
								spDO = m_tpSZRequestingItem as DependencyObject;
#if !HAS_UNO
								// TODO Uno: Uno has no group header mapping (IndexFromHeaderImpl).
								groupIndex = IndexFromHeaderImpl(spDO, false /*excludeHiddenEmptyGroups*/);
#else
								// TODO Uno specific: Find the index of the requesting header's group from the header's content.
								groupIndex = IndexFromHeaderStandIn(spDO);
#endif
								if (groupIndex >= 0)
								{
									startIndex = (uint)groupIndex;
								}
								bottomAlignment = true;
							}
							FindFirstItem(startIndex, out sourceIndex, out spItem);
							if (pDestination is not null)
							{
								SemanticZoomLocation spDestination = pDestination;
								spDestination.SetIsBottomAlignment(bottomAlignment);
							}
						}
						else
						{
							// scenario 1: the user has selected an item and that is why we are doing this viewchange

							// this is only valid if we are in the zoomedout view (which will never have grouping)
							sourceIndex = (GetFocusedIndex() >= 0) ? GetFocusedIndex() : GetLastFocusedIndex();
						}
					}


					// some of the specialized codepaths have advised on an spitem already.
					if (spItem is null)
					{
						ItemCollection spItems;
						uint itemsCount = 0;

						spItems = Items;
						itemsCount = (uint)spItems.Count;

						// the lastFocusedIndex is an INT, not UINT, so -1 does not come into play
						// which is why we make absolutely sure this is a valid index we are going to.
						if (sourceIndex >= 0 && sourceIndex < (int)itemsCount)
						{
							spItem = spItems[sourceIndex];
						}
					}

					// hopefully we found an item somehow. Fill the szl with it.
					if (spItem is not null)
					{
						// Set the focused item as the SourceItem
						pSource.Item = spItem;
					}

					// set the destination bounding box
					// if we had an item, this is the items container. if we are a group, this
					// is the groups container
					{
						GeneralTransform spTransform;

						// some of the specialized codepaths(grouping) have advised on a container already
						if (spContainer is null)
						{
							spContainer = ContainerFromIndex(sourceIndex);
						}


						// container surely can be null, because we're not guaranteed to get back an item
						// that was in view.
						// if the container is null, there is not much we can do.
						// If we are doing jumpList behavior then dont adjust co-ordinate systems.
						if (spContainer is not null && !jumpListAlignmentBehavior)
						{
							FrameworkElement spContainerFE;
							Point relativeToThis = default;
							Rect boundingBox = default;
							double dActualWidth = 0.0;
							double dActualHeight = 0.0;

							spContainerFE = (FrameworkElement)spContainer;

							dActualWidth = spContainerFE.ActualWidth;
							dActualHeight = spContainerFE.ActualHeight;

							spTransform = spContainerFE.TransformToVisual(this);
							relativeToThis = spTransform.TransformPoint(relativeToThis);

							boundingBox.Width = (float)dActualWidth;
							boundingBox.Height = (float)dActualHeight;
							boundingBox.X = relativeToThis.X;
							boundingBox.Y = relativeToThis.Y;
							pSource.Bounds = boundingBox;
						}
						else
						{
							Rect boundingBox = default;
							boundingBox.X = zoomPoint.X;
							boundingBox.Y = zoomPoint.Y;
							pSource.Bounds = boundingBox;
						}
					}
				}
			}

			// If our ItemsSource is grouped, automatically provide a destination of the
			// group's name (so that if the next level's items are just the names, then
			// we won't need to write any code to handle the mapping)
			isGrouping = CanSemanticZoomGroup;
			if (isGrouping)
			{
				object? spDestination;

				// Create a SemanticZoomLocation if we don't have one yet
				if (pDestination is not null)
				{
					// If there's no DestinationItem currently set, then will use its group
					// name (or the first item in the group if heading the other direction)
					spDestination = pDestination.Item;
					if (spDestination is null && spItem is not null)
					{
						bool isZoomedInView = false;

						// If we're changing from the ZoomedInView to the ZoomedOutView then we
						// need to look up a group from an item, but otherwise we'll just
						// get the first item in the group
						isZoomedInView = IsZoomedInView;
						if (isZoomedInView)
						{
							if (sourceIndex >= 0)
							{
								ICollectionViewGroup? spDestinationGroup;

								// in the normal case, spitem is set to an item, and we are going to find a group out of that now
								// however, in the case of an empty group, that is not true.
								// That codepath has already adviced on a group
								spDestinationGroup = spItem as ICollectionViewGroup;
								if (spDestinationGroup is null)
								{
									// have to dig a little bit deeper
									GetGroupFromItem((uint)sourceIndex, out spDestinationGroup);
								}

								// use the group to set the destination item
								if (spDestinationGroup is not null)
								{
									spDestination = spDestinationGroup;
								}
							}
						}
						else
						{
							// currently in zoomedoutview, going to zoomedinview

							// Get the first item in the group as the destination
							ICollectionViewGroup? spDestinationGroup;
							spDestinationGroup = spItem as ICollectionViewGroup;

							// if that did not succeed (empty group) or if we are using sticky headers, fallback to the group
							if (spDestination is null && spDestinationGroup is not null)
							{
								spDestination = spDestinationGroup.Group;
							}
						}


						// If we've found the corresponding destination item
						if (spDestination is not null)
						{
							// Set the group key as the DestinationItem
							pDestination.Item = spDestination;
						}
					}
				}
			}
		}
		finally
		{
			// Cleanup:
			m_tpSZRequestingItem = null;
		}
	}

	// Determines whether or not a SemanticZoom associated with this ListViewBase has
	// grouped data as its ZoomedInView.
	private bool CanSemanticZoomGroup
	{
		get
		{
			bool pCanGroup = false;
			bool isZoomedInView = false;

			isZoomedInView = IsZoomedInView;
			if (isZoomedInView)
			{
				// If we are the ZoomedInView, then we just need to check if we support
				// grouping
				pCanGroup = IsGrouping;
			}
			else
			{
				// Otherwise, get the ZoomedInView and see if it supports grouping
				SemanticZoom? spSemanticZoomOwner;
				ISemanticZoomInformation? spJumpContent;
				ItemsControl? spItems;

				spSemanticZoomOwner = SemanticZoomOwner;
				spJumpContent = spSemanticZoomOwner?.ZoomedInView;
				if (spJumpContent is not null)
				{
					spItems = spJumpContent as ItemsControl;
					if (spItems is not null)
					{
						pCanGroup = spItems.IsGrouping;
					}
				}
			}

			return pCanGroup;
		}
	}

	// When this ListViewBase is the inactive view and we're changing to it,
	// optionally provide the source and destination items.
	private void StartViewChangeToImpl(
		SemanticZoomLocation source,
		SemanticZoomLocation destination) =>
		m_disableScrollingPlaceholders = true;

	// Complete the change to the other view when this ListViewBase was
	// the active view.
	private void CompleteViewChangeFromImpl(
		SemanticZoomLocation source,
		SemanticZoomLocation destination)
	{
	}

	// Complete the change to make this ListViewBase the active view.
	private void CompleteViewChangeToImpl(
		SemanticZoomLocation source,
		SemanticZoomLocation destination)
	{
		object? spItem;
		bool hasFocus = false;
		SemanticZoom? spSemanticZoomOwner;
		bool shouldTakeFocus = true;

		try
		{
			spSemanticZoomOwner = SemanticZoomOwner;
			if (spSemanticZoomOwner is not null)
			{
				shouldTakeFocus = spSemanticZoomOwner.HasFocus();
			}

			// We only want to focus the destination item (or any item in the destination view) if and
			// only if the semantic zoom has focus at this time.
			if (shouldTakeFocus)
			{
				spItem = destination.Item;
				if (spItem is not null)
				{
					ItemCollection spItems;

					bool found = false;
					int index = 0;

					// Get the index of the corresponding item
					spItems = Items;
					index = spItems.IndexOf(spItem);
					found = index >= 0;

					if (found)
					{
						SetFocusedItem(index,
										   /*shouldScrollIntoView*/ false,
										   /*forceFocus*/ true,
										   m_semanticZoomCompletedFocusState,
										   /*animateIfBringIntoView*/ false);
					}
					else
					{
						bool isGrouping = false;

						isGrouping = IsGrouping;
						if (isGrouping)
						{
							bool foundGroup = false;
							uint groupIndex = 0;

							GetGroupItemIndex(spItem, out groupIndex, out foundGroup);
							if (foundGroup)
							{
								// Our destination is a group.
								int groupCount = 0;
								int delta = 0;
								int firstSelectableElementIndex = -1;

								GetGroupCount(out groupCount);
								while (((int)groupIndex + delta) < groupCount && !found)
								{
									FindFirstSelectableItemInGroup((uint)((int)groupIndex + delta), true /* from beginning*/,
																   -1/* start index */, out firstSelectableElementIndex, out found);
									delta++;
								}

								if (!found)
								{
									// Search the previous groups
									delta = -1;
									while (((int)groupIndex + delta) >= 0 && !found)
									{
										FindFirstSelectableItemInGroup((uint)((int)groupIndex + delta), true /* from beginning*/,
																	   -1/* start index */, out firstSelectableElementIndex, out found);
										delta--;
									}
								}

								if (found)
								{
									SetFocusedItem(firstSelectableElementIndex,
													   /*shouldScrollIntoView*/ false,
													   /*forceFocus*/ true,
													   m_semanticZoomCompletedFocusState,
													   /*animateIfBringIntoView*/ false);
								}
							}
						}
					}
				}

				hasFocus = HasFocus();
				if (!hasFocus)
				{
					SetFocusedItem(GetLastFocusedIndex(),
									   /*shouldScrollIntoView*/ true,
									   /*forceFocus*/ true,
									   m_semanticZoomCompletedFocusState,
									   /*animateIfBringIntoView*/ false);

					hasFocus = HasFocus();
					if (!hasFocus)
					{
						// If still we could not focus something that makes sense, focus the  destination view itself
						// for the sake of not leaving the focus on the source view.
						hasFocus = Focus(m_semanticZoomCompletedFocusState);
					}
				}
			}
		}
		finally
		{
			// Cleanup:
			m_disableScrollingPlaceholders = false;
		}
	}

	// Find the first non emptyGoup of the underlying collection
	private void FindFirstItem(
		uint targetGroupIndex,
		out int pItemIndex,
		out object? ppItem)
	{
		pItemIndex = -1;
		ppItem = null;

		var spCollectionView = GetItems() as ICollectionView;
		if (spCollectionView is not null)
		{
			var spGroups = spCollectionView.CollectionGroups;
			if (spGroups is not null)
			{
				uint itemIndex = 0;
				uint size = 0;
				size = (uint)spGroups.Count;
				for (uint groupIndex = 0; groupIndex < size; ++groupIndex)
				{
					object? spCurrent;
					ICollectionViewGroup spCurrentGroup;
					uint groupSize = 0;

					spCurrent = spGroups[(int)groupIndex];
					spCurrentGroup = (ICollectionViewGroup)spCurrent;
					var spCurrentGroupItemsAsV = spCurrentGroup.GroupItems;
					groupSize = (uint)spCurrentGroupItemsAsV.Count;

					if (groupSize > 0)
					{
						if (groupIndex >= targetGroupIndex)
						{
							// We stop at the first non empty group after (including) targetGroupIndex
							ppItem = spCurrentGroupItemsAsV[0];
							pItemIndex = (int)itemIndex;
							break;
						}
						else
						{
							itemIndex += groupSize;
						}
					}
				}
			}
		}
	}

#if HAS_UNO
	// TODO Uno specific: Uno equivalents of helpers that WinUI's ItemsControl, its panels and its group header mapping
	// provide, and which master does not have.

	// MUX Reference ItemsControl_Partial.cpp (ItemsControl::GetGroupItemIndex), tag winui3/release/2.7.2, commit 1b5b1a0cc
	// Helper to find out GroupItemIndex from GroupItem
	// Uno panels have no ItemContainerGenerator view, so only the modern panel branch (the collection view groups) applies.
	private void GetGroupItemIndex(
		object? groupItem,
		out uint pGroupItemIndex,
		out bool pFound)
	{
		IObservableVector<object>? spView = null;
		bool isGrouping = false;

		pFound = false;
		pGroupItemIndex = 0;

		// If groupItem is nullptr, return found= false
		if (groupItem is null)
		{
			return;
		}

		isGrouping = IsGrouping;
		if (isGrouping)
		{
			// If we have a modern panel, there are no nested ItemsControls, so we can get our collection view directly
			var spCollectionView = GetItems() as ICollectionView;
			if (spCollectionView is not null)
			{
				spView = spCollectionView.CollectionGroups;
			}

			if (spView is not null)
			{
				// Go through all CollectionViewGroups, get Group from it and check whether it is given group or not
				uint numGroups = 0;
				numGroups = (uint)spView.Count;
				for (uint index = 0; index < numGroups; ++index)
				{
					var spGroup = spView[(int)index] as ICollectionViewGroup;
					var spGroupData = spGroup?.Group;

					bool areEqual = false;
					areEqual = Equals(spGroupData, groupItem);
					if (areEqual)
					{
						pFound = true;
						pGroupItemIndex = index;
						break;
					}
				}
			}
		}
	}

	// MUX Reference ItemsControl_Partial.cpp (ItemsControl::GetGroupFromItem), tag winui3/release/2.7.2, commit 1b5b1a0cc
	// Get the ICollectionViewGroup associated with an item.
	// Uno does not generate GroupItems, so the visual tree short cut does not apply and the groups are walked directly.
	private void GetGroupFromItem(
		uint itemIndex,
		out ICollectionViewGroup? ppGroup)
	{
		ppGroup = null;

		// If we can't find the group using the visual tree (i.e., it hasn't been
		// realized yet), or we need to get the item's index within the group,
		// we'll just walk each of the groups checking their count to
		// see where the given item index belongs.
		var collectionView = GetItems() as ICollectionView;
		var collectionGroups = collectionView?.CollectionGroups;
		if (collectionGroups is null)
		{
			return;
		}

		uint i = 0;
		uint size = 0;
		uint total = 0;

		// Walk through each of the groups to determine if it
		// contains the current item in which case we'll use it as
		// the destination
		size = (uint)collectionGroups.Count;

		for (i = 0; i < size; i++)
		{
			var currentGroup = (ICollectionViewGroup)collectionGroups[(int)i];
			uint groupSize = (uint)currentGroup.GroupItems.Count;

			total += groupSize;
			if (itemIndex < total)
			{
				ppGroup = currentGroup;
				break;
			}
		}
	}

	// MUX Reference panel.cpp (CPanel::PanelGetClosestIndexSlow), tag winui3/release/2.7.2, commit 1b5b1a0cc
	private static int PanelGetClosestIndexSlow(
		Panel panel,
		Point location)
	{
		float shortestDistance = float.MaxValue;
		uint index = uint.MaxValue;
		uint cKids = 0;
		int pReturnValue;

		// naive implementation that knows nothing about internals, but just looks at where a
		// child has been arranged. It will cost N.
		// it does not involve transforms.

		// the algorithm is simply to find the closest point on the bounding rect of the item
		// to the passed in point.
		// 1. see if there is a straight line on x-axis
		// 2. see if there is a straight line on y-axis
		// both: we can short-circuit the algorithm since we are within the item.
		//       (currently I do not care about multiple items taking up the same space).
		// single: that is the shortest distance
		// none  : find the closest edge and calculate the distance

		pReturnValue = -1;

		var pCollection = panel.Children;
		if (pCollection is not null)
		{
			// only do this if we have children
			cKids = (uint)pCollection.Count;

			for (uint i = 0; i < cKids; i++)
			{
				float x1 = 0.0f;
				float y1 = 0.0f;
				float x2 = 0.0f;
				float y2 = 0.0f;
				float distance = float.MaxValue;

				var pChild = pCollection[(int)i];

				x1 = pChild.ActualOffset.X;
				y1 = pChild.ActualOffset.Y;
				x2 = x1 + (float)pChild.ActualSize.X;
				y2 = y1 + (float)pChild.ActualSize.Y;

				// short circuit - point is located within boundaries
				if (x1 <= location.X && location.X <= x2 &&
					y1 <= location.Y && location.Y <= y2)
				{
					// we have found a great point
					distance = 0.0f;
				}
				else
				{
					// straight line up/down from point would intersect the x-axis of the bounds
					if (x1 <= location.X && location.X <= x2)
					{
						// so the shortest distance would be the distance in the y direction
						distance = Math.Abs((float)location.Y - y1);
						distance = Math.Min(Math.Abs((float)location.Y - y2), distance);
					}
					else if (y1 <= location.Y && location.Y <= y2)
					{
						// so the shortest distance would be the distance in the x direction
						distance = Math.Abs((float)location.X - x1);
						distance = Math.Min(Math.Abs((float)location.X - x2), distance);
					}
					else if ((Math.Abs((float)location.X - x1) < shortestDistance || Math.Abs((float)location.X - x2) < shortestDistance) &&
							  (Math.Abs((float)location.Y - y1) < shortestDistance || Math.Abs((float)location.Y - y2) < shortestDistance))
					{
						// need to find the point on the bounds that is closest and then
						// calculate the distance.

						// the if-condition above makes sure we only undertake this calculation if we have a chance of being smaller

						float a = Math.Min(Math.Abs((float)location.X - x1), Math.Abs((float)location.X - x2));
						float b = Math.Min(Math.Abs((float)location.Y - y1), Math.Abs((float)location.Y - y2));
						distance = MathF.Sqrt(a * a + b * b);
					}
				}

				// update
				if (distance < shortestDistance)
				{
					shortestDistance = distance;
					index = i;
					if (distance == 0.0f)
					{
						break;
					}
				}
			}
		}

		// set the returnvalue if we found something
		if (index <= cKids)
		{
			pReturnValue = (int)index;
		}

		return pReturnValue;
	}

	// Uno does not realize group header containers, so the first item of a group stands in for its header
	// (ScrollIntoView target and container). Returns the index of that item in Items, or -1 for an empty or invalid group.
	private int GetGroupHeaderStandInIndex(uint groupIndex)
	{
		GetGroupInformation(groupIndex, out var groupStartIndex, out var groupSize, out var isValid);
		return isValid && groupSize > 0 ? (int)groupStartIndex : -1;
	}

	// Uno has no group header mapping (IndexFromHeaderImpl), so the group index of a header is found from its content,
	// which is the group (or its ICollectionViewGroup).
	private int IndexFromHeaderStandIn(DependencyObject? header)
	{
		var content = (header as ContentControl)?.Content;
		if (content is ICollectionViewGroup collectionViewGroup)
		{
			content = collectionViewGroup.Group;
		}

		GetGroupItemIndex(content, out var groupIndex, out var found);
		return found ? (int)groupIndex : -1;
	}
#endif
}
