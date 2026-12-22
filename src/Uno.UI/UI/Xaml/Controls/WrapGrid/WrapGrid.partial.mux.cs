// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference WrapGrid_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Diagnostics;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.Foundation.Collections;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls;

partial class WrapGrid
{
	/// <summary>
	/// Initializes a new instance of the WrapGrid class.
	/// </summary>
	public WrapGrid()
	{
		m_preCacheLines = 3;
		m_bShouldComputeItemSize = true;

		m_itemSize.Width = double.NaN;
		m_itemSize.Height = double.NaN;
		m_startingSize.Width = 0.0;
		m_startingSize.Height = 0.0;
		m_justificationSize.Width = 0.0;
		m_justificationSize.Height = 0.0;
		m_newItemsStartPosition.X = 0.0;
		m_newItemsStartPosition.Y = 0.0;
		m_lastArrangeSize.Width = 0.0;
		m_lastArrangeSize.Height = 0.0;
	}

#if !HAS_UNO // TODO Uno: PERF_TUNE only, reads the number of cached lines from the Windows registry.
	//Allows number of cached columns for wrapgrid to be set in registry
	// Initialize() calls GetWrapGridCachedLinesCount and assigns the result to m_preCacheLines.
#endif

	// Set the HorizontalOffset to the passed value.
	private protected override void SetHorizontalOffsetCore(double offset)
	{
		if (m_bInMeasure)
		{
			return;
		}

		var orientation = GetPhysicalOrientation();
		var bHorizontal = (orientation == Orientation.Horizontal);
		var extentWidth = ExtentWidth;
		var viewportWidth = ViewportWidth;

		var scrollX = ValidateInputOffset(offset, m_ScrollData.m_MinOffset.X, bHorizontal ? DoubleUtil.MaxValue : extentWidth - viewportWidth);

		// If we are scrolling by item, then round the offset
		if (m_bItemBasedScrolling)
		{
			scrollX = DoubleUtil.Floor(scrollX);
		}

		if (!DoubleUtil.AreClose(scrollX, m_ScrollData.OffsetX))
		{
			var oldScrollX = m_ScrollData.OffsetX;

			m_ScrollData.OffsetX = scrollX;
			var bIsInDMZoom = IsInDirectManipulationZoom();
			if (bIsInDMZoom)
			{
				return;
			}

			if (bHorizontal && !DoubleUtil.AreClose(DoubleUtil.Floor(scrollX), DoubleUtil.Floor(oldScrollX)))
			{
				// when scroll triggers layout it will trigger transitions. So disable transitions while scrolling.
				IsIgnoringTransitions = true;
				InvalidateMeasure();
			}
			else
			{
				SetAndVerifyScrollingData(m_ScrollData.m_viewport, m_ScrollData.m_extent, m_ScrollData.Offset);
				if (!m_bInManipulation)
				{
					IsIgnoringTransitions = true;
					if (DoubleUtil.GreaterThanOrClose(scrollX, extentWidth - viewportWidth))
					{
						InvalidateMeasure();
					}
					else
					{
						InvalidateArrange();
					}
				}
			}
		}
	}

	// Set the VerticalOffset to the passed value.
	private protected override void SetVerticalOffsetCore(double offset)
	{
		if (m_bInMeasure)
		{
			return;
		}

		var orientation = GetPhysicalOrientation();
		var bVertical = (orientation == Orientation.Vertical);
		var extentHeight = ExtentHeight;
		var viewportHeight = ViewportHeight;

		var scrollY = ValidateInputOffset(offset, m_ScrollData.m_MinOffset.Y, bVertical ? DoubleUtil.MaxValue : extentHeight - viewportHeight);

		// If we are scrolling by item, then round the offset
		if (m_bItemBasedScrolling)
		{
			scrollY = DoubleUtil.Floor(scrollY);
		}

		if (!DoubleUtil.AreClose(scrollY, m_ScrollData.OffsetY))
		{
			var oldScrollY = m_ScrollData.OffsetY;

			m_ScrollData.OffsetY = scrollY;
			var bIsInDMZoom = IsInDirectManipulationZoom();
			if (bIsInDMZoom)
			{
				return;
			}

			if (bVertical && !DoubleUtil.AreClose(DoubleUtil.Floor(scrollY), DoubleUtil.Floor(oldScrollY)))
			{
				// when scroll triggers layout it will trigger transitions. So disable transitions while scrolling.
				IsIgnoringTransitions = true;
				InvalidateMeasure();
			}
			else
			{
				SetAndVerifyScrollingData(m_ScrollData.m_viewport, m_ScrollData.m_extent, m_ScrollData.Offset);
				if (!m_bInManipulation)
				{
					IsIgnoringTransitions = true;
					if (DoubleUtil.GreaterThanOrClose(scrollY, extentHeight - viewportHeight))
					{
						InvalidateMeasure();
					}
					else
					{
						InvalidateArrange();
					}
				}
			}
		}
	}

#if !HAS_UNO // TODO Uno: PERF_TUNE only, Windows registry.
	//Allows number of cached columns for wrapgrid to be set in registry

	// Read WrapGridCachedLinesCount registry
	// GetWrapGridCachedLinesCount reads HKLM\XAML_ROOT_KEY\WrapGridCachedLinesCount, defaulting to m_preCacheLines.
#endif

	// Handle the custom property changed event and call the OnPropertyChanged2
	// methods.
	private static void OnLayoutPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
	{
		if (sender is WrapGrid owner)
		{
			// Update the layout when any of the layout properties change
			owner.m_bShouldComputeItemSize = true;
			owner.InvalidateMeasure();
		}
	}

	private static void OnOrientationPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
		(sender as WrapGrid)?.ResetScrolling();

	// Measures the items of a WrapGrid in anticipation of arranging them during the
	// ArrangeOverride pass.
	/// <inheritdoc />
	protected override Size MeasureOverride(Size availableSize)
	{
		// TODO Uno: TraceVirtualizationMeasureBegin/End ETW events are not ported.

		OrientedSize itemSize = default;
		OrientedSize totalSize = default;
		OrientedSize requiredSize = default;

		// MeasureCHildren, this will measure only required children. It uses UIVirtualization
		var returnValue = MeasureChildren(availableSize);

		// Compute Children Alignments
		ComputeHorizontalAndVerticalAlignment(availableSize, out var startingSize, out var justificationSize);

		// If there is ChildrenAlignments, we need to add it in Measured size
		if (startingSize.Width > 0 ||
			startingSize.Height > 0 ||
			justificationSize.Width > 0 ||
			justificationSize.Height > 0)
		{
			// Make sure we don't use DoubleUtil::NaN in our calculations.
			MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Width));
			MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Height));

			var orientation = Orientation;
			itemSize.Orientation = orientation;
			itemSize.Width = m_itemSize.Width;
			itemSize.Height = m_itemSize.Height;

			requiredSize.Orientation = orientation;
			requiredSize.Width = availableSize.Width;
			requiredSize.Height = availableSize.Height;

			// Compute and return the total amount of size used
			totalSize.Orientation = itemSize.Orientation;
			totalSize.Direct =
				itemSize.Direct * m_itemsPerLine +
				justificationSize.Direct * (m_itemsPerLine + 1) +
				startingSize.Direct * 2.0;

			totalSize.Indirect =
				itemSize.Indirect * m_lineCount +
				justificationSize.Indirect * (m_lineCount + 1) +
				startingSize.Indirect * 2.0;

			// Makesure the size doesn't go out of availableSize boundry.
			// Normally when there is scroll, the above total size logic increases the
			// size on scroll direction
			if (totalSize.Indirect > requiredSize.Indirect)
			{
				totalSize.Indirect = requiredSize.Indirect;
			}

			if (totalSize.Direct > requiredSize.Direct)
			{
				totalSize.Direct = requiredSize.Direct;
			}

			returnValue = totalSize.AsUnorientedSize();
		}

		return returnValue;
	}

	// Calculate Virtualization variables
	// Here are the variables which gets updated m_iBeforeTrail, m_iAfterTrail, and m_iVisibleCount
	private void ComputeVirtualizationVariables(
		Size availableSize,
		double firstItemOffset,
		bool isHorizontal,
		bool isFirstTime,
		int maxNumOfItemsToGenerateInCurrentMeasureCycle,
		out int pRealizedLineCount,
		out int pLastViewPort,
		ref Size pVisibleItemsSize,
		out double pLogicalVisibleSpace)
	{
		var afterTrailLines = 0;
		var beforeTrailLines = 0;
		var defaultAfterTrail = m_preCacheLines + 1; // initially afterCache will have 1 extra line
		var defaultBeforeTrail = m_preCacheLines;
		var visibleLineInViewport = 0;
		int maxLineCountAllowed;

		// Make sure we don't use DoubleUtil::NaN in our calculations.
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Width));
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Height));

		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);

		// calculate line count
		m_lineCount = (int)Math.Ceiling((float)m_nItemsCount / (float)m_itemsPerLine);
		if (isHorizontal)
		{
			availableSize.Width = availableSize.Width / zoomFactor;
			if (DoubleUtil.IsInfinity(availableSize.Width))
			{
				availableSize.Width = m_lineCount * m_itemSize.Width;
			}
			if (m_itemSize.Width > 0)
			{
				visibleLineInViewport = (int)Math.Ceiling(availableSize.Width / m_itemSize.Width);
			}
		}
		else
		{
			availableSize.Height = availableSize.Height / zoomFactor;
			if (DoubleUtil.IsInfinity(availableSize.Height))
			{
				availableSize.Height = m_lineCount * m_itemSize.Height;
			}
			if (m_itemSize.Height > 0)
			{
				visibleLineInViewport = (int)Math.Ceiling(availableSize.Height / m_itemSize.Height);
			}
		}

		// initialize with 0
		m_iAfterTrail = 0;
		m_iBeforeTrail = 0;

		// calculate visible Lines
		ComputeVisibleLinesAndLastViewPort(
			availableSize,
			firstItemOffset,
			isHorizontal,
			visibleLineInViewport,
			out var visibleLines,
			ref pVisibleItemsSize,
			out pLastViewPort,
			out pLogicalVisibleSpace);

		if (visibleLineInViewport < visibleLines)
		{
			defaultAfterTrail -= 1;
		}

		pRealizedLineCount = visibleLines;

		if (m_lineCount > visibleLines && !isFirstTime)
		{
			maxLineCountAllowed = (int)Math.Ceiling((float)maxNumOfItemsToGenerateInCurrentMeasureCycle / (float)m_itemsPerLine);
			if (visibleLines + defaultAfterTrail + defaultBeforeTrail > maxLineCountAllowed)
			{
				visibleLines = maxLineCountAllowed - defaultAfterTrail - defaultBeforeTrail;
			}

			// Realized line count should be constant after first measure with cached items
			pRealizedLineCount = visibleLines + defaultAfterTrail + defaultBeforeTrail;

			// Assign default buffer to beforeTrailLines and afterTrailLines
			beforeTrailLines = defaultBeforeTrail;
			afterTrailLines = defaultAfterTrail;

			// Time to compute beforeTrail, AfterTrail, VisibleStart
			if (m_iVisibleStart == 0 || m_iVisibleStart < defaultBeforeTrail)
			{
				// Case 1: when first item is visible on viewport
				// Case 2: when Scrolled a little bit, I mean > 0 lines and < defaultBeforeTrail
				// In these cases beforeTrail lines will be less then it's actual buffer
				// AfterTrailLines will get remaining buffer of beforeTrail
				beforeTrailLines = m_iVisibleStart;
				afterTrailLines = Math.Min(defaultAfterTrail + defaultBeforeTrail, m_lineCount - visibleLines) - beforeTrailLines;
			}
			else if (m_iVisibleStart + visibleLines + afterTrailLines >= m_lineCount)
			{
				// Case 3: when last item is visible on viewport
				// Case 4: Scroll to almost end, when number of lines in afterTailLines < afterTrailCache
				// in both cases, afterTrail gets less than it's actual buffer
				afterTrailLines = m_lineCount - (m_iVisibleStart + visibleLines);
				beforeTrailLines = Math.Min(defaultAfterTrail + defaultBeforeTrail, m_lineCount - visibleLines) - afterTrailLines;
			}

			m_iAfterTrail = afterTrailLines * m_itemsPerLine;
			m_iBeforeTrail = beforeTrailLines * m_itemsPerLine;
		}
		ComputeVisibleCount(pRealizedLineCount);
		if (isHorizontal)
		{
			pVisibleItemsSize.Width *= zoomFactor;
		}
		else
		{
			pVisibleItemsSize.Height *= zoomFactor;
		}
	}

	// Measure children
	// This measure only required children, create only required container based on availableSize
	private Size MeasureChildren(
		// Measurement constraints, a control cannot return a size larger than the
		// constraint.
		Size availableSize)
	{
		ItemContainerGenerator? spGenerator = null;

		Size stackDesiredSize = default;
		var firstItemOffset = 0.0;       // Offset of the top of the first child relative to the top of the viewport.
		var lastViewport = -1;            // Last child index in the viewport.  -1 indicates we have not yet iterated through the last child.
		double logicalVisibleSpace = 0;
		int maxNumOfItemsToGenerateInCurrentMeasureCycle;

		var realizedLineCount = 0;

		try
		{
			m_bInMeasure = true;

			// All Gets
			var orientation = GetPhysicalOrientation();
			var isScrolling = IsScrolling;
			var spItemsControl = ItemsControl.GetItemsOwner(this);
			var isHorizontal = (orientation == Orientation.Horizontal);

			// If we have different available size in the direction of our orientation, we need to recalculate layout variables.
			if ((isHorizontal && !DoubleUtil.AreClose(availableSize.Height, m_LastSetAvailableSize.Height)) ||
				(!isHorizontal && !DoubleUtil.AreClose(availableSize.Width, m_LastSetAvailableSize.Width)))
			{
				// We just need to set this flag since we're already in a measure pass.
				m_bShouldComputeItemSize = true;
			}

			// Collect information from the ItemsControl, if there is one.
			if (spItemsControl is not null)
			{
				spGenerator = GetItemContainerGenerator(spItemsControl);

				if (spGenerator is not null)
				{
					var spItems = spGenerator.View;
					m_nItemsCount = spItems.Count;
				}
			}

			if (spItemsControl is null || spGenerator is null)
			{
				m_nItemsCount = 0;
			}

			int tick = CoreImports.LayoutManager_GetLayoutTickForTransition(this);

			// the tick was stored by itemscontrol while setting up this itemshost
			// it represents the layouttick in which all containers should be considered to have been 'loaded' on the screen
			m_isGeneratingNewContainers = tick == GetItemsHostValidatedTick();
			SetVirtualizationState(spItemsControl);
			ComputeLayoutSlotSize(availableSize, isHorizontal, isScrolling);

			if (availableSize.Height < m_LastSetAvailableSize.Height || availableSize.Width < m_LastSetAvailableSize.Width)
			{
				// Reset the _maxDesiredSize cache if available size reduces from last available size.
				Size empty = default;
				m_ScrollData.m_MaxDesiredSize = empty;
			}

			m_LastSetAvailableSize = availableSize;

			// Compute index of first item in the viewport
			m_iVisibleStart = ComputeIndexOfFirstVisibleItem(isHorizontal, out firstItemOffset);

			// If recycling clean up before generating children.
			if (m_bIsVirtualizing)
			{
				CleanupContainers(spItemsControl!, availableSize);
				if (InRecyclingMode())
				{
					debug_VerifyRealizedChildren();
				}
			}

#if WG_DEBUG
			Debug.WriteLine($"MeasureChildren m_iVisibleStart: {m_iVisibleStart}");
#endif

			// Restrict number of items being generated to the number of items generated in previous cycle if we are currently zooming.
			var bIsInDMZoom = IsInDirectManipulationZoom();
			maxNumOfItemsToGenerateInCurrentMeasureCycle = bIsInDMZoom ? m_iVisibleCount + m_iBeforeTrail : m_nItemsCount;

			m_iBeforeTrail = 0;
			m_iAfterTrail = 0;
			if (!m_bShouldComputeItemSize)
			{
				double availableLength = 0;

				availableLength = isHorizontal ? availableSize.Height : availableSize.Width;
				if (DoubleUtil.IsInfinity(availableLength))
				{
					var maxRowsOrCols = MaximumRowsOrColumns;

					// If items were removed so that we now have less items than m_itemsPerLine,
					// or if items were added and maxRowsOrCols was unset or m_nItemsCount was previously below maxRowsOrCols,
					// then recalculate m_itemsPerLine because it is invalid.
					if (m_nItemsCount < m_itemsPerLine ||
						(m_nItemsCount > m_itemsPerLine && (maxRowsOrCols <= 0 || m_itemsPerLine < maxRowsOrCols)))
					{
						Size childDesiredSizeIgnored = default;
						// Since m_bShouldComputeItemSize is false, we know we'll have a valid m_itemSize.
						// Pass -1 as childIndex so we a) use m_itemSize instead of childDesiredSize, and b) don't rewrite m_itemSize.
						// This method's signature should be revisited, possibly as part of Blue: 4768 - WrapGrid - handle item size changes.
						ComputeLayoutVariables(-1, availableSize, childDesiredSizeIgnored);
					}
				}

				// This will calculate Virtualization variables
				// for example, m_iBeforeTrail, m_iAfterTrail, m_iVisibleStart, m_iVisibleCount
				ComputeVirtualizationVariables(availableSize, firstItemOffset, isHorizontal, false, maxNumOfItemsToGenerateInCurrentMeasureCycle, out realizedLineCount, out lastViewport, ref stackDesiredSize, out logicalVisibleSpace);
			}

			// get the position of the first item from where the items will get realized
			var startIndex = VisibleStartItemIndex() - m_iBeforeTrail;
			IndexToGeneratorPositionForStart(spItemsControl, startIndex, out m_iFirstVisibleChildIndex, out var startPos);

			// Main loop: generate and measure all children (or all visible children if virtualizing).
			if (m_nItemsCount > 0)
			{
				var itemCount = 0;
				var visualOrderChanged = false;
				var childIndex = m_iFirstVisibleChildIndex;
				Size childDesiredSize = default;

				spGenerator!.StartAt(startPos, GeneratorDirection.Forward, true);
				m_iFirstVisibleChildIndex = m_iFirstVisibleChildIndex + m_iBeforeTrail;
				do
				{
					// Get next child.
					var spChildAsDO = spGenerator.GenerateNext(out var newlyRealized);

					if (spChildAsDO is not UIElement spUIChild)
					{
						MUX_ASSERT(!newlyRealized, "The generator realized a null value.");
						// We reached the end of the items (because of a group)
						break;
					}

					AddContainerFromGenerator(spItemsControl, childIndex++, spUIChild, newlyRealized, ref visualOrderChanged);
					childDesiredSize = MeasureChild(spUIChild, m_bShouldComputeItemSize ? m_LastSetChildLayoutSlotSize : m_itemSize);

					// First measure will calculate Layout variables
					// for example m_lineCount, m_itemSize, m_itemsPerLine
					// it requires only during firsrt measure
					if (m_bShouldComputeItemSize)
					{
						m_bShouldComputeItemSize = false;
						childDesiredSize = spUIChild.DesiredSize;
						ComputeLayoutVariables(startIndex, availableSize, childDesiredSize);
						ComputeVirtualizationVariables(availableSize, firstItemOffset, isHorizontal, true, maxNumOfItemsToGenerateInCurrentMeasureCycle, out realizedLineCount, out lastViewport, ref stackDesiredSize, out logicalVisibleSpace);
					}

					itemCount++;
					// Loop around and generate another item
				}
				while (itemCount < m_iVisibleCount + m_iBeforeTrail);

				spGenerator.Stop();
			}

			// Adjust the scroll offset, extent, etc.
			if (isScrolling)
			{
				// Compute the extent before we fill remaining space and modify the stack desired size
				var extent = ComputeLogicalExtent(stackDesiredSize, isHorizontal);

				// Compute Scrolling data such as extent, viewport, and offset.
				UpdateLogicalScrollData(ref stackDesiredSize, availableSize, logicalVisibleSpace,
					extent, lastViewport, isHorizontal);
			}

			//
			// Collect recycled containers
			//
			if (m_bIsVirtualizing && InRecyclingMode())
			{
				CollectRecycledContainers();
			}

			debug_AssertRealizedChildrenEqualVisualChildren();

			return stackDesiredSize;
		}
		finally
		{
			m_isGeneratingNewContainers = false;
			m_bInMeasure = false;
		}
	}

	// Arranges the items of a WrapGrid.
	/// <inheritdoc />
	protected override Size ArrangeOverride(Size finalSize)
	{
		Point arrangeOffset = default;

		m_lastArrangeSize = finalSize;

		ComputeHorizontalAndVerticalAlignment(finalSize, out var startingSize, out var justificationSize);

		var orientation = GetPhysicalOrientation();
		m_startingSize = startingSize.AsUnorientedSize();
		m_justificationSize = justificationSize.AsUnorientedSize();
		var isHorizontal = (orientation == Orientation.Horizontal);
		arrangeOffset = ComputeScrollOffsetForArrange();

		//This methods arranges the required Children
		var returnValue = ArrangeChildren(finalSize, m_startingSize, m_justificationSize, isHorizontal, arrangeOffset);

		// This method arranges the extra visual children which are not part of realized children
		// It arrage them out of viweport so it is not visible
		ArrangeExtraContainers(isHorizontal);

		// Update the ClipRect
		SetupItemBoundsClip();

		if (!m_bShouldMeasureBuffers)
		{
			SetFillBuffersTimer();
		}

		if (m_bNotifyLayoutRefresh)
		{
			m_bNotifyLayoutRefresh = false;
			// TODO Uno: Missing Uno equivalent (IScrollOwner).
			// Original C++:
			// IFC_RETURN(m_ScrollData.get_ScrollOwner(&spOwner));
			// if (spOwner)
			// {
			//     IFC_RETURN(spOwner->NotifyLayoutRefreshed());
			// }
		}

		return returnValue;
	}

	// Provides the behavior for the Arrange pass of layout.  Classes
	// can override this method to define their own Arrange pass
	// behavior.
	private Size ArrangeChildren(
		// The computed size that is used to arrange the content.
		Size arrangeSize,
		// starting size in case of alignments
		Size startingSize,
		// JustificationSize in case of alignment=Stretch
		Size justificationSize,
		// is Horizontal Orientation
		bool isHorizontal,
		// arrange offset
		Point arrangeOffset)
	{
		Rect rcChild = new(0, 0, arrangeSize.Width, arrangeSize.Height);
		var previousChildSize = 0.0;
		Point startDeltaOfNewElements = default;
		Rect contentBounds = default;
		contentBounds.X = double.PositiveInfinity;
		contentBounds.Y = double.PositiveInfinity;

		try
		{
			arrangeOffset.X += startingSize.Width;
			arrangeOffset.Y += startingSize.Height;

			rcChild.X = arrangeOffset.X;
			rcChild.Y = arrangeOffset.Y;

			//
			// Arrange and Position Children.
			//
			var hasAccountedForEdge = false;
			var isIgnoring = IsIgnoringTransitions;

			if (!isIgnoring && m_bInManipulation)
			{
				// make sure not to setup transitions during DM
				IsIgnoringTransitions = true;
				isIgnoring = true;
			}

			var spRealizedChildren = GetRealizedChildren();
			var nCount = spRealizedChildren.Count;

#if WG_DEBUG
			Debug.WriteLine($"Arranger Children: m_iBTrail: {m_iBeforeTrail} m_iATrail: {m_iAfterTrail} m_iVisibleStart: {m_iVisibleStart} FVCI: {m_iFirstVisibleChildIndex} nCount: {nCount} m_iVisibleCount: {m_iVisibleCount}");
#endif

			// The area in which the items are arranged by subtracting Starting Size and TopLeft Justification size
			m_arrangedItemsRect.X = startingSize.Width + justificationSize.Width;
			m_arrangedItemsRect.Y = startingSize.Height + justificationSize.Height;

			if (!m_bShouldComputeItemSize &&
				!DoubleUtil.IsNaN(m_itemSize.Width) &&
				!DoubleUtil.IsNaN(m_itemSize.Height))
			{
				if (isHorizontal)
				{
					m_arrangedItemsRect.Height = m_itemSize.Height * m_itemsPerLine + (m_itemsPerLine - 1) * justificationSize.Height;
					m_arrangedItemsRect.Width = m_itemSize.Width * m_lineCount + (m_lineCount - 1) * justificationSize.Width;
				}
				else
				{
					m_arrangedItemsRect.Width = m_itemSize.Width * m_itemsPerLine + (m_itemsPerLine - 1) * justificationSize.Width;
					m_arrangedItemsRect.Height = m_itemSize.Height * m_lineCount + (m_lineCount - 1) * justificationSize.Height;
				}
			}
			else
			{
				MUX_ASSERT(nCount == 0, "If m_itemSize is not yet initialized, we expect RealizedChildren to be empty.");
			}

			var index = 0;
			for (var i = 0; i < nCount; ++i)
			{
				var isFocusChild = false;

				// When focus item is not part of VisibleItems, BeforeTrail or AfterTrail,
				// we need to arrage that item in separate Column
				if ((i == m_iFirstVisibleChildIndex - m_iBeforeTrail) ||
					(i == m_iVisibleCount + m_iFirstVisibleChildIndex))
				{
					index = 0;
				}

				// we are looping through the actual containers; the visual children of this panel.
				var spChild = spRealizedChildren[i];
				var childSize = GetDesiredSize(spChild);

				if (isHorizontal)
				{
					var height = childSize.Height;
					if (IsFirstItemInLine(index))
					{
						rcChild.Y = arrangeOffset.Y + justificationSize.Height;
						rcChild.X += previousChildSize + justificationSize.Width;
						previousChildSize = childSize.Width;
						rcChild.Height = height;
						rcChild.Width = previousChildSize;
					}
					else
					{
						rcChild.Y += height + justificationSize.Height;
						rcChild.Width = previousChildSize;
						rcChild.Height = height;
					}
				}
				else
				{
					var width = childSize.Width;
					if (IsFirstItemInLine(index))
					{
						rcChild.X = arrangeOffset.X + justificationSize.Width;
						rcChild.Y += previousChildSize + justificationSize.Height;
						previousChildSize = childSize.Height;
						rcChild.Width = width;
						rcChild.Height = previousChildSize;
					}
					else
					{
						rcChild.X += width + justificationSize.Width;
						rcChild.Width = width;
						rcChild.Height = previousChildSize;
					}
				}

				// If not ignoring Trasition
				if (!isIgnoring)
				{
					var isLocationValid = spChild.GetIsLocationValid();
					if (!isLocationValid)
					{
						var wasInserted = GetIsContainerGeneratedForInsert(spChild);
						if (!wasInserted)
						{
							// this will be a load transition from the border of the screen
							if (!hasAccountedForEdge)
							{
								if (isHorizontal)
								{
									startDeltaOfNewElements.X = m_newItemsStartPosition.X - rcChild.X;
									startDeltaOfNewElements.Y = m_newItemsStartPosition.Y + startingSize.Height + justificationSize.Height;
								}
								else
								{
									startDeltaOfNewElements.X = m_newItemsStartPosition.X + startingSize.Width + justificationSize.Width;
									startDeltaOfNewElements.Y = m_newItemsStartPosition.Y - rcChild.Y;
								}
								hasAccountedForEdge = true;
							}
							CoreImports.UIElement_SetIsEntering(spChild, false);

							CoreImports.UIElement_SetCurrentTransitionLocation(
								spChild,
								(float)(rcChild.X + startDeltaOfNewElements.X),
								(float)(rcChild.Y + startDeltaOfNewElements.Y),
								(float)rcChild.Width,
								(float)rcChild.Height);
						}
						else
						{
							// we'll simply check if this element was place outside of the view, in which case we optimize by not starting a transition at all.
							var isOutsideWindowLocationBased = rcChild.X < (-1 * rcChild.Width) ||
								rcChild.Y < (-1 * rcChild.Height) ||
								rcChild.X > arrangeSize.Width ||
								rcChild.Y > arrangeSize.Height;

							// if we are arranging an element inside of the viewwindow, we wish it to potentially do a load transition
							// for that to happen we fake the entered state, by saying it just 'entered' the visual tree, even though virtualization
							// might have re-used an element that was already in the visual tree.
							//
							// if we are arranging outside of the viewwindow, we just want an immediate move, so set the enter to have occurred before this moment
							// and set the new location before the arrange comes in. When the arrange comes to this new location, no delta will be there so no
							// transition will have to be setup.
							CoreImports.UIElement_SetIsEntering(spChild, !isOutsideWindowLocationBased);

							// now that it has entered, the start location needs to be set. this corresponds to the currentOffset and the nextGenerationOffset in the
							// layouttransition storage. A load transition would then be calculated from this point, instead of its old location in the visual tree
							CoreImports.UIElement_SetCurrentTransitionLocation(spChild, (float)rcChild.X, (float)rcChild.Y, (float)rcChild.Width, (float)rcChild.Height);
						}
					}
				}

				index += 1;

				isFocusChild = (m_iFirstVisibleChildIndex - m_iBeforeTrail > i) ||
					(m_iVisibleCount + m_iFirstVisibleChildIndex - 1 < i);

				// If Manipulation is ON, we don't want the focus item to be visible, otherwise we end up seeing it while panning.
				// but since it is one of the realized item, we need to arrange it.
				// Drawing before trail items outside layout area
				// and same for after Trail items
				if (isFocusChild)
				{
					var focusChild = rcChild;
					previousChildSize = 0.0;

					// Arranging elements at the FLT_MAX could cause issues with
					// graphics stack. For e.g. anything greater than 1<<21 may cause
					// issues with D2D glyph computations. Hence we arrange the focus child at a
					// large offset but not at FLT_MAX.
					focusChild.Y = ExtraContainerArrangeOffset;
					focusChild.X = ExtraContainerArrangeOffset;
					spChild.Arrange(focusChild);
					index = 0;
				}
				else
				{
					spChild.Arrange(rcChild);
				}

#if !HAS_UNO // TODO Uno: contentBounds only feeds the VirtualizedCollectionUpdatedInfo ETW event.
				if (!isFocusChild && EventEnabledVirtualizedCollectionUpdatedInfo())
				{
					contentBounds.X = DoubleUtil.Min(rcChild.X, contentBounds.X);
					contentBounds.Y = DoubleUtil.Min(rcChild.Y, contentBounds.Y);
					contentBounds.Width = DoubleUtil.Max(rcChild.X + rcChild.Width - contentBounds.X, contentBounds.Width);
					contentBounds.Height = DoubleUtil.Max(rcChild.Y + rcChild.Height - contentBounds.Y, contentBounds.Height);
				}
#endif

				spChild.SetIsLocationValid(true);
			}

			// Save the NewItemStartPostionIndex
			if (isHorizontal)
			{
				// If first Item in line
				if (IsFirstItemInLine(index))
				{
					m_newItemsStartPosition.X = rcChild.X + rcChild.Width;
					m_newItemsStartPosition.Y = startingSize.Height + justificationSize.Height;
				}
				else
				{
					m_newItemsStartPosition.X = rcChild.X;
					m_newItemsStartPosition.Y = rcChild.Y + rcChild.Height;
				}
			}
			else
			{
				if (IsFirstItemInLine(index))
				{
					m_newItemsStartPosition.X = startingSize.Width + justificationSize.Width;
					m_newItemsStartPosition.Y = rcChild.Y + rcChild.Height;
				}
				else
				{
					m_newItemsStartPosition.X = rcChild.X + rcChild.Width;
					m_newItemsStartPosition.Y = rcChild.Y;
				}
			}

			// Snap point might have changed, which might require to raise an event.
			NotifySnapPointsChanges(spRealizedChildren, nCount);

			RaiseVirtualizedCollectionUpdatedEvent(contentBounds);

			return arrangeSize;
		}
		finally
		{
			// a scroll will trigger layout which will trigger transitions
			// that scroll has now been processed, so new transitions are allowed to be created
			IsIgnoringTransitions = false;
		}
	}

	// Sets up IsVirtualizing, VirtualizationMode
	//
	// IsVirtualizing is TRUE if turned on via the items control and if the panel has a viewport.
	// VSP has a viewport if it's either the scrolling panel or it was given MeasureData.
	private void SetVirtualizationState(ItemsControl? pItemsControl)
	{
		if (pItemsControl is not null)
		{
			pItemsControl.SetVirtualizationStateByPanel();

			m_VirtualizationMode = VirtualizationMode.Recycling;
			m_bIsVirtualizing = true;
		}
	}

	//Get Items per line
	private void ComputeLayoutVariables(
		int childIndex,
		Size availableSize,
		Size desiredSize)
	{
		OrientedSize maximumSize = default;
		var itemsPerLine = 0;
		OrientedSize itemSize = default;

		var orientation = Orientation;
		var itemWidth = ItemWidth;
		var itemHeight = ItemHeight;

		// Orient the maximum size
		maximumSize.Orientation = orientation;
		maximumSize.Width = availableSize.Width;
		maximumSize.Height = availableSize.Height;

		// Determine the default item size
		itemSize.Orientation = orientation;

		// if itemWidth is not specified, use desiredSize or stored size (m_itemSize) based on whether the first item in current
		// realized children is very first item in Data or not
		if (DoubleUtil.IsNaN(itemWidth))
		{
			itemWidth = childIndex == 0 ? desiredSize.Width : m_itemSize.Width;
		}
		itemSize.Width = itemWidth;

		if (DoubleUtil.IsNaN(itemHeight))
		{
			itemHeight = childIndex == 0 ? desiredSize.Height : m_itemSize.Height;
		}
		itemSize.Height = itemHeight;

		// The m_itemSize should get updated only for first item in Data
		if (childIndex == 0)
		{
			m_itemSize = itemSize.AsUnorientedSize();
		}

		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Width));
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Height));

		// Determine the number of items that will fit per line
		itemsPerLine = DoubleUtil.IsInfinity(maximumSize.Direct) ?
			m_nItemsCount :
			(int)(maximumSize.Direct / itemSize.Direct);
		itemsPerLine = Math.Max(1, itemsPerLine);
		var maxItemsPerLine = MaximumRowsOrColumns;
		if (maxItemsPerLine > 0)
		{
			itemsPerLine = Math.Min(itemsPerLine, maxItemsPerLine);
		}
		m_itemsPerLine = itemsPerLine;

#if WG_DEBUG
		Debug.WriteLine($"ComputeLayoutVariables itemsPerLine: {itemsPerLine} m_itemSize.Width: {m_itemSize.Width} m_itemSize.Height: {m_itemSize.Height}");
#endif
	}

	// Returns the Desired size of container
	// In case of FixedSizeItems, returns the calculated Fixed size
	private protected override Size GetDesiredSize(UIElement pChild)
	{
		Size pItemSize = default;

		if (DoubleUtil.IsNaN(m_itemSize.Width) || DoubleUtil.IsNaN(m_itemSize.Height))
		{
			pItemSize.Width = ItemWidth;
			pItemSize.Height = ItemHeight;
		}
		else
		{
			pItemSize.Width = m_itemSize.Width;
			pItemSize.Height = m_itemSize.Height;
		}

		return pItemSize;
	}

	// Computes the bounds used to layout the items.
	private void ComputeHorizontalAndVerticalAlignment(
		// The available size we have to layout the child items
		Size availableSize,
		// The calculated amount of space we'll reserve from the top/left corner for
		// alignment (this is really being used more like an OrientedPoint, but
		// there's no need to create a separate struct just for this)
		out OrientedSize pStartingSize,
		// The calculated amount of space we'll reserve between each item for
		// alignment if we're justifying the items
		out OrientedSize pJustificationSize)
	{
		pStartingSize = default;
		pJustificationSize = default;

		if (DoubleUtil.IsNaN(m_itemSize.Width) || DoubleUtil.IsNaN(m_itemSize.Height))
		{
			pStartingSize.Width = 0.0;
			pStartingSize.Height = 0.0;
			pJustificationSize.Width = 0.0;
			pJustificationSize.Height = 0.0;
		}
		else
		{
			OrientedSize maximumSize = default;

			var orientation = Orientation;
			var isHorizontal = (orientation == Orientation.Horizontal);

			// Orient the maximum size
			maximumSize.Orientation = orientation;
			maximumSize.Width = availableSize.Width;
			maximumSize.Height = availableSize.Height;

			pStartingSize.Orientation = orientation;
			pJustificationSize.Orientation = orientation;

			var verticalAlign = VerticalChildrenAlignment;
			var horizontalAlign = HorizontalChildrenAlignment;

			// Determine how to adjust the items for horizontal content alignment
			ComputeAlignmentOffsets(
				isHorizontal ? (int)verticalAlign : (int)horizontalAlign,
				maximumSize.Width,
				m_itemSize.Width * (isHorizontal ? m_itemsPerLine : m_lineCount),
				isHorizontal ? m_itemsPerLine : m_lineCount,
				out var startingOffset,
				out var justificationOffset);
			pStartingSize.Width = startingOffset;
			pJustificationSize.Width = justificationOffset;

			// Determine how to adjust the items for vertical content alignment
			ComputeAlignmentOffsets(
				isHorizontal ? (int)horizontalAlign : (int)verticalAlign,
				maximumSize.Height,
				m_itemSize.Height * (isHorizontal ? m_lineCount : m_itemsPerLine),
				isHorizontal ? m_lineCount : m_itemsPerLine,
				out startingOffset,
				out justificationOffset);
			pStartingSize.Height = startingOffset;
			pJustificationSize.Height = justificationOffset;
		}
	}

	// Computes the children alignment offsets.
	internal static void ComputeAlignmentOffsets(
		// The alignment we're computing offsets for (this is either a
		// HorizontalAlignment or VerticalAlignment value we've forced into a int)
		int alignment,
		// The available width (or height, depending on orientation)
		double availableSize,
		// The width (or height, depending on orientation) required to layout all of
		// the child items
		double requiredSize,
		// The total number of lines required to layout all of the child items
		int totalLines,
		// The calculated initial top/left offset for alignment
		out double pStartingOffset,
		// The calculated offset required between items for alignment
		out double pJustificationOffset)
	{
		// Ensure the HorizontalAlignment and VerticalAlignment enum values
		// correctly match up because we're making the assumption they do (when we
		// pass them in as the value of our alignment property).  This is a hack,
		// but the enum values never change and the static asserts will create a
		// build error if they do.  If this ever fails, just use some clipboard
		// inheritance to specialize both horizontal and vertical versions of this
		// method.
		MUX_ASSERT((int)HorizontalAlignment.Left == (int)VerticalAlignment.Top, "HorizontalAlignment.Left integral value does not equal VerticalAlignment.Top integral value!");
		MUX_ASSERT((int)HorizontalAlignment.Center == (int)VerticalAlignment.Center, "HorizontalAlignment.Center integral value does not equal VerticalAlignment.Center integral value!");
		MUX_ASSERT((int)HorizontalAlignment.Right == (int)VerticalAlignment.Bottom, "HorizontalAlignment.Right integral value does not equal VerticalAlignment.Bottom integral value!");
		MUX_ASSERT((int)HorizontalAlignment.Stretch == (int)VerticalAlignment.Stretch, "HorizontalAlignment.Stretch integral value does not equal VerticalAlignment.Stretch integral value!");

		pStartingOffset = 0.0;
		pJustificationOffset = 0.0;

		// There's nothing to align if we have infinite space.  Note that we default
		// to Top or Left alignment for infinite or otherwise unspecified values.
		if (DoubleUtil.IsInfinity(availableSize))
		{
			return;
		}
		else if (alignment == (int)VerticalAlignment.Center)
		{
			pStartingOffset = DoubleUtil.Max((availableSize - requiredSize) / 2.0, 0.0);
		}
		else if (alignment == (int)VerticalAlignment.Bottom) // or HorizontalAlignment_Right
		{
			pStartingOffset = DoubleUtil.Max(availableSize - requiredSize, 0.0);
		}
		else if (alignment == (int)VerticalAlignment.Stretch)
		{
			pJustificationOffset = DoubleUtil.Max((availableSize - requiredSize) / (double)(totalLines + 1), 0.0);
		}
	}

	bool IKeyboardNavigationPanel.SupportsKeyNavigationAction(KeyNavigationAction action) =>
		// Let the Selector handle Next/Previous.
		(action != KeyNavigationAction.Next) &&
		(action != KeyNavigationAction.Previous);

	// Starting from sourceIndex, returns the index in the given direction.
	//
	// actionValidForSourceIndex can be FALSE in following conditions:
	// If sourceIndex is 0 and Key is Up or Left
	// If sourceIndex is maxRow -1, maxCol -1 and Key is Right or Down
	// if Key is not Up, Down, Right or Left
	void IKeyboardNavigationPanel.GetTargetIndexFromNavigationAction(
		uint sourceIndex,
		ElementType sourceType,
		KeyNavigationAction action,
		bool allowWrap,
		uint itemIndexHintForHeaderNavigation,
		out uint computedTargetIndex,
		out ElementType computedTargetElementType,
		out bool actionValidForSourceIndex)
	{
		computedTargetIndex = 0;
		computedTargetElementType = default;
		actionValidForSourceIndex = false;

		var orientation = Orientation;

		if (m_nItemsCount > 0 && sourceIndex < m_nItemsCount && m_itemsPerLine > 0)
		{
			if (action == KeyNavigationAction.First)
			{
				computedTargetIndex = 0;
				actionValidForSourceIndex = true;
			}
			else if (action == KeyNavigationAction.Last)
			{
				computedTargetIndex = (uint)(m_nItemsCount - 1);
				actionValidForSourceIndex = true;
			}
			else
			{
				if (orientation == Orientation.Horizontal)
				{
					switch (action)
					{
						case KeyNavigationAction.Up:
							{
								action = KeyNavigationAction.Left;
								break;
							}

						case KeyNavigationAction.Down:
							{
								action = KeyNavigationAction.Right;
								break;
							}

						case KeyNavigationAction.Left:
							{
								action = KeyNavigationAction.Up;
								break;
							}

						case KeyNavigationAction.Right:
							{
								action = KeyNavigationAction.Down;
								break;
							}
					}
				}

				GetTargetIndexFromNavigationActionInVerticalOrientation(sourceIndex, action, allowWrap, out computedTargetIndex, out actionValidForSourceIndex);
			}
		}
	}

	// Private method used by GetTargetIndexFromNavigationAction
	// Returns index in direction assuming orientation is Vertical
	// In case of Horizontal Orientation, GetTargetIndexFromNavigationAction flips the direction and
	// calls this method
	private void GetTargetIndexFromNavigationActionInVerticalOrientation(
		uint sourceIndex,
		KeyNavigationAction action,
		bool allowWrap,
		out uint computedTargetIndex,
		out bool actionValidForSourceIndex)
	{
		computedTargetIndex = 0;
		actionValidForSourceIndex = false;

		if (action == KeyNavigationAction.Up)
		{
			if (sourceIndex > 0)
			{
				var isTopBoundary = (sourceIndex < (uint)m_itemsPerLine);
				if (!isTopBoundary || allowWrap)
				{
					computedTargetIndex = sourceIndex - 1;
					actionValidForSourceIndex = true;
				}
			}
		}
		else if (action == KeyNavigationAction.Down)
		{
			if (sourceIndex + 1 < m_nItemsCount)
			{
				// The C++ subtraction is unsigned, so it wraps when the last line is the only one.
				var isBottomBoundary = (sourceIndex >= unchecked((uint)(m_nItemsCount - m_itemsPerLine)));
				if (!isBottomBoundary || allowWrap)
				{
					computedTargetIndex = sourceIndex + 1;
					actionValidForSourceIndex = true;
				}
			}
		}
		else if (action == KeyNavigationAction.Left)
		{
			if (sourceIndex > 0 && sourceIndex >= (uint)m_itemsPerLine)
			{
				computedTargetIndex = sourceIndex - (uint)m_itemsPerLine;
				actionValidForSourceIndex = true;
			}
		}
		else if (action == KeyNavigationAction.Right)
		{
			if (sourceIndex + m_itemsPerLine < m_nItemsCount)
			{
				computedTargetIndex = sourceIndex + (uint)m_itemsPerLine;
				actionValidForSourceIndex = true;
			}
		}
	}

	// Logical Orientation override
	private protected override Orientation GetLogicalOrientation() => Orientation;

	// Physical Orientation override
	private protected override Orientation GetPhysicalOrientation()
	{
		var orientation = Orientation;
		if (orientation == Orientation.Vertical)
		{
			return Orientation.Horizontal;
		}
		else
		{
			return Orientation.Vertical;
		}
	}

	// Get the closest element information to the point.
	private protected override Primitives.ElementInfo GetClosestElementInfo(Point position)
	{
		var returnValue = base.GetClosestElementInfo(position);
		returnValue.m_childIndex = GetClosestOrInsertionIndex(position, false);

		return returnValue;
	}

	// Get the index where an item should be inserted if it were dropped at
	// the given position.  This will be used by live reordering.
	private protected override int GetInsertionIndex(Point position)
	{
		base.GetInsertionIndex(position);
		return GetClosestOrInsertionIndex(position, true);
	}

	// Gets a series of BOOLEAN values indicating whether a given index is
	// positioned on the leftmost, topmost, rightmost, or bottommost
	// edges of the layout.  This can be useful for both determining whether
	// to tilt items at the edges of rows or columns as well as providing
	// data for portal animations.
	private protected override void IsLayoutBoundary(
		int index,
		out bool isLeftBoundary,
		out bool isTopBoundary,
		out bool isRightBoundary,
		out bool isBottomBoundary)
	{
		base.IsLayoutBoundary(index, out isLeftBoundary, out isTopBoundary, out isRightBoundary, out isBottomBoundary);

		var orientation = GetPhysicalOrientation();
		var isHorizontal = (orientation == Orientation.Horizontal);

		if (m_itemsPerLine == 1)
		{
			// ComputeLayoutBoundary computation is same for VSP and WrapGrid when there is only 1 item per line
			VirtualizingStackPanel.ComputeLayoutBoundary(
				index,
				m_nItemsCount,
				isHorizontal,
				out isLeftBoundary,
				out isTopBoundary,
				out isRightBoundary,
				out isBottomBoundary);
		}
		else
		{
			if (isHorizontal)
			{
				isLeftBoundary = (index < m_itemsPerLine);
				isBottomBoundary = ((index + 1) % m_itemsPerLine == 0) || (index + 1 == m_nItemsCount);
				isTopBoundary = (index % m_itemsPerLine == 0);
				isRightBoundary = (index >= m_nItemsCount - m_itemsPerLine);
			}
			else
			{
				isLeftBoundary = (index % m_itemsPerLine == 0);
				isBottomBoundary = (index >= m_nItemsCount - m_itemsPerLine);
				isTopBoundary = (index < m_itemsPerLine);
				isRightBoundary = ((index + 1) % m_itemsPerLine == 0) || (index + 1 == m_nItemsCount);
			}
		}
	}

	// This method is used for getting closest as well as Insertion Index
	private int GetClosestOrInsertionIndex(
		Point position,
		bool isInsertionIndex)
	{
		Point arrangeOffset = default;
		var xIndex = 0; // Item Index Horizontally
		var yIndex = 0; // ItemIndex vertically
		var xItemsCount = 0; // itemsCount horizontally
		var yItemsCount = 0; // itemsCount vertically
		Point calculatedPosition = default; // calculated positon
		Size itemSize = default; // itemSize which include Justification wf::Size
		var visibleStartIndex = 0;
		var insertionOrClosestIndex = 0;

		// Make sure we don't use DoubleUtil::NaN in our calculations.
		if (DoubleUtil.IsNaN(m_itemSize.Width) || DoubleUtil.IsNaN(m_itemSize.Height))
		{
			return -1;
		}

		// Get Orientation
		var orientation = GetPhysicalOrientation();
		var isHorizontal = (orientation == Orientation.Horizontal);

		// Take in to account DM's offset.
		var offset = ComputePixelOffset(isHorizontal);
		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);

		// ComputePixelOffset multiples by the zoom factor as a last step. We don't want that, so undo it here.
		offset /= zoomFactor;

		if (isHorizontal)
		{
			position.X -= offset;
		}
		else
		{
			position.Y -= offset;
		}

		xItemsCount = isHorizontal ? m_lineCount : m_itemsPerLine; // itemsCount horizontally
		yItemsCount = isHorizontal ? m_itemsPerLine : m_lineCount; // itemsCount vertically

		// Calculate visibleStartIndex
		visibleStartIndex = Math.Max(-1, ComputeIndexOfFirstVisibleItem(isHorizontal, out var firstItemOffset) * m_itemsPerLine);

		// Calculate ArrangeOffset
		if (isHorizontal)
		{
			arrangeOffset.X = firstItemOffset * m_itemSize.Width;
		}
		else
		{
			arrangeOffset.Y = firstItemOffset * m_itemSize.Height;
		}

		// Calculate ItemIndex Horizontally
		// ItemSize will be JustificationWidth/2 + itemWidth + JustificationWidth/2
		itemSize.Width = m_itemSize.Width + m_justificationSize.Width;

		// Arrange Offset gets added to positon so Position gets shifted accordingly
		// Also StartingSize and JustificationWidth/2 is added to the Position
		calculatedPosition.X = position.X - m_startingSize.Width - m_justificationSize.Width / 2 + arrangeOffset.X;

		// If the original position is lessthen StartingSize or justificationSize the xIndex will remain 0
		if (position.X > m_startingSize.Width && position.X > m_justificationSize.Width)
		{
			xIndex = (int)DoubleUtil.Floor(calculatedPosition.X / itemSize.Width);
			// if xIndex is > MaxItems Horizontally, restrict it to xItemsCount -1
			// This happens in case of Left Alignment and there is extra space on the right.
			if (xIndex >= xItemsCount)
			{
				xIndex = xItemsCount - 1;
			}
		}

		// Calculate ItemIndex Vertically
		itemSize.Height = m_itemSize.Height + m_justificationSize.Height;
		calculatedPosition.Y = position.Y - m_startingSize.Height - m_justificationSize.Height / 2 + arrangeOffset.Y;
		if (position.Y > m_startingSize.Height && position.Y > m_justificationSize.Height)
		{
			yIndex = (int)DoubleUtil.Floor(calculatedPosition.Y / itemSize.Height);
			// if yIndex is > MaxItems Vertically, restrict it to yItemsCount -1
			// This happens in case of Top Alignment and there is extra space on the Bottom.
			if (yIndex >= yItemsCount)
			{
				yIndex = yItemsCount - 1;
			}
		}

		// In case of insertion Index, if the position is on the bottom half of the item
		// we select next Index as InsertionIndex
		if (isInsertionIndex)
		{
			// Horizontal Index increment needed only in case of Vertical Physical Orientation
			if (!isHorizontal &&
				calculatedPosition.X - xIndex * itemSize.Width > itemSize.Width / 2)
			{
				++xIndex;
			}

			if (isHorizontal &&
				calculatedPosition.Y - yIndex * itemSize.Height > itemSize.Height / 2)
			{
				++yIndex;
			}
		}

		if (isHorizontal)
		{
			// Calculate the Actual Index from Realized Children
			insertionOrClosestIndex = visibleStartIndex + xIndex * m_itemsPerLine + yIndex;
		}
		else
		{
			// Calculate the Actual Index from Realized Children
			insertionOrClosestIndex = visibleStartIndex + yIndex * m_itemsPerLine + xIndex;
		}

		// m_nItemsCount check is needed for the case where m_nItemsCount %  m_itemsPerLine > 0
		// (last Line contains < m_itemsPerLine)
		if (insertionOrClosestIndex >= m_nItemsCount)
		{
			insertionOrClosestIndex = isInsertionIndex ? m_nItemsCount : m_nItemsCount - 1;
		}

		return insertionOrClosestIndex;
	}

	// Scroll the given ItemIndex into the view
	// whem m_itemsPerLine > 1, to view the given Index into view, we need to find the line Index and scroll into that line
	internal override void ScrollIntoView(
		uint index,
		bool isGroupItemIndex,
		ScrollIntoViewAlignment alignment)
	{
		double lineIndex = 0;
		double groupIndex = index;

		if (!isGroupItemIndex)
		{
			groupIndex = GetIndexInGroupView(index);
		}

		// Get Orientation
		var orientation = GetPhysicalOrientation();
		var bHorizontal = (orientation == Orientation.Horizontal);

		// find lineIndex
		lineIndex = groupIndex / m_itemsPerLine;

		// if GroupIndex is equal to index, which means there is no grouping or groups are with 1 item only.
		// In this case we don't need fractional part
		// Fractional part is required only for grouping scenario when bringing group into view is still not enough
		// since some items may still outside viewport.
		if (DoubleUtil.AreClose(groupIndex, index))
		{
			lineIndex = DoubleUtil.Floor(groupIndex / m_itemsPerLine);
		}

		// TODO Uno: Missing Uno equivalent (IScrollOwner), so nothing can be scrolled yet.
		// Original C++:
		// if(!bHorizontal)
		// {
		//     switch (alignment)
		//     {
		//     case xaml_controls::ScrollIntoViewAlignment_Leading:
		//         {
		//             IFC(spOwner->ScrollToVerticalOffsetImpl(lineIndex));
		//             break;
		//         }
		//
		//     case xaml_controls::ScrollIntoViewAlignment_Default:
		//     default:
		//         {
		//             IFC(get_VerticalOffset(&verticalOffset));
		//             IFC(get_ViewportHeight(&viewportHeight));
		//             // If scrollIndex is above the Vertical offset, bring it into view
		//             if (verticalOffset - lineIndex > 0 || viewportHeight < 1)
		//             {
		//                 IFC(spOwner->ScrollToVerticalOffsetImpl(lineIndex));
		//             }
		//             // if ScrollIndex is below the viewport Size
		//             else if(verticalOffset + viewportHeight < lineIndex + 1)
		//             {
		//                 IFC(spOwner->ScrollToVerticalOffsetImpl(lineIndex - viewportHeight + 1));
		//             }
		//             break;
		//         }
		//     }
		// }
		// else
		// {
		//     switch (alignment)
		//     {
		//     case xaml_controls::ScrollIntoViewAlignment_Leading:
		//         {
		//             IFC(spOwner->ScrollToHorizontalOffsetImpl(lineIndex));
		//             break;
		//         }
		//
		//     case xaml_controls::ScrollIntoViewAlignment_Default:
		//     default:
		//         {
		//             // Scrolling into Virtualized Dimension
		//             IFC(get_HorizontalOffset(&horizontalOffset));
		//             IFC(get_ViewportWidth(&viewportWidth));
		//
		//             // If ScrollIndex is on the left side of current offset, bring it into view
		//             if (horizontalOffset - lineIndex > 0 || viewportWidth < 1)
		//             {
		//                 IFC(spOwner->ScrollToHorizontalOffsetImpl(lineIndex));
		//             }
		//             // if Item is not inside the current offset, then only bring it into the view
		//             else if(horizontalOffset + viewportWidth < lineIndex + 1)
		//             {
		//                 IFC(spOwner->ScrollToHorizontalOffsetImpl(lineIndex - viewportWidth + 1));
		//             }
		//             break;
		//         }
		//     }
		// }
	}

	// Computes the total dimension of all realized children
	// If the focusItem is not part of visibleItems, BeforeTrail or AfterTrail, the separate
	// column gets assigned for focusItem
	private protected override void ComputeTotalRealizedChildrenDimension(
		out float cumulatedChildDim,
		out int nlineCount)
	{
		var offsetItemCount = 0;
		var itemCount = 0;

		cumulatedChildDim = 0.0f;

		itemCount = m_iVisibleCount + m_iBeforeTrail;

		// when the last line has less items than m_itemsPerLine, cumulatedChildDim needs to be adjusted.
		offsetItemCount = itemCount % m_itemsPerLine;

		if (itemCount > 0 &&
			!DoubleUtil.IsNaN(m_itemSize.Width) &&
			!DoubleUtil.IsNaN(m_itemSize.Width))
		{
			var orientation = GetPhysicalOrientation();
			var itemSize = orientation == Orientation.Horizontal ? m_itemSize.Width : m_itemSize.Height;

			cumulatedChildDim = (float)(itemCount * itemSize);
			// if the last line has less items than m_itemsPerCount, add the dimension for those items in cumulatedChildDim
			if (offsetItemCount > 0)
			{
				cumulatedChildDim += (float)((m_itemsPerLine - offsetItemCount) * itemSize);
			}
		}

		// use ceil to get line count, when last line has less items, it should return correct nLineCount
		nlineCount = (int)Math.Ceiling((float)itemCount / (float)m_itemsPerLine);
		cumulatedChildDim = cumulatedChildDim / m_itemsPerLine;
	}

	private protected override void MeasureChildForItemsChanged(UIElement pChild)
	{
		// If we have atleast 1 item ever measured we dont need to measure again in this case.
		if (m_iVisibleCount > 0)
		{
			return;
		}

		MeasureChild(pChild, m_LastSetChildLayoutSlotSize);
	}

	// compute the visible item count
	private void ComputeVisibleCount(int realizedLineCount)
	{
		// Calculate VisibleCount
		m_iVisibleCount = realizedLineCount * m_itemsPerLine - m_iBeforeTrail;
		if (m_iVisibleStart * m_itemsPerLine + m_iVisibleCount > m_nItemsCount)
		{
			m_iVisibleCount = m_nItemsCount - m_iVisibleStart * m_itemsPerLine;
		}
	}

	private void ComputeLayoutSlotSize(
		Size availableSize,
		bool isHorizontal,
		bool isScrolling)
	{
		var layoutSlotSize = availableSize;

		//
		// Initialize child sizing and iterator data
		// Allow children as much size as they want along the stack,
		// limited by ItemWidth and ItemHeight if these are set.
		//
		var itemWidth = ItemWidth;
		var itemHeight = ItemHeight;

		if (DoubleUtil.IsNaN(itemWidth))
		{
			if (isHorizontal)
			{
				layoutSlotSize.Width = double.PositiveInfinity;
			}
			else if (isScrolling)
			{
				var canHorizontallyScroll = CanHorizontallyScroll;
				if (canHorizontallyScroll)
				{
					layoutSlotSize.Width = double.PositiveInfinity;
				}
			}
		}
		else
		{
			layoutSlotSize.Width = itemWidth;
		}

		if (DoubleUtil.IsNaN(itemHeight))
		{
			if (!isHorizontal)
			{
				layoutSlotSize.Height = double.PositiveInfinity;
			}
			else if (isScrolling)
			{
				var canVerticallyScroll = CanVerticallyScroll;
				if (canVerticallyScroll)
				{
					layoutSlotSize.Height = double.PositiveInfinity;
				}
			}
		}
		else
		{
			layoutSlotSize.Height = itemHeight;
		}

		m_LastSetChildLayoutSlotSize = layoutSlotSize;
	}

	// Called when the Items collection associated with the containing ItemsControl changes.
	/// <inheritdoc />
	protected override void OnItemsChanged(
		object sender,
		ItemsChangedEventArgs args)
	{
		base.OnItemsChanged(sender, args);

		var action = (CollectionChange)args.Action;

		switch (action)
		{
			case CollectionChange.Reset:
				m_bShouldComputeItemSize = true;
				break;
		}
	}

	// This method computes total number of visible columns/lines on screen as well as the LastViewPort on screen
	// It also calculates how many pixels the last item is getting cut from the screen
	private void ComputeVisibleLinesAndLastViewPort(
		Size availableSize,
		double firstItemOffset,
		bool isHorizontal,
		int visibleLines,
		out int pVisibleLines,
		ref Size pVisibleItemsSize,
		out int pLastViewPort,
		out double pLogicalVisibleSpace)
	{
		// Make sure we don't use DoubleUtil::NaN in our calculations.
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Width));
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Height));

		var isMoreItems = AreCurrentVisibleItemsAreMoreThanFirstMeasureVisibleItems(availableSize, firstItemOffset, isHorizontal, visibleLines);
		if (isMoreItems)
		{
			visibleLines += 1;
		}

		// If we are starting at an offset such that we will not have enough items to show in viewport
		// we need to adjust the offset and visible start to cover the viewport completely.
		// This is achieved by FillRemainingSpace in VSP.
		if (visibleLines + m_iVisibleStart > m_lineCount)
		{
			var numLinesViewPortCanShow = 0.0f;
			if (isHorizontal)
			{
				if (m_itemSize.Width > 0)
				{
					numLinesViewPortCanShow = (float)(availableSize.Width / m_itemSize.Width);
				}
				m_ScrollData.OffsetX = Math.Max(m_lineCount - numLinesViewPortCanShow, 0);
				firstItemOffset = DoubleUtil.Fractional(m_ScrollData.OffsetX);
			}
			else
			{
				if (m_itemSize.Height > 0)
				{
					numLinesViewPortCanShow = (float)(availableSize.Height / m_itemSize.Height);
				}
				m_ScrollData.OffsetY = Math.Max(m_lineCount - numLinesViewPortCanShow, 0);
				firstItemOffset = DoubleUtil.Fractional(m_ScrollData.OffsetY);
			}

			visibleLines = Math.Min((int)DoubleUtil.Ceil(numLinesViewPortCanShow), m_lineCount);
			// When empty, m_iVisibleStart is already -1. This just ensures that we don't accidentally clobber that value
			m_iVisibleStart = m_nItemsCount > 0 ? m_lineCount - visibleLines : -1;
		}

		pLastViewPort = m_iVisibleStart + visibleLines - 1;
		if (isHorizontal)
		{
			pLogicalVisibleSpace = availableSize.Width - ((1 - firstItemOffset) * m_itemSize.Width + (visibleLines - 1) * m_itemSize.Width);
		}
		else
		{
			pLogicalVisibleSpace = availableSize.Height - ((1 - firstItemOffset) * m_itemSize.Height + (visibleLines - 1) * m_itemSize.Height);
		}

		ComputeVisibleCount(visibleLines);

		if (isHorizontal)
		{
			pVisibleItemsSize.Width = m_itemSize.Width * visibleLines;
			MUX_ASSERT(m_iVisibleCount >= 0);
			pVisibleItemsSize.Height = m_itemSize.Height * (visibleLines == 1 ? m_iVisibleCount : m_itemsPerLine);
		}
		else
		{
			pVisibleItemsSize.Height = m_itemSize.Height * visibleLines;
			MUX_ASSERT(m_iVisibleCount >= 0);
			pVisibleItemsSize.Width = m_itemSize.Width * (visibleLines == 1 ? m_iVisibleCount : m_itemsPerLine);
		}
		pVisibleLines = visibleLines;
	}

	// Check whether the number of lines/columns in current visible space is more than first Measure
	// for example, if in first measure total columns visible on screen are 5 and after some scrolling,
	// total items visible on screen are 6
	private bool AreCurrentVisibleItemsAreMoreThanFirstMeasureVisibleItems(
		Size availableSize,
		double firstItemOffset,
		bool isHorizontal,
		int visibleLineInViewport)
	{
		// Make sure we don't use DoubleUtil::NaN in our calculations.
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Width));
		MUX_ASSERT(!DoubleUtil.IsNaN(m_itemSize.Height));

		var pIsMore = false;

		if (firstItemOffset > 0)
		{
			if (isHorizontal)
			{
				// if first Item has an Offset, update visible lines count
				var firstMeasureLastItemVisibleWidth = (uint)(availableSize.Width - (visibleLineInViewport - 1) * m_itemSize.Width);
				var firstItemVisibleWidth = (uint)((1 - firstItemOffset) * m_itemSize.Width);
				if (firstItemVisibleWidth < firstMeasureLastItemVisibleWidth)
				{
					pIsMore = true;
				}
			}
			else
			{
				var firstMeasureLastItemVisibleHeight = (uint)(availableSize.Height - (visibleLineInViewport - 1) * m_itemSize.Height);
				var firstItemVisibleHeight = (uint)((1 - firstItemOffset) * m_itemSize.Height);
				if (firstItemVisibleHeight < firstMeasureLastItemVisibleHeight)
				{
					pIsMore = true;
				}
			}
		}

		return pIsMore;
	}

	//------------------------------------------------------------------------
	//
	//  Synopsis:
	//      Calculates items per page based on the current viewport size.
	//
	//------------------------------------------------------------------------
	private protected override double GetItemsPerPage(ScrollViewer scrollViewer)
	{
		var pItemsPerPage = 0.0;
		double itemWidth;
		double itemHeight;

		// If we've calculated m_itemSize, we should use this.
		if (!DoubleUtil.IsNaN(m_itemSize.Width) &&
			!DoubleUtil.IsNaN(m_itemSize.Height))
		{
			itemWidth = m_itemSize.Width;
			itemHeight = m_itemSize.Height;
		}
		else
		{
			// Otherwise if the customer has specified ItemWidth and ItemHeight, use these.
			itemWidth = ItemWidth;
			itemHeight = ItemHeight;

			if (DoubleUtil.IsNaN(itemWidth) ||
				DoubleUtil.IsNaN(itemHeight))
			{
				return pItemsPerPage;
			}
		}

		if (itemWidth > 0 &&
			itemHeight > 0)
		{
			MUX_ASSERT(m_lastArrangeSize.Width >= 0.0);
			MUX_ASSERT(m_lastArrangeSize.Height >= 0.0);

			var rows = (int)DoubleUtil.Ceil(m_lastArrangeSize.Height / itemHeight);
			var cols = (int)DoubleUtil.Ceil(m_lastArrangeSize.Width / itemWidth);
			pItemsPerPage = rows * cols;
		}

		return pItemsPerPage;
	}
}
