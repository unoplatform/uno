// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference OrientedVirtualizingPanel_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using DirectUI;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.System;
using static Microsoft.UI.Xaml.Controls._Tracing;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class OrientedVirtualizingPanel
{
#if HAS_UNO
	// ScrollViewer_Partial.h
	private const double ScrollViewerLineDelta = 16.0;
#endif

	/// <summary>
	/// Provides base class initialization behavior for OrientedVirtualizingPanel-derived classes.
	/// </summary>
	public OrientedVirtualizingPanel()
	{
		m_VirtualizationMode = VirtualizationMode.Standard;
		m_iVisibleStart = -1;
		m_iVisibleCount = 0;
		m_nItemsCount = 0;
		m_iCacheStart = 0;
		m_iFirstVisibleChildIndex = -1;
		m_iBeforeTrail = 0;
		m_iAfterTrail = 0;
		m_dPrecacheWindowSize = 200;
		m_dPrecacheBeforeTrailSize = 0;
		m_dPrecacheAfterTrailSize = 0;
		m_bItemBasedScrolling = false;
		m_pTranslatedOffsetState = null;
		m_bIsVirtualizing = false;
		m_bInMeasure = false;
		m_itemsPerLine = 1;
		m_lineCount = 0;
		m_bInManipulation = false;
		m_bNotifyLayoutRefresh = false;
		m_bNotifyHorizontalSnapPointsChanges = false;
		m_bNotifyVerticalSnapPointsChanges = false;
		m_bNotifiedHorizontalSnapPointsChanges = false;
		m_bNotifiedVerticalSnapPointsChanges = false;
		m_bAreSnapPointsKeysHorizontal = false;
		m_lowerMarginSnapPointKey = 0.0f;
		m_upperMarginSnapPointKey = 0.0f;
		m_irregularSnapPointKeysOffset = 0.0f;
		m_regularSnapPointKey = 0.0f;
		m_fZoomFactor = 1;

		m_arrangedItemsRect.X = 0;
		m_arrangedItemsRect.Y = 0;
		m_arrangedItemsRect.Width = 0;
		m_arrangedItemsRect.Height = 0;
	}

#if HAS_UNO
	// TODO Uno: Original C++ destructor cleanup. Uno does not support cleanup via finalizers.
	// Both references are released by the GC.

	// Original destructor logic (not executed):
	// delete m_pTranslatedOffsetState;
	// m_pTranslatedOffsetState = NULL;
	// m_tpRealizedChildren.Clear();
#endif

	// TODO Uno: QueryInterfaceImpl only exposes IManipulationDataProvider, which does not exist in Uno.

	// Scroll content by one line to the top.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of what "line" means.
	/// <summary>
	/// Scrolls content upward by one logical unit.
	/// </summary>
	public void LineUp()
	{
		var pixelDelta = -ScrollViewerLineDelta;
		var offset = TranslateVerticalPixelDeltaToOffset(ref pixelDelta);
		SetVerticalOffset(offset);
	}

	// Scroll content by one line to the bottom.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of what "line" means.
	/// <summary>
	/// Scrolls content downward by one logical unit.
	/// </summary>
	public void LineDown()
	{
		var pixelDelta = ScrollViewerLineDelta;
		var offset = TranslateVerticalPixelDeltaToOffset(ref pixelDelta);
		SetVerticalOffset(offset);
	}

	// Scroll content by one line to the left.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of what "line" means.
	/// <summary>
	/// Scrolls content to the left by one logical unit.
	/// </summary>
	public void LineLeft()
	{
		var pixelDelta = -ScrollViewerLineDelta;
		var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
		SetHorizontalOffset(offset);
	}

	// Scroll content by one line to the right.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of what "line" means.
	/// <summary>
	/// Scrolls content to the right by one logical unit.
	/// </summary>
	public void LineRight()
	{
		var pixelDelta = ScrollViewerLineDelta;
		var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
		SetHorizontalOffset(offset);
	}

	// Scroll content by one page to the top.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of what "page" means.
	/// <summary>
	/// Scrolls content upward by one page.
	/// </summary>
	public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);

	// Scroll content by one page to the bottom.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of what "page" means.
	/// <summary>
	/// Scrolls content downward by one page.
	/// </summary>
	public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);

	// Scroll content by one page to the left.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of what "page" means.
	/// <summary>
	/// Scrolls content to the left by one page.
	/// </summary>
	public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth);

	// Scroll content by one page to the right.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of what "page" means.
	/// <summary>
	/// Scrolls content to the right by one page.
	/// </summary>
	public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth);

	// Scroll content by one mousewheel click to the top.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of the mouse wheel increment.
	/// <summary>
	/// Scrolls content upward in response to a mouse wheel click.
	/// </summary>
	public void MouseWheelUp() => MouseWheelUp(ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);

	// IScrollInfo::MouseWheelUp implementation which takes the mouse wheel delta into account.
	internal void MouseWheelUp(uint mouseWheelDelta)
	{
		var passToScrollOwner = ShouldPassWheelMessageToScrollOwner();

		if (passToScrollOwner)
		{
			PassWheelMessageToScrollOwner(ZoomDirection.ZoomDirection_In);
		}
		else
		{
			var size = DesiredSize;
			var orientation = GetPhysicalOrientation();
			if (orientation == Orientation.Vertical)
			{
				// TODO Uno: ScrollContentPresenter.Get*ScrollWheelDelta have to become internal.
				var pixelDelta = -ScrollContentPresenter.GetVerticalScrollWheelDelta(size, mouseWheelDelta);
				var offset = TranslateVerticalPixelDeltaToOffset(ref pixelDelta);
				SetVerticalOffset(offset);
			}
			else
			{
				var pixelDelta = -ScrollContentPresenter.GetHorizontalScrollWheelDelta(size, mouseWheelDelta);
				var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
				SetHorizontalOffset(offset);
			}
		}
	}

	// Scroll content by one mousewheel click to the bottom.
	// Subclasses can override this method and call SetVerticalOffset to change
	// the behavior of the mouse wheel increment.
	/// <summary>
	/// Scrolls content downward in response to a mouse wheel click.
	/// </summary>
	public void MouseWheelDown() => MouseWheelDown(ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);

	// IScrollInfo::MouseWheelDown implementation which takes the mouse wheel delta into account.
	internal void MouseWheelDown(uint mouseWheelDelta)
	{
		var passToScrollOwner = ShouldPassWheelMessageToScrollOwner();

		if (passToScrollOwner)
		{
			PassWheelMessageToScrollOwner(ZoomDirection.ZoomDirection_Out);
		}
		else
		{
			var size = DesiredSize;
			var orientation = GetPhysicalOrientation();
			if (orientation == Orientation.Vertical)
			{
				var pixelDelta = ScrollContentPresenter.GetVerticalScrollWheelDelta(size, mouseWheelDelta);
				var offset = TranslateVerticalPixelDeltaToOffset(ref pixelDelta);
				SetVerticalOffset(offset);
			}
			else
			{
				var pixelDelta = ScrollContentPresenter.GetHorizontalScrollWheelDelta(size, mouseWheelDelta);
				var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
				SetHorizontalOffset(offset);
			}
		}
	}

	// Scroll content by one mousewheel click to the left.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of the mouse wheel increment.
	/// <summary>
	/// Scrolls content to the left in response to a mouse wheel click.
	/// </summary>
	public void MouseWheelLeft() => MouseWheelLeft(ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);

	// IScrollInfo::MouseWheelLeft implementation which takes the mouse wheel delta into account.
	internal void MouseWheelLeft(uint mouseWheelDelta)
	{
		var size = DesiredSize;
		var pixelDelta = -ScrollContentPresenter.GetHorizontalScrollWheelDelta(size, mouseWheelDelta);
		var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
		SetHorizontalOffset(offset);
	}

	// Scroll content by one mousewheel click to the right.
	// Subclasses can override this method and call SetHorizontalOffset to change
	// the behavior of the mouse wheel increment.
	/// <summary>
	/// Scrolls content to the right in response to a mouse wheel click.
	/// </summary>
	public void MouseWheelRight() => MouseWheelRight(ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);

	// IScrollInfo::MouseWheelRight implementation which takes the mouse wheel delta into account.
	internal void MouseWheelRight(uint mouseWheelDelta)
	{
		var size = DesiredSize;
		var pixelDelta = ScrollContentPresenter.GetHorizontalScrollWheelDelta(size, mouseWheelDelta);
		var offset = TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
		SetHorizontalOffset(offset);
	}

	// Set the HorizontalOffset to the passed value.
	/// <summary>
	/// Sets the value of the HorizontalOffset property.
	/// </summary>
	/// <param name="offset">The value of the HorizontalOffset property.</param>
	public void SetHorizontalOffset(double offset) => SetHorizontalOffsetCore(offset);

	// Uno: WrapGrid overrides IScrollInfo::SetHorizontalOffset; this keeps the public method non-virtual.
	private protected virtual void SetHorizontalOffsetCore(double offset)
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
			m_IndexToEnsureInView = -1;
			m_ScrollData.OffsetX = scrollX;
			var bIsInDMZoom = IsInDirectManipulationZoom();
			if (!bIsInDMZoom)
			{
				InvalidateMeasure();
			}

			// in vsp, a scroll will trigger layout which will trigger transitions
			IsIgnoringTransitions = true;
		}
	}

	// Set the VerticalOffset to the passed value.
	/// <summary>
	/// Sets the value of the VerticalOffset property.
	/// </summary>
	/// <param name="offset">The value of the VerticalOffset property.</param>
	public void SetVerticalOffset(double offset) => SetVerticalOffsetCore(offset);

	// Uno: WrapGrid overrides IScrollInfo::SetVerticalOffset; this keeps the public method non-virtual.
	private protected virtual void SetVerticalOffsetCore(double offset)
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
			m_IndexToEnsureInView = -1;
			m_ScrollData.OffsetY = scrollY;
			var bIsInDMZoom = IsInDirectManipulationZoom();
			if (!bIsInDMZoom)
			{
				InvalidateMeasure();
			}

			// in vsp, a scroll will trigger layout which will trigger transitions
			IsIgnoringTransitions = true;
		}
	}

#if HAS_UNO
	// ScrollContentPresenter::ValidateInputOffset
	private protected static double ValidateInputOffset(double offset, double minOffset, double maxOffset)
	{
		if (double.IsNaN(offset))
		{
			throw new ArgumentException("Invalid scroll offset value", nameof(offset));
		}

		return Math.Max(minOffset, Math.Min(offset, maxOffset));
	}
#endif

	// OrientedVirtualizingPanel implementation of its public MakeVisible method.
	// Does not animate the move by default.
	/// <summary>
	/// Forces content to scroll until the coordinate space of a visual object is visible.
	/// </summary>
	/// <param name="visual">The element that should become visible.</param>
	/// <param name="rectangle">A rectangle representing in the visual's coordinate space to make visible.</param>
	/// <returns>A rectangle in the panel's space to make visible.</returns>
	public Rect MakeVisible(
		// The element that should become visible.
		UIElement visual,
		// A rectangle representing in the visual's coordinate space to
		// make visible.
		Rect rectangle) =>
		MakeVisible(
			visual,
			rectangle,
			false /*useAnimation*/,
			double.NaN /*horizontalAlignmentRatio*/,
			double.NaN /*verticalAlignmentRatio*/,
			0.0 /*offsetX*/,
			0.0 /*offsetY*/);

	// OrientedVirtualizingPanel implementation of IScrollInfo.MakeVisible
	// The goal is to change offsets to bring the child into view,
	// and return a rectangle in our space to make visible.
	// The rectangle we return is in the physical dimension the input target rect
	// transformed into our pace.
	// In the logical dimension, it is our immediate child's rect.
	private Rect MakeVisible(
		// The element that should become visible.
		UIElement visual,
		// A rectangle representing in the visual's coordinate space to
		// make visible.
		Rect rectangle,
		// When set to True, the DManip ZoomToRect method is invoked.
		bool useAnimation,
		double horizontalAlignmentRatio,
		double verticalAlignmentRatio,
		double offsetX,
		double offsetY)
	{
		// Implementation of IScrollInfo.MakeVisible not supported by OrientedVirtualizingPanel at this point.

		return RectUtil.CreateEmptyRect();
	}

	// OrientedVirtualizingPanel reacts to this property by changing its child measurement algorithm.
	// If scrolling in a dimension, infinite space is allowed the child; otherwise, available size is preserved.
	/// <summary>
	/// Gets or sets a value that indicates whether the content can be scrolled horizontally.
	/// </summary>
	public bool CanHorizontallyScroll
	{
		get => m_ScrollData.m_canHorizontallyScroll;
		set
		{
			if (m_ScrollData.m_canHorizontallyScroll != value)
			{
				m_ScrollData.m_canHorizontallyScroll = value;
				InvalidateMeasure();
			}
		}
	}

	// OrientedVirtualizingPanel reacts to this property by changing its child measurement algorithm.
	// If scrolling in a dimension, infinite space is allowed the child; otherwise, available size is preserved.
	/// <summary>
	/// Gets or sets a value that indicates whether the content can be scrolled vertically.
	/// </summary>
	public bool CanVerticallyScroll
	{
		get => m_ScrollData.m_canVerticallyScroll;
		set
		{
			if (m_ScrollData.m_canVerticallyScroll != value)
			{
				m_ScrollData.m_canVerticallyScroll = value;
				InvalidateMeasure();
			}
		}
	}

	// ExtentWidth contains the horizontal size of the scrolled content element
	/// <summary>
	/// Gets the horizontal size of the extent.
	/// </summary>
	public double ExtentWidth => m_ScrollData.m_extent.Width;

	// ExtentHeight contains the vertical size of the scrolled content element
	/// <summary>
	/// Gets the vertical size of the extent.
	/// </summary>
	public double ExtentHeight => m_ScrollData.m_extent.Height;

	// ViewportWidth contains the horizontal size of content's visible range
	/// <summary>
	/// Gets the horizontal size of the viewport.
	/// </summary>
	public double ViewportWidth => m_ScrollData.m_viewport.Width;

	// ViewportHeight contains the vertical size of content's visible range
	/// <summary>
	/// Gets the vertical size of the viewport.
	/// </summary>
	public double ViewportHeight => m_ScrollData.m_viewport.Height;

	// HorizontalOffset is the horizontal offset of the scrolled content
	/// <summary>
	/// Gets the horizontal offset of the scrolled content.
	/// </summary>
	public double HorizontalOffset => m_ScrollData.m_ComputedOffset.X;

	// VerticalOffset is the vertical offset of the scrolled content
	/// <summary>
	/// Gets the vertical offset of the scrolled content.
	/// </summary>
	public double VerticalOffset => m_ScrollData.m_ComputedOffset.Y;

	// MinHorizontalOffset is the minimal horizontal offset of the scrolled content
	internal double MinHorizontalOffset => m_ScrollData.m_MinOffset.X;

	// MinVerticalOffset is the minimal vertical offset of the scrolled content
	internal double MinVerticalOffset => m_ScrollData.m_MinOffset.Y;

	// ScrollOwner is the container that controls any scrollbars, headers, etc... that are dependant
	// on this IScrollInfo's properties.
	/// <summary>
	/// Gets or sets a ScrollViewer element that controls scrolling behavior.
	/// </summary>
	public object? ScrollOwner
	{
		// TODO Uno: IScrollOwner does not exist, so no value can be queried into an owner.
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spOwner));
		// IFC(spOwner.CopyTo(pValue));
		get => null;
		// TODO Uno: Missing Uno equivalent.
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spOldOwner));
		// IFC(ctl::do_query_interface(spNewOwner, value));
		// if (spOldOwner != spNewOwner)
		// {
		//     IFC(ResetScrolling());
		//     IFC(m_ScrollData.put_ScrollOwner(spNewOwner.Get()));
		// }
		set
		{
		}
	}

	// compute scroll offsets for Arrange
	// TODO: Need to move this method to WrapGrid since VSP is not using it and has specific WrapGrid calculation
	private protected Point ComputeScrollOffsetForArrange()
	{
		Point arrangeOffset = default;

		//ScrollVector currentTransform = {TranslateTransform.X, TranslateTransform.Y};
		m_ScrollData.m_ArrangedOffset = m_ScrollData.m_ComputedOffset;
		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);
		//
		// Compute scroll offset and seed it into rcChild.
		//
		if (IsScrolling)
		{
			var orientation = GetPhysicalOrientation();
			var isHorizontal = orientation == Orientation.Horizontal;

			var estimatedOffset = ComputeUnrealizedChildrenEstimatedDimension();

			if (isHorizontal)
			{
				arrangeOffset.X = estimatedOffset;
			}
			else
			{
				arrangeOffset.Y = estimatedOffset;
			}
		}

#if OVP_DEBUG
		Debug.WriteLine($"arrangeOffset.X - {arrangeOffset.X} arrangeOffset.Y - {arrangeOffset.Y} m_bInManipulation - {m_bInManipulation}");
#endif

		return arrangeOffset;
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
			case CollectionChange.ItemInserted:
				OnItemsAdd(args);
				break;

			case CollectionChange.ItemRemoved:
				OnItemsRemove(args);
				break;

			case CollectionChange.ItemChanged:
				OnItemsReplace(args);
				break;
		}

		if (IsScrolling)
		{
			// The items changed such that the maximum size may no longer be valid.
			// The next layout pass will update this value.
			Size empty = default;
			m_ScrollData.m_MaxDesiredSize = empty;
		}

		// This rect is being used to provide items bounds.
		// Clear it every time when collection get update.
		// Thus items bounds will be invalidated and incremental loading will start if more items needed.
		m_arrangedItemsRect.X = 0;
		m_arrangedItemsRect.Y = 0;
		m_arrangedItemsRect.Width = 0;
		m_arrangedItemsRect.Height = 0;
	}

	// Called when the UI collection of children is cleared by the base Panel class.
	/// <inheritdoc />
	protected override void OnClearChildren()
	{
		base.OnClearChildren();
		m_tpRealizedChildren = null;
		m_iVisibleStart = -1;
		m_iFirstVisibleChildIndex = -1;
		m_iBeforeTrail = m_iAfterTrail = m_iVisibleCount = 0;
	}

	// Gets the offset in pixels even for logical scrolling scenarios.
	// When bUseProvidedLogicalOffset Offset is True, the logical offset provided is used.
	private protected double ComputePixelOffset(
		bool isForHorizontalOrientation,
		bool bUseProvidedLogicalOffset,
		double logicalOffset)
	{
		double physicalOffset = 0.0;
		var fractionalItemOffset = 0.00;
		Size childDesiredSize = default;
		var firstVisibleChildIndex = m_iFirstVisibleChildIndex;
		var iBeforeTrail = m_iBeforeTrail;
		var logicalOffsetDifference = 0;
		double actualOffset = 0;
		MUX_ASSERT(!m_bItemBasedScrolling);

		// Dimension of unrealized children before realized ones:
		var estimatedOffset = ComputeUnrealizedChildrenEstimatedDimension();
		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);

		// Dimension of realized children scrolled off:
		if (isForHorizontalOrientation)
		{
			actualOffset = HorizontalOffset;
		}
		else
		{
			actualOffset = VerticalOffset;
		}

		if (bUseProvidedLogicalOffset)
		{
			logicalOffsetDifference = (int)logicalOffset - (int)actualOffset;
		}
		else
		{
			logicalOffset = actualOffset;
		}

		firstVisibleChildIndex += logicalOffsetDifference;
		iBeforeTrail += logicalOffsetDifference;

		var spRealizedChildren = GetRealizedChildren();

		fractionalItemOffset = DoubleUtil.Fractional(logicalOffset);

		var iRealizedChildIndex = firstVisibleChildIndex - m_itemsPerLine;
		if (fractionalItemOffset > 0 && firstVisibleChildIndex >= 0)
		{
			var realizedChildrenSize = spRealizedChildren.Count;
			if (firstVisibleChildIndex < realizedChildrenSize)
			{
				var spChild = spRealizedChildren[firstVisibleChildIndex];
				if (spChild is not null)
				{
					childDesiredSize = GetDesiredSize(spChild);
				}
				physicalOffset = fractionalItemOffset * (isForHorizontalOrientation ? childDesiredSize.Width : childDesiredSize.Height);
			}
		}

		if (iBeforeTrail > 0)
		{
			while (iRealizedChildIndex >= firstVisibleChildIndex - iBeforeTrail && iRealizedChildIndex >= 0)
			{
				var spChild = spRealizedChildren[iRealizedChildIndex];
				if (spChild is not null)
				{
					childDesiredSize = GetDesiredSize(spChild);
					physicalOffset += isForHorizontalOrientation ? childDesiredSize.Width : childDesiredSize.Height;
				}
				iRealizedChildIndex = iRealizedChildIndex - m_itemsPerLine;
			}
		}

		var offset = (double)estimatedOffset + physicalOffset;
		offset *= zoomFactor;

		return offset;
	}

	// Returns the extent in logical units in the stacking direction.
	private protected Size ComputeLogicalExtent(
		Size stackDesiredSize,
		bool isHorizontal)
	{
		var accumulateExtent = false;
		Size logicalExtent = default;

		// TODO Uno: Missing Uno equivalent (IScrollOwner).
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spScrollOwner));
		// if (spScrollOwner)
		// {
		//     IFC(spScrollOwner->IsInChildInvalidateMeasure(accumulateExtent));
		// }

		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);
		if (isHorizontal)
		{
			logicalExtent.Width = m_lineCount;
			logicalExtent.Height = accumulateExtent ? DoubleUtil.Max(stackDesiredSize.Height * zoomFactor, m_ScrollData.m_extent.Height) : stackDesiredSize.Height * zoomFactor;
		}
		else
		{
			logicalExtent.Width = accumulateExtent ? DoubleUtil.Max(stackDesiredSize.Width * zoomFactor, m_ScrollData.m_extent.Width) : stackDesiredSize.Width * zoomFactor;
			logicalExtent.Height = m_lineCount;
		}

		return logicalExtent;
	}

	// Called when we ran out of children before filling up the viewport.
	private protected void GeneratePreviousItems(
		ItemsControl? pItemsControlHint,
		ref double logicalVisibleSpace,
		ref Size stackDesiredSize,
		Size layoutSlotSize,
		bool isHorizontal,
		bool adjustPositions,
		int maxNumOfItemsToGenerateInCurrentMeasureCycle)
	{
		UIElement? spChild;
		Size childDesiredSize = default;
		MUX_ASSERT(IsScrolling, "Only the scrolling panel can fill remaining space");

		var childPixelOffset = 0.0;
		var childIndex = m_iFirstVisibleChildIndex;
		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

		if (childIndex >= 0 && childIndex < nCount)
		{
			spChild = spRealizedChildren[childIndex];

			// First visible child has already been measured. Desired size is valid
			childDesiredSize = GetDesiredSize(spChild);

			if (isHorizontal)
			{
				childPixelOffset = childDesiredSize.Width * DoubleUtil.Fractional(m_ScrollData.OffsetX);
				stackDesiredSize.Width += childPixelOffset;

				if (adjustPositions)
				{
					m_ScrollData.OffsetX = DoubleUtil.Floor(m_ScrollData.OffsetX);
					m_dPrecacheBeforeTrailSize = 0.0;
				}
			}
			else
			{
				childPixelOffset = childDesiredSize.Height * DoubleUtil.Fractional(m_ScrollData.OffsetY);
				stackDesiredSize.Height += childPixelOffset;

				if (adjustPositions)
				{
					m_ScrollData.OffsetY = DoubleUtil.Floor(m_ScrollData.OffsetY);
					m_dPrecacheBeforeTrailSize = 0.0;
				}
			}
		}

		var hasRemainingLogicalVisibleSpace = DoubleUtil.GreaterThan((float)logicalVisibleSpace, (float)childPixelOffset);

		logicalVisibleSpace -= childPixelOffset;

		while ((hasRemainingLogicalVisibleSpace || (!adjustPositions && m_iBeforeTrail == 0))
			&& (m_iVisibleCount + m_iBeforeTrail < maxNumOfItemsToGenerateInCurrentMeasureCycle))
		{
			var notPreviousChild = false;
			// for childIndex==0 isGenerated will be false
			var isGenerated = false;

			// Generate previous child for entire line
			for (var i = 0; i < m_itemsPerLine; ++i)
			{
				isGenerated = PreviousChildIsGenerated(pItemsControlHint, childIndex);
				if (!isGenerated)
				{
					spChild = GeneratePreviousChild(pItemsControlHint, childIndex, layoutSlotSize);
					if (spChild is null)
					{
						notPreviousChild = true;
						break;
					}
					childDesiredSize = GetDesiredSize(spChild);
				}
				else
				{
					spChild = spRealizedChildren[--childIndex];
					childDesiredSize = MeasureChild(spChild, layoutSlotSize);
				}
			}

			if (notPreviousChild)
			{
				break;
			}

			if (isHorizontal)
			{
				if (adjustPositions)
				{
					m_ScrollData.OffsetX = m_ScrollData.OffsetX - 1;
				}
			}
			else
			{
				if (adjustPositions)
				{
					m_ScrollData.OffsetY = m_ScrollData.OffsetY - 1;
				}
			}

			// Account for the child in the panel's desired size
			if (isHorizontal)
			{
				hasRemainingLogicalVisibleSpace = DoubleUtil.GreaterThan((float)logicalVisibleSpace, childDesiredSize.Width);
				logicalVisibleSpace -= childDesiredSize.Width;
				stackDesiredSize.Width += childDesiredSize.Width;
				if (DoubleUtil.LessThan(logicalVisibleSpace, 0.0))
				{
					stackDesiredSize.Width += logicalVisibleSpace;
				}
				stackDesiredSize.Height = DoubleUtil.Max(stackDesiredSize.Height, childDesiredSize.Height);
			}
			else
			{
				hasRemainingLogicalVisibleSpace = DoubleUtil.GreaterThan((float)logicalVisibleSpace, childDesiredSize.Height);
				logicalVisibleSpace -= childDesiredSize.Height;
				stackDesiredSize.Height += childDesiredSize.Height;
				if (DoubleUtil.LessThan(logicalVisibleSpace, 0.0))
				{
					stackDesiredSize.Height += logicalVisibleSpace;
				}
				stackDesiredSize.Width = DoubleUtil.Max(stackDesiredSize.Width, childDesiredSize.Width);
			}

			if (adjustPositions)
			{
				m_iVisibleCount += m_itemsPerLine;
			}
			else
			{
				m_dPrecacheBeforeTrailSize += isHorizontal ? childDesiredSize.Width : childDesiredSize.Height;
				m_iBeforeTrail += m_itemsPerLine;
			}
#if OVP_DEBUG
			Debug.WriteLine($"m_iBeforeTrail - {m_iBeforeTrail} m_iVisibleCount - {m_iVisibleCount}");
#endif
		}

		if (DoubleUtil.IsInfinity(logicalVisibleSpace))
		{
			logicalVisibleSpace = 0.0;
			hasRemainingLogicalVisibleSpace = false;
		}

		if (adjustPositions)
		{
			if (DoubleUtil.LessThan(logicalVisibleSpace, 0.0))
			{
				if (isHorizontal)
				{
					m_ScrollData.OffsetX = m_ScrollData.OffsetX + 1 - (childDesiredSize.Width + logicalVisibleSpace) / childDesiredSize.Width;
				}
				else
				{
					m_ScrollData.OffsetY = m_ScrollData.OffsetY + 1 - (childDesiredSize.Height + logicalVisibleSpace) / childDesiredSize.Height;
				}

				m_dPrecacheBeforeTrailSize = -logicalVisibleSpace;
				logicalVisibleSpace = 0.0;
				hasRemainingLogicalVisibleSpace = false;
			}

			m_iFirstVisibleChildIndex = childIndex;
			m_iVisibleStart = 0;

			if (nCount != 0)
			{
				if (IsItemsHost)
				{
					m_iVisibleStart = GetGeneratedIndex(m_iFirstVisibleChildIndex, pItemsControlHint);
					m_iVisibleStart = m_iVisibleStart / m_itemsPerLine;
				}
			}
		}
	}

	// Called when we ran out of children before filling up the viewport.
	private protected void FillRemainingSpace(
		ItemsControl? pItemsControlHint,
		ref double logicalVisibleSpace,
		ref Size stackDesiredSize,
		Size layoutSlotSize,
		bool isHorizontal,
		int maxNumOfItemsToGenerateInCurrentMeasureCycle) =>
		GeneratePreviousItems(pItemsControlHint, ref logicalVisibleSpace, ref stackDesiredSize, layoutSlotSize, isHorizontal, true, maxNumOfItemsToGenerateInCurrentMeasureCycle);

	// Updates ScrollData's offset, extent, and viewport in logical units.
	private protected void UpdateLogicalScrollData(
		ref Size stackDesiredSize,
		Size constraint,
		double logicalVisibleSpace,
		Size extent,
		int lastViewport,
		bool isHorizontal)
	{
		var viewport = constraint;
		var offset = m_ScrollData.Offset;

		// TODO Uno: TraceUpdateLogicalScrollDataBegin/End ETW events are not ported.

		var spRealizedChildren = GetRealizedChildren();

		MUX_ASSERT(IsScrolling, "this computes logical scroll data");

		// If we have not yet set the last child in the viewport, set it to the last child.
		if (lastViewport == -1)
		{
			lastViewport = m_lineCount - 1;
		}

		var logicalExtent = m_lineCount;
		double logicalViewport = lastViewport - m_iVisibleStart;

		var nCount = spRealizedChildren.Count;

		if (isHorizontal)
		{
			if (m_bItemBasedScrolling)
			{
				offset.X = m_iVisibleStart;
			}

			var childWidth = 0.0;
			if (m_iFirstVisibleChildIndex >= 0 && m_iFirstVisibleChildIndex < nCount)
			{
				var spFirstVisibleChild = spRealizedChildren[m_iFirstVisibleChildIndex];
				var desiredSize = GetDesiredSize(spFirstVisibleChild);
				childWidth = desiredSize.Width;
			}

			var logicalDelta = m_bItemBasedScrolling ?
				DoubleUtil.GreaterThanOrClose(logicalVisibleSpace, 0.0) ? 1 : 0
				: (childWidth != 0 ? (childWidth + logicalVisibleSpace) / childWidth : 0.0) - DoubleUtil.Fractional(offset.X);

			viewport.Width = DoubleUtil.Max(logicalViewport + logicalDelta, 0);

			// In case last item is visible because we scroll all the way to the right and scrolling is on
			// we want desired size not to be smaller than constraint to avoid another relayout
			if (logicalExtent > viewport.Width && !DoubleUtil.IsPositiveInfinity(constraint.Width))
			{
				stackDesiredSize.Width = constraint.Width;
			}
		}
		else
		{
			if (m_bItemBasedScrolling)
			{
				offset.Y = m_iVisibleStart;
			}

			var childHeight = 0.0;
			if (m_iFirstVisibleChildIndex >= 0 && m_iFirstVisibleChildIndex < nCount)
			{
				var spFirstVisibleChild = spRealizedChildren[m_iFirstVisibleChildIndex];
				var desiredSize = GetDesiredSize(spFirstVisibleChild);
				childHeight = desiredSize.Height;
			}

			var logicalDelta = m_bItemBasedScrolling ?
				DoubleUtil.GreaterThanOrClose(logicalVisibleSpace, 0.0) ? 1 : 0
				: (childHeight != 0 ? (childHeight + logicalVisibleSpace) / childHeight : 0.0) - DoubleUtil.Fractional(offset.Y);

			viewport.Height = DoubleUtil.Max(logicalViewport + logicalDelta, 0);

			// In case last item is visible because we scroll all the way to the bottom and scrolling is on
			// we want desired size not to be smaller than constraint to avoid another relayout
			if (logicalExtent > viewport.Height && !DoubleUtil.IsPositiveInfinity(constraint.Height))
			{
				stackDesiredSize.Height = constraint.Height;
			}
		}

		// Coerce the viewport offset.
		offset.X = Math.Max(0.0, Math.Min(offset.X, extent.Width - viewport.Width));
		offset.Y = Math.Max(0.0, Math.Min(offset.Y, extent.Height - viewport.Height));

		// Since we can offset and clip our content, we never need to be larger than the parent suggestion.
		// If we returned the full size of the content, we would always be so big we didn't need to scroll.  :)
		stackDesiredSize.Width = DoubleUtil.Min(stackDesiredSize.Width, constraint.Width);
		stackDesiredSize.Height = DoubleUtil.Min(stackDesiredSize.Height, constraint.Height);

		// When scrolling, the maximum horizontal or vertical size of items can cause the desired size of the
		// panel to change, which can cause the scrolling owner re-layout as well when it is not necessary.
		// We will thus remember the maximum desired size and always return that. The actual arrangement and
		// clipping still be calculated from actual scroll data values.
		// The maximum desired size is reset when the items change.
		if (isHorizontal)
		{
			m_ScrollData.m_MaxDesiredSize.Width = stackDesiredSize.Width;
			m_ScrollData.m_MaxDesiredSize.Height = DoubleUtil.Max(stackDesiredSize.Height, m_ScrollData.m_MaxDesiredSize.Height);
		}
		else
		{
			m_ScrollData.m_MaxDesiredSize.Width = DoubleUtil.Max(stackDesiredSize.Width, m_ScrollData.m_MaxDesiredSize.Width);
			m_ScrollData.m_MaxDesiredSize.Height = stackDesiredSize.Height;
		}

		stackDesiredSize = m_ScrollData.m_MaxDesiredSize;

		// Verify Scroll Info, invalidate ScrollOwner if necessary.
		SetAndVerifyScrollingData(viewport, extent, offset);
	}

	// Returns the index of the first item visible (even partially) in the viewport.
	private protected int ComputeIndexOfFirstVisibleItem(
		bool isHorizontal,
		out double firstItemOffset)
	{
		var offset = isHorizontal ? m_ScrollData.OffsetX : m_ScrollData.OffsetY;

		MUX_ASSERT(!DoubleUtil.IsNegativeInfinity(offset) && !DoubleUtil.IsPositiveInfinity(offset));

		// offset of the top of the first visible child from the top of the viewport.
		firstItemOffset = DoubleUtil.Fractional(offset);

		return (int)Math.Max(Math.Min(Math.Ceiling((float)m_nItemsCount / (float)m_itemsPerLine) - 1, offset), -1);
	}

	// Inserts a new container in the visual tree
	private void InsertNewContainer(
		ItemsControl? pItemsControlHint,
		int childIndex,
		UIElement pChild,
		ref bool visualOrderChanged) =>
		InsertContainer(pItemsControlHint, childIndex, pChild, false, ref visualOrderChanged);

	// Inserts a recycled container in the visual tree
	private void InsertRecycledContainer(
		ItemsControl? pItemsControlHint,
		int childIndex,
		UIElement pChild,
		ref bool visualOrderChanged) =>
		InsertContainer(pItemsControlHint, childIndex, pChild, true, ref visualOrderChanged);

	// Inserts a container into the Children collection.  The container is either new or recycled.
	private void InsertContainer(
		ItemsControl? pItemsControlHint,
		int childIndex,
		UIElement pChild,
		bool isRecycled,
		ref bool visualOrderChanged)
	{
		MUX_ASSERT(pChild is not null, "Null container was generated");
		ArgumentNullException.ThrowIfNull(pChild);

		var spChildren = Children;

		//
		// Find the index in the Children collection where we hope to insert the container.
		// This is done by looking up the index of the container BEFORE the one we hope to insert.
		//
		// We have to do it this way because there could be recycled containers between the container we're looking for and the one before it.
		// By finding the index before the place we want to insert and adding one, we ensure that we'll insert the new container in the
		// proper location.
		//
		// In recycling mode childIndex is the index in the _realizedChildren list, not the index in the
		// Children collection.  We have to convert the index; we'll call the index in the Children collection
		// the visualTreeIndex.
		//

		var visualTreeIndex = 0;
		var shouldInsertRealized = true;

		if (childIndex > 0)
		{
			visualTreeIndex = ChildIndexFromRealizedIndex(childIndex - 1);
			visualTreeIndex++;
		}

		var nCount = spChildren.Count;

		if (isRecycled && visualTreeIndex < nCount)
		{
			var spChildAtPosition = spChildren[visualTreeIndex];
			if (spChildAtPosition == pChild)
			{
				// Don't insert if a recycled container is in the proper place already
				shouldInsertRealized = false;
			}
		}

		//
		// Keep realizedChildren in sync w/ the visual tree.
		// First do realized children, otherwise we end up
		// inserting children twice.
		//
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			var spRealizedChildren = GetRealizedChildren();
			spRealizedChildren.Insert(childIndex, pChild);
		}

		if (shouldInsertRealized)
		{
			var hasParent = false;
			if (visualTreeIndex < nCount)
			{
				if (isRecycled)
				{
					hasParent = VisualTreeHelper.GetParent(pChild) is not null;
					if (hasParent)
					{
						// If the container is recycled we have to remove it from its place in the visual tree and
						// insert it in the proper location.   For perf we'll use an internal Move API that moves
						// the first parameter to right before the second one.
						var nIndex = spChildren.IndexOf(pChild);
						var bFound = nIndex >= 0;
						MUX_ASSERT(bFound, "Container not found.");
						if (!bFound)
						{
							throw new InvalidOperationException("Container not found.");
						}
						spChildren.MoveInternal(nIndex, Math.Min(visualTreeIndex, nCount));
						visualOrderChanged = true;
					}
					else
					{
						InsertInternalChild(visualTreeIndex, pChild);
					}
				}
				else
				{
					InsertInternalChild(visualTreeIndex, pChild);
				}
			}
			else
			{
				if (isRecycled && nCount > 0)
				{
					hasParent = VisualTreeHelper.GetParent(pChild) is not null;
					if (hasParent)
					{
						// Recycled container is still in the tree; move it to the end
						var nIndex = spChildren.IndexOf(pChild);
						var bFound = nIndex >= 0;
						MUX_ASSERT(bFound, "Container not found.");
						if (!bFound)
						{
							throw new InvalidOperationException("Container not found.");
						}
						spChildren.MoveInternal(nIndex, nCount);
						visualOrderChanged = true;
					}
					else
					{
						AddInternalChild(pChild);
					}
				}
				else
				{
					AddInternalChild(pChild);
				}
			}
		}

		var spGenerator = GetItemContainerGenerator(pItemsControlHint);
		spGenerator!.PrepareItemContainer(pChild);
	}

	private bool PreviousChildIsGenerated(
		ItemsControl? pItemsControlHint,
		int childIndex)
	{
		GeneratorPosition position = new() { Index = childIndex, Offset = 0 };

		var isGenerated = false;

		var spGenerator = GetItemContainerGenerator(pItemsControlHint)!;
		childIndex = spGenerator.IndexFromGeneratorPosition(position);

		if (childIndex > 0)
		{
			position = spGenerator.GeneratorPositionFromIndex(--childIndex);
			isGenerated = (position.Offset == 0 && position.Index >= 0);
		}

		return isGenerated;
	}

	// Takes a container returned from Generator.GenerateNext() and places it in the visual tree if necessary.
	// Takes into account whether the container is new, recycled, or already realized.
	private protected void AddContainerFromGenerator(
		ItemsControl? pItemsControlHint,
		int childIndex,
		UIElement pChild,
		bool newlyRealized,
		ref bool visualOrderChanged)
	{
		// TODO Uno: TraceVirtualizationAddBegin/End ETW events are not ported.

		//Debug.WriteLine("==============================Adding container=========================================");
		//debug_DumpRealizedChildren();
		//debug_DumpVisualChildren();

		if (!newlyRealized)
		{
			//
			// Container is either realized or recycled.  If it's realized do nothing; it already exists in the visual
			// tree in the proper place.
			//

			if (InRecyclingMode())
			{
				var shouldInsertRealized = true;
				// Note there's no check for IsVirtualizing here.  If the user has just flipped off virtualization it's possible that
				// the Generator will still return some recycled containers until its list runs out.
				var spChildren = GetRealizedChildren();
				var nCount = spChildren.Count;

				if (childIndex < nCount)
				{
					var spChildAtPosition = spChildren[childIndex];
					if (spChildAtPosition == pChild)
					{
						shouldInsertRealized = false;
					}
				}

				if (shouldInsertRealized)
				{
					MUX_ASSERT(!spChildren.Contains(pChild), "we incorrectly identified a recycled container");
					//
					// We have a recycled container (if it was a realized container it would have been returned in the
					// proper location).  Note also that recycled containers are NOT in the _realizedChildren list.
					//
					InsertRecycledContainer(pItemsControlHint, childIndex, pChild, ref visualOrderChanged);
				}
			}
			else
			{
				// Not recycling; realized container
				MUX_ASSERT(pChild == Children[childIndex], "Wrong child was generated");
			}
		}
		else
		{
			InsertNewContainer(pItemsControlHint, childIndex, pChild, ref visualOrderChanged);
		}

		//Debug.WriteLine("==============================Container has been added=========================================");
		//debug_DumpRealizedChildren();
		//debug_DumpVisualChildren();

		if (m_isGeneratingNewContainers)
		{
			SetIsContainerGeneratedForInsert(pChild, true);
		}
	}

	private UIElement? GeneratePreviousChild(
		ItemsControl? pItemsControlHint,
		int childIndex,
		Size layoutSlotSize)
	{
		GeneratorPosition position = new() { Index = childIndex, Offset = 0 };
		UIElement? ppChild = null;

		var spGenerator = GetItemContainerGenerator(pItemsControlHint)!;
		var newIndex = spGenerator.IndexFromGeneratorPosition(position);
		if (--newIndex >= 0)
		{
			var visualOrderChanged = false;

			IndexToGeneratorPositionForStart(pItemsControlHint, newIndex, out _, out position);
			spGenerator.StartAt(position, GeneratorDirection.Forward, true);

			var spChildAsDO = spGenerator.GenerateNext(out var newlyRealized);
			spGenerator.Stop();

			MUX_ASSERT(spChildAsDO is UIElement, "Null child was generated");

			var spChild = (UIElement)spChildAsDO;
			AddContainerFromGenerator(pItemsControlHint, childIndex, spChild, newlyRealized, ref visualOrderChanged);

			if (childIndex <= m_iFirstVisibleChildIndex)
			{
				m_iFirstVisibleChildIndex++;
			}

			MeasureChild(spChild, layoutSlotSize);

			if (visualOrderChanged)
			{
				MUX_ASSERT(m_bIsVirtualizing && InRecyclingMode(), "We should only modify the visual order when in recycling mode");
			}

			ppChild = spChild;
		}

		return ppChild;
	}

	private void OnItemsAdd(ItemsChangedEventArgs args)
	{
		float availableSize = 0.0f;

		var position = args.Position;
		var itemCount = args.ItemCount;
		var itemUICount = args.ItemUICount;

		MUX_ASSERT(itemCount <= 1, "Unexpected items count");
		MUX_ASSERT(itemUICount <= 1, "Unexpected containers count");

		var spGenerator = ItemContainerGenerator!;
		var itemIndex = spGenerator.IndexFromGeneratorPosition(position);

		var childrenCount = Children.Count;

		if ((VisibleStartItemIndex() <= itemIndex
			&& itemIndex <= VisibleStartItemIndex() + m_iVisibleCount)
			|| childrenCount == 0)
		{
			var visualOrderChanged = false;
			spGenerator.StartAt(position, GeneratorDirection.Forward, true);

			var spChildAsDO = spGenerator.GenerateNext(out var newlyRealized);
			spGenerator.Stop();

			// now position should be realized position
			position = spGenerator.GeneratorPositionFromIndex(itemIndex);

			if (spChildAsDO is not UIElement spUIChild)
			{
				MUX_ASSERT(!newlyRealized, "The generator realized a null value.");
				// We reached the end of the items (because of a group)
				return;
			}

			AddContainerFromGenerator(null, position.Index, spUIChild, newlyRealized, ref visualOrderChanged);
			m_iFirstVisibleChildIndex = Math.Max(0, m_iFirstVisibleChildIndex);

			SetIsContainerGeneratedForInsert(spUIChild, true);
			MeasureChildForItemsChanged(spUIChild);

			if (position.Index < m_iFirstVisibleChildIndex)
			{
				m_iVisibleStart++;
				m_iFirstVisibleChildIndex++;
				m_iBeforeTrail++;
			}
			else
			{
				ComputeTotalRealizedChildrenDimension(out var cumulatedChildDim, out _);
				var bIsHorizontal = IsHorizontal();
				if (bIsHorizontal)
				{
					availableSize = (float)m_LastSetAvailableSize.Width;
				}
				else
				{
					availableSize = (float)m_LastSetAvailableSize.Height;
				}

				// Increase visible count only if we still have space available in visible region.
				// This will prevent realizing all items being added if they were being added in a for loop.
				if (cumulatedChildDim < availableSize)
				{
					if (position.Index - m_iFirstVisibleChildIndex > m_iVisibleCount - m_iAfterTrail)
					{
						m_iAfterTrail++;
					}

					m_iVisibleCount++;
				}
			}
		}
	}

	private void OnItemsReplace(ItemsChangedEventArgs args)
	{
		var visualOrderChanged = false;

		var position = args.Position;
		var itemCount = args.ItemCount;
		var itemUICount = args.ItemUICount;

		MUX_ASSERT(itemCount <= 1, "Unexpected items count");
		MUX_ASSERT(itemUICount <= 1, "Unexpected containers count");

		RemoveChildRange(position, itemCount, itemUICount);

		var spGenerator = ItemContainerGenerator!;

		spGenerator.StartAt(position, GeneratorDirection.Forward, true);

		var spChildAsDO = spGenerator.GenerateNext(out var newlyRealized);
		spGenerator.Stop();

		if (newlyRealized)
		{
			throw new InvalidOperationException();
		}

		var spUIChild = (UIElement)spChildAsDO;
		AddContainerFromGenerator(null, position.Index, spUIChild, newlyRealized, ref visualOrderChanged);
		MeasureChildForItemsChanged(spUIChild);
	}

	private void OnItemsRemove(ItemsChangedEventArgs args) =>
		RemoveChildRange(args.Position, args.ItemCount, args.ItemUICount);

	private void RemoveChildRange(
		GeneratorPosition position,
		int itemCount,
		int itemUICount)
	{
		if (IsItemsHost)
		{
			var pos = position.Index;
			if (position.Offset > 0)
			{
				// An item is being removed after the one at the index
				pos++;
			}

			var spChildren = Children;
			var nCount = spChildren.Count;

			if (pos < nCount)
			{
				var uiCount = itemUICount;
				MUX_ASSERT((itemCount == itemUICount) || (itemUICount == 0), "Both ItemUICount and ItemCount should be equal or ItemUICount should be 0.");
				if (uiCount > 0)
				{
					var spRealizedChildren = GetRealizedChildren();
					var nRealizedItemsCount = spRealizedChildren.Count;

					// If there are no extra containers in visual tree, remove childRange from Pos
					if (nCount == nRealizedItemsCount)
					{
						RemoveInternalChildRange(pos, uiCount);
					}
					else
					{
						// Now there may be extra containers in visual tree, since we don't dispose them
						// so the position of deleted container may be different in Visual Tree
						// Realised items doesn't have extra containers, so to get the exact postion in Visual Tree,
						// we need to get realized item and find same container in Visual Tree.
						var spRealizedChild = spRealizedChildren[pos];
						for (var j = 0; j < nCount; ++j)
						{
							var spVisualChild = spChildren[j];
							if (spVisualChild == spRealizedChild)
							{
								RemoveInternalChildRange(j, uiCount);
								break;
							}
						}
					}

					if (m_bIsVirtualizing && InRecyclingMode())
					{
						for (var i = pos + uiCount; i > pos;)
						{
							spRealizedChildren.RemoveAt(--i);
						}
					}

					if (position.Offset <= 0)
					{
						if (pos >= m_iFirstVisibleChildIndex)
						{
							var realVisibleItemCount = m_iVisibleCount - m_iAfterTrail;
							if (pos > realVisibleItemCount)
							{
								m_iAfterTrail--;
							}
							m_iVisibleCount--;
						}
						else if (pos >= 0)
						{
							m_iBeforeTrail--;
							--m_iFirstVisibleChildIndex;
						}
					}
				}
			}
		}
	}

	private void AdjustCacheWindow()
	{
		//
		// Adjust the container cache window such that the viewport is always contained inside.
		//

		// firstViewport is the index of the first container in the viewport, not counting the before trail.
		// m_iVisibleCount is the total number of items we generated. It already contains the _afterTrail.

		// First and last containers that we must keep in view; index is into the data item collection
		if (m_nItemsCount == 0)
		{
			m_iCacheStart = 0;
			return;
		}

		var firstContainerIndex = Math.Max(0, VisibleStartItemIndex() - m_iBeforeTrail);
		var lastContainerIndex = Math.Max(0, VisibleStartItemIndex() + m_iVisibleCount - 1);   // beforeTrail is not included in m_iVisibleCount
		if (lastContainerIndex >= m_nItemsCount)
		{
			lastContainerIndex = m_nItemsCount - 1;
			firstContainerIndex = Math.Max(0, lastContainerIndex - m_iVisibleCount - m_iBeforeTrail + 1);
		}

		var cacheEnd = Math.Max(0, m_iCacheStart + m_iBeforeTrail + m_iVisibleCount - 1);
		if (firstContainerIndex < m_iCacheStart)
		{
			// shift the cache start up
			m_iCacheStart = firstContainerIndex;
		}
		else if (lastContainerIndex > cacheEnd)
		{
			// shift the cache start down
			m_iCacheStart += (lastContainerIndex - cacheEnd);
		}

#if DEBUG
		cacheEnd = Math.Max(0, m_iCacheStart + m_iBeforeTrail + m_iVisibleCount - 1);
		// cacheEnd might be greater then m_nItemsCount in case of we used to cache all the containers and any number of items were deleted on runtime programmatically.
		MUX_ASSERT(m_iCacheStart <= firstContainerIndex && cacheEnd >= firstContainerIndex + m_iBeforeTrail + m_iVisibleCount - 1, "The container cache window is out of place");
#endif
	}

	private bool IsOutsideCacheWindow(int itemIndex) =>
		itemIndex < m_iCacheStart || itemIndex >= m_iCacheStart + m_iBeforeTrail + m_iVisibleCount;

	private bool IsInsideViewWindowLocationBased(
		UIElement pContainer,
		Size constraint)
	{
		// used because a container might be animating and should still be visible
		Rect constraintRect = default;

		var spElement = (FrameworkElement)pContainer;

		var layoutSlot = LayoutInformation.GetLayoutSlot(spElement);

		// If the item doesn't have a layout width and height its not in the view window.
		// This would happen when we measure more items in first measure pass because the available size information was wrong
		// and in second measure pass we should recycle them when we have the right available size but since they have never been laid out
		// their layoutSlot height and width comes out to be 0 and they could still intersect with the constraint rect.
		if (layoutSlot.Height <= 0 && layoutSlot.Width <= 0)
		{
			return false;
		}

		constraintRect.Height = constraint.Height;
		constraintRect.Width = constraint.Width;

		layoutSlot.Intersect(constraintRect);
		return !DoubleUtil.IsInfinity(layoutSlot.X);
	}

	private protected bool IsInsideViewWindowIndexBased(int containerIndex) =>
		containerIndex >= m_iBeforeTrail && containerIndex < m_iBeforeTrail + m_iVisibleCount - m_iAfterTrail; // visiblecount includes aftertrail

	// Immediately cleans up any containers that have gone offscreen.  Called by MeasureOverride.
	// When recycling this runs before generating and measuring children; otherwise it runs after.
	private protected virtual void CleanupContainers(
		ItemsControl pItemsControl,
		Size constraint)
	{
		// TODO Uno: TraceVirtualizationCleanupBegin/End ETW events are not ported.

		IList<object>? spItems = null;
		var spItemsControl = pItemsControl;

		MUX_ASSERT(m_bIsVirtualizing, "Can't clean up containers if not virtualizing");
		MUX_ASSERT(pItemsControl is not null, "We can't cleanup if we aren't the itemshost");

		//
		// It removes items outside of the container cache window (a logical 'window' at
		// least as large as the viewport).
		//
		// firstViewport is the index of first data item that will be in the viewport
		// at the end of Measure.  This is effectively the scroll offset.
		//
		// m_iVisibleStart is index of the first data item that was previously at the top of the viewport
		// At the end of a Measure pass m_iVisibleStart == firstViewport.
		//
		// m_iVisibleCount is the number of data items that were previously visible in the viewport.

		var cleanupRangeStart = -1;
		var cleanupCount = 0;
		var itemIndex = -1;              // data item index used to compare with the cache window position.
		var lastItemIndex = -1;

		var performCleanup = false;

		var spRealizedChildren = GetRealizedChildren();

		//Trace(L"==============================Cleanup containers========================================");
		//debug_DumpRealizedChildren();
		//debug_DumpVisualChildren();

		var nCount = spRealizedChildren.Count;

		if (nCount == 0)
		{
			return;// nothing to do
		}

		AdjustCacheWindow();

		var focusedChild = FindFocusedChildInRealizedChildren();  // child indices for the focused item

		var bIsIgnoringTransitions = IsIgnoringTransitions;

		//
		// Iterate over all realized children and recycle the ones that are eligible.  Items NOT eligible for recycling
		// have one or more of the following properties
		//
		//  - inside the cache window
		//  - the item is its own container
		//  - has keyboard focus
		//  - is the first focusable item before or after the focused item
		//  - the CleanupVirtualizedItem event was canceled
		//  - is the primary dragged item.
		//

		var spListViewBase = spItemsControl as ListViewBase;
		for (var childIndex = 0; childIndex < nCount; childIndex++)
		{
			lastItemIndex = itemIndex;
			itemIndex = GetGeneratedIndex(childIndex, pItemsControl);

			if (itemIndex - lastItemIndex != 1)
			{
				// There's a generated gap between the current item and the last.  Clean up the last range of items.
				performCleanup = true;
			}

			if (performCleanup)
			{
				if (cleanupRangeStart >= 0 && cleanupCount > 0)
				{
					//
					// We've hit a non-virtualizable container or a non-contiguous section.
					//

					CleanupRange(pItemsControl, cleanupRangeStart, cleanupCount);
					nCount = spRealizedChildren.Count;

					// CleanupRange just modified the _realizedChildren list.  Adjust the childIndex.
					childIndex -= cleanupCount;
					focusedChild -= cleanupCount;

					cleanupCount = 0;
					cleanupRangeStart = -1;
				}
			}

			// Assume non-recyclable container;
			performCleanup = true;

			if (IsOutsideCacheWindow(itemIndex) &&
				childIndex != focusedChild)
			{
				var isInsideViewWindow = false;

				var spChild = spRealizedChildren[childIndex];

				// Only check to see if an Item is inside the view window if we are not ignoring transitions.

				// so this is about elements that are not currently being transitioned, but they might have been
				// moved offscreen by the insertion of a bunch of other elements. This might push them off the
				// cachewindow, but in truth they are still there, waiting for a transition to move them
				// to their new location.

				// notice that we do not differentiate between transitioning items or not transitioning items
				if (!bIsIgnoringTransitions)
				{
					isInsideViewWindow = IsInsideViewWindowLocationBased(spChild, constraint);
				}

				if (!isInsideViewWindow)
				{
					var isOwnContainer = false;
					if (spItems is null)
					{
						var spGenerator = GetItemContainerGenerator(pItemsControl)!;
						spItems = spGenerator.View;
					}

					var spItem = spItems[itemIndex];
					if (spItem is not GroupItem)
					{
						isOwnContainer = pItemsControl!.IsItemItsOwnContainer(spItem);
					}

					if (!isOwnContainer)
					{
						var isContainerDragDropOwner = false;
						if (spListViewBase is not null && spChild is not null)
						{
							isContainerDragDropOwner = spListViewBase.IsContainerDragDropOwner(spChild);
						}

						if (!isContainerDragDropOwner)
						{
							var bCanceled = NotifyCleanupItem(spItem, spChild!, pItemsControl!);
							if (!bCanceled)
							{
								//
								// The container is eligible to be virtualized
								//
								performCleanup = false;

								if (cleanupRangeStart == -1)
								{
									cleanupRangeStart = childIndex;
								}

								cleanupCount++;
							}
						}
					}
				}
			}

		}

		if (cleanupRangeStart >= 0 && cleanupCount > 0)
		{
			CleanupRange(pItemsControl, cleanupRangeStart, cleanupCount);

			//
			// Figure out the position of the first visible item
			//
			IndexToGeneratorPositionForStart(pItemsControl, VisibleStartItemIndex(), out m_iFirstVisibleChildIndex, out _);
		}

		//debug_DumpRealizedChildren();
		//debug_DumpVisualChildren();
		//Trace(L"==============================Containers cleaned========================================");
	}

	private void EnsureRealizedChildren()
	{
		MUX_ASSERT(InRecyclingMode(), "This method only applies to recycling mode");

		if (m_tpRealizedChildren is null)
		{
			var spChildren = Children;
			var nCount = spChildren.Count;
			List<UIElement> spRealizedChildren = new(nCount);

			for (var i = 0; i < nCount; i++)
			{
				var spChild = spChildren[i];
				spRealizedChildren.Add(spChild);
			}

			m_tpRealizedChildren = spRealizedChildren;
		}
	}

	// Debug method that ensures the _realizedChildren list matches the realized containers in the Generator.
	[Conditional("DEBUG")]
	private protected void debug_VerifyRealizedChildren()
	{
		MUX_ASSERT(m_bIsVirtualizing && InRecyclingMode(), "Realized children only exist when recycling");
		MUX_ASSERT(m_tpRealizedChildren is not null, "Realized children must exist to verify it");
		//ItemsControl itemsControl = ItemsControl.GetItemsOwner(this);

		//if (ItemContainerGenerator != null && itemsControl != null)
		//{
		//    foreach (UIElement child in Children)
		//    {
		//        int dataIndex = ((ItemContainerGenerator)ItemContainerGenerator).IndexFromContainer(child);

		//        if (dataIndex == -1)
		//        {
		//            // Child is not in the generator's realized container list (i.e. it's a recycled container): ensure it's NOT in _realizedChildren.
		//            Debug.Assert(!_realizedChildren.Contains(child), "_realizedChildren should not contain recycled containers");
		//        }
		//        else
		//        {
		//            // Child is a realized container; ensure it's in _realizedChildren at the proper place.
		//            GeneratorPosition position = ((ItemContainerGenerator)ItemContainerGenerator).GeneratorPositionFromIndex(dataIndex);
		//            Debug.Assert(_realizedChildren[position.Index] == child, "_realizedChildren is corrupt!");
		//        }
		//    }
		//}
	}

	[Conditional("DEBUG")]
	private protected void debug_AssertRealizedChildrenEqualVisualChildren()
	{
		var nVisualCount = 0;
		var nRealizedCount = 0;
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			var spChildren = Children;
			nVisualCount = spChildren.Count;
			if (m_tpRealizedChildren is not null)
			{
				nRealizedCount = m_tpRealizedChildren.Count;
			}

			MUX_ASSERT(nRealizedCount <= nVisualCount);

			for (var i = 0; i < nRealizedCount; i++)
			{
				var spVisualChild = spChildren[i];
				var spRealizedChild = m_tpRealizedChildren![i];
				MUX_ASSERT(spRealizedChild == spVisualChild);
			}
		}
	}

	[Conditional("DEBUG")]
	private protected void debug_DumpRealizedChildren()
	{
		Debug.WriteLine("===================================Realized Children====================================");
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			if (m_tpRealizedChildren is null)
			{
				Debug.WriteLine("RealizedChildren list haven't been created yet");
			}
			var nCount = m_tpRealizedChildren!.Count;
			for (var i = 0; i < nCount; i++)
			{
				var spContainer = m_tpRealizedChildren[i];
				if (spContainer is not ListBoxItem)
				{
					//Trace(L"Pos[%d]: Unexpected container", i);
				}
				else
				{
					//Trace(L"Pos[%d]: ListBoxItem Item={1} Content={2}", i);
				}
			}
		}
		Debug.WriteLine("===================================Realized Children====================================");
	}

	[Conditional("DEBUG")]
	private protected void debug_DumpVisualChildren()
	{
		Debug.WriteLine("===================================Visual Children====================================");
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			var spChildren = Children;
			var nCount = spChildren.Count;
			for (var i = 0; i < nCount; i++)
			{
				var spContainer = spChildren[i];
				if (spContainer is not ListBoxItem)
				{
					//Trace(L"Pos[%d]: Unexpected container", i);
				}
				else
				{
					//Trace(L"Pos[%d]: ListBoxItem Item={1} Content={2}", i);
				}
			}
		}
		Debug.WriteLine("===================================Visual Children====================================");
	}

	// Takes an index from the realized list and returns the corresponding index in the Children collection
	private int ChildIndexFromRealizedIndex(int realizedChildIndex)
	{
		var childIndex = realizedChildIndex;
		//
		// If we're not recycling containers then we're not using a realizedChild index and no translation is necessary
		//
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			var spRealizedChildren = GetRealizedChildren();
			var nCount = spRealizedChildren.Count;

			if (realizedChildIndex < nCount)
			{
				var spRealizedChild = spRealizedChildren[realizedChildIndex];
				var spChildren = Children;
				nCount = spChildren.Count;

				for (var i = realizedChildIndex; i < nCount; i++)
				{
					var spChild = spChildren[i];
					if (spChild == spRealizedChild)
					{
						return i;
					}
				}

				MUX_ASSERT(false, "We should have found a child");
			}
		}

		return childIndex;
	}

	// Recycled containers still in the Children collection at the end of Measure should be moved to the end of Children collection
	private protected void CollectRecycledContainers()
	{
		var realizedIndex = 0;

		var spChildren = Children;
		var nVisualCount = spChildren.Count;

		if (nVisualCount > 0)
		{
			var spRealizedChildren = GetRealizedChildren();
			var nRealizedCount = spRealizedChildren.Count;

			for (var i = 0; i < nVisualCount; i++)
			{
				var spVisualChild = spChildren[i];
				if (nRealizedCount > realizedIndex)
				{
					var spRealizedChild = spRealizedChildren[realizedIndex];

					if (spVisualChild == spRealizedChild)
					{
						realizedIndex++;
					}
					else
					{
						// The visual child is a recycled container
						spChildren.MoveInternal(i--, nVisualCount);
					}
				}
			}
		}

		//Debug.WriteLine("==============================Post-disconnect state=====================================");
		//debug_DumpRealizedChildren();
		//debug_DumpVisualChildren();
		//Debug.WriteLine("=======================Recycled containers disconnected=================================");

		debug_VerifyRealizedChildren();
		debug_AssertRealizedChildrenEqualVisualChildren();
	}

	private protected void IndexToGeneratorPositionForStart(
		ItemsControl? pItemsControlHint,
		int index,
		out int childIndex,
		out GeneratorPosition position)
	{
		var spGenerator = GetItemContainerGenerator(pItemsControlHint);

		childIndex = 0;
		position = new() { Index = -1, Offset = 0 };

		if (spGenerator is not null)
		{
			position = spGenerator.GeneratorPositionFromIndex(index);
		}
		else
		{
			position.Index = -1;
			position.Offset = index + 1;
		}

		// determine the position in the children collection for the first
		// generated container.  This assumes that generator.StartAt will be called
		// with direction=Forward and  allowStartAtRealizedItem=TRUE.
		childIndex = (position.Offset == 0) ? position.Index : position.Index + 1;
	}

	private bool NotifyCleanupItem(
		object pItem,
		UIElement pChild,
		ItemsControl pItemsControl)
	{
		var bCanceled = false;

#if !HAS_UNO // TODO Uno: CleanUpVirtualizedItemEventArgs is a stub, and OnCleanUpVirtualizedItemProtected is empty anyway.
		// Create the args
		CleanUpVirtualizedItemEventArgs spArgs = new();
		spArgs.Value = pItem;
		spArgs.UIElement = pChild;
		spArgs.Cancel = false;

		OnCleanUpVirtualizedItemProtected(spArgs);

		bCanceled = spArgs.Cancel;
#endif

		return bCanceled;
	}

#if !HAS_UNO // TODO Uno: see NotifyCleanupItem.
	private protected virtual void OnCleanUpVirtualizedItemProtected(CleanUpVirtualizedItemEventArgs e)
	{
	}
#endif
	//
	//_Check_return_
	//HRESULT
	//OrientedVirtualizingPanel::FireOnCleanupVirtualizedItems(_In_ xaml_controls::ICleanUpVirtualizedItemEventArgs* pArgs)
	//{
	//    HRESULT hr = S_OK;
	//
	//    RRETURN(hr);
	//}

	private protected void CleanupRange(
		ItemsControl? pItemsControlHint,
		int startIndex,
		int count)
	{
		GeneratorPosition position = new() { Index = startIndex, Offset = 0 };

		var spGenerator = GetItemContainerGenerator(pItemsControlHint)!;

		if (InRecyclingMode())
		{
			MUX_ASSERT(startIndex >= 0 && count > 0);
			var spRealizedChildren = GetRealizedChildren();

			// 1. cancel any transition on this element
			// 2. set lifecycle of these elements to unloaded
			for (var unloadingIndex = startIndex; unloadingIndex < startIndex + count; unloadingIndex++)
			{
				var spChild = spRealizedChildren[unloadingIndex];

				// 1. we cancel because this improves our performance dramatically.
				// the reason we would have liked to keep the elements transitioning (and basically not recycle them)
				// is that we would like the element to still be transitioning if the user moves the screen a bit and back
				// however, this means we can't use the container for recycling and we will have to generate a new one
				// which is prohibitively costly.
				CoreImports.UIElement_CancelTransition(spChild);

				// 2. simulate a leave, which is what we are effectively doing by cleaning up this range
				CoreImports.UIElement_SetIsLeaving(spChild, true);
			}

			spGenerator.Recycle(position, count);

#if OVP_DEBUG
			Debug.WriteLine($"Cleanup Range: Count: {count} startIndex: {startIndex}");
#endif

			// The call to Recycle has caused the ItemContainerGenerator to remove some items
			// from its list of realized items; we adjust _realizedChildren to match.
			for (var i = startIndex + count - 1; i >= startIndex; i--)
			{
#if DEBUG
				if (spRealizedChildren[i] is FrameworkElement spFE)
				{
					MUX_ASSERT(!spFE.HasFocus(), "Recycling focused item");
				}
#endif
				spRealizedChildren.RemoveAt(i);
			}
		}
		else
		{
			// by removing, we'll actually cancel transitions (leave impl on the core)
			spGenerator.Remove(position, count);
			RemoveInternalChildRange(startIndex, count);
		}
		AdjustFirstVisibleChildIndex(startIndex, count);
	}

	private bool ShouldPassWheelMessageToScrollOwner()
	{
		var modifiers = CoreImports.Input_GetKeyboardModifiers();

		return (modifiers & VirtualKeyModifiers.Control) != 0;
	}

	private void PassWheelMessageToScrollOwner(ZoomDirection zoomDirection)
	{
		// TODO Uno: Missing Uno equivalent (IScrollOwner).
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spOwner));
		// if (spOwner)
		// {
		//     IFC(spOwner->ProcessPureInertiaInputMessage(zoomDirection));
		// }
	}

	// Called after 'count' items were removed or recycled from the Generator.  m_iFirstVisibleChildIndex is the
	// index of the first visible container.  This index isn't exactly the child position in the UIElement collection;
	// it's actually the index of the realized container inside the generator.  Since we've just removed some realized
	// containers from the generator (by calling Remove or Recycle), we have to adjust the first visible child index.
	private void AdjustFirstVisibleChildIndex(int startIndex, int count)
	{
		// Update the index of the first visible generated child
		if (startIndex < m_iFirstVisibleChildIndex)
		{
			var endIndex = startIndex + count - 1;
			if (endIndex < m_iFirstVisibleChildIndex)
			{
				// The first visible index is after the items that were removed
				m_iFirstVisibleChildIndex -= count;
			}
			else
			{
				// The first visible index was within the items that were removed
				m_iFirstVisibleChildIndex = startIndex;
			}
		}
	}

	private protected Size MeasureChild(
		UIElement pChild,
		Size layoutSlotSize)
	{
		// TODO Uno: TraceMeasureChildBegin/End ETW events are not ported.
		var childDesiredSize = pChild.DesiredSize;
		pChild.Measure(layoutSlotSize);

		var updatedDesiredSize = GetDesiredSize(pChild);

		if (childDesiredSize.Height != updatedDesiredSize.Height ||
			childDesiredSize.Width != updatedDesiredSize.Width)
		{
			childDesiredSize = updatedDesiredSize;

			// Reset the _maxDesiredSize cache if child DesiredSize changes
			Size empty = default;
			m_ScrollData.m_MaxDesiredSize = empty;
		}

		return childDesiredSize;
	}

	private protected void ResetScrolling()
	{
		InvalidateMeasure();

		// Clear scrolling data.  Because of thrash (being disconnected & reconnected, &c...), we may
		if (IsScrolling)
		{
			m_ScrollData.ClearLayout();
		}
	}

	// OnScrollChange is an override called whenever the IScrollInfo exposed scrolling state changes on this element.
	// At the time this method is called, scrolling state is in its new, valid state.
	private void OnScrollChange()
	{
		// TODO Uno: Missing Uno equivalent (IScrollOwner).
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spScrollOwner));
		// if (spScrollOwner)
		// {
		//     IFC(spScrollOwner->InvalidateScrollInfoImpl());
		// }
	}

	private protected void SetAndVerifyScrollingData(
		Size viewport,
		Size extent,
		ScrollVector offset)
	{
		MUX_ASSERT(IsScrolling);

		// Detect changes to the viewport, extent, and offset
		var viewportChanged = !DoubleUtil.AreClose(viewport.Height, m_ScrollData.m_viewport.Height)
			|| !DoubleUtil.AreClose(viewport.Width, m_ScrollData.m_viewport.Width);

		var extentChanged = !DoubleUtil.AreClose(extent.Height, m_ScrollData.m_extent.Height)
			|| !DoubleUtil.AreClose(extent.Width, m_ScrollData.m_extent.Width);

		var offsetChanged = !DoubleUtil.AreClose(offset.X, m_ScrollData.m_ComputedOffset.X)
			|| !DoubleUtil.AreClose(offset.Y, m_ScrollData.m_ComputedOffset.Y);

		// Update data and fire scroll change notifications
		m_ScrollData.Offset = offset;
		if (viewportChanged || extentChanged || offsetChanged)
		{
			m_ScrollData.m_viewport = viewport;
			m_ScrollData.m_extent = extent;
			m_ScrollData.m_ComputedOffset = offset;

			OnScrollChange();
		}
	}

	private protected double ComputePhysicalFromLogicalOffset(
		int logicalOffset,
		double fractionalItemOffset,
		bool isHorizontal)
	{
		Size firstVisibleChildSize = default;

		var physicalOffset = 0.0;

		double offset;
		if (isHorizontal)
		{
			offset = HorizontalOffset;
		}
		else
		{
			offset = VerticalOffset;
		}

		var firstVisibleChildIndex = m_iFirstVisibleChildIndex + (int)offset - m_iVisibleStart;

		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;
		if (firstVisibleChildIndex >= 0 && nCount > firstVisibleChildIndex)
		{
			var spChild = spRealizedChildren[firstVisibleChildIndex];
			firstVisibleChildSize = GetDesiredSize(spChild);
		}

		physicalOffset = m_bItemBasedScrolling ? 0.0 : -1 * fractionalItemOffset * (isHorizontal ? firstVisibleChildSize.Width : firstVisibleChildSize.Height);
		MUX_ASSERT(logicalOffset == 0 || logicalOffset < nCount);

		for (var i = 0; i < logicalOffset; i++)
		{
			var spChild = spRealizedChildren[i];
			var childDesiredSize = GetDesiredSize(spChild);
			physicalOffset -= isHorizontal
				? childDesiredSize.Width
				: childDesiredSize.Height;
		}

		return physicalOffset;
	}

	private protected int GetGeneratedIndex(
		int childIndex,
		ItemsControl? pItemsControlHint)
	{
		GeneratorPosition position = new() { Index = childIndex, Offset = 0 };

		var spGenerator = GetItemContainerGenerator(pItemsControlHint)!;
		return spGenerator.IndexFromGeneratorPosition(position);
	}

	// Finds the focused child along with the previous and next focusable children.  Used only when recycling containers;
	// the standard mode has a different cleanup algorithm
	private int FindFocusedChildInRealizedChildren()
	{
		var focusedChild = -1;

		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

		for (var i = 0; i < nCount; i++)
		{
			if (spRealizedChildren[i] is FrameworkElement spFE)
			{
				var hasFocus = spFE.HasFocus();

				if (hasFocus)
				{
					focusedChild = i;
					break;
				}
			}
		}

		return focusedChild;
	}

	private protected bool IsScrolling => ScrollOwner is not null;

	// Returns the list of childen that have been realized by the Generator.
	// We must use this method whenever we interact with the Generator's index.
	// In recycling mode the Children collection also contains recycled containers and thus does
	// not map to the Generator's list.
	internal IList<UIElement> GetRealizedChildren()
	{
		if (m_bIsVirtualizing && InRecyclingMode())
		{
			EnsureRealizedChildren();
			return m_tpRealizedChildren!;
		}
		else
		{
			return Children;
		}
	}

	private protected virtual double TranslateHorizontalPixelDeltaToOffset(ref double delta)
	{
		var currentOffset = m_ScrollData.OffsetX;
		var offset = 0.0;

		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);

		var spRealizedChildren = GetRealizedChildren();
		var nRealizedChildrenCount = spRealizedChildren.Count;

		var nVisualChildrenCount = Children.Count;

		OffsetMemento pCurrentOffsetState = new(
			Orientation.Horizontal,
			nRealizedChildrenCount,
			nVisualChildrenCount,
			m_ScrollData);

		if (pCurrentOffsetState.Equals(m_pTranslatedOffsetState) &&
			m_pTranslatedOffsetState!.CurrentOffset == currentOffset &&
			m_pTranslatedOffsetState.Delta == delta)
		{
			delta = m_pTranslatedOffsetState.UnusedDelta;
			return m_pTranslatedOffsetState.RequestedOffset;
		}

		pCurrentOffsetState.Delta = delta;
		pCurrentOffsetState.CurrentOffset = currentOffset;

		m_pTranslatedOffsetState = null;

		var orientation = GetPhysicalOrientation();
		var bVertical = (orientation == Orientation.Vertical);

		if (!m_bIsVirtualizing || bVertical || delta == 0.0)
		{
			offset = currentOffset + delta;
		}
		else
		{
			var logicalOffset = DoubleUtil.Floor(currentOffset);
			var currentChildIndex = m_iFirstVisibleChildIndex + (int)logicalOffset - m_iVisibleStart;
			var itemLogicalOffset = DoubleUtil.Fractional(currentOffset);

			if (delta < 0)
			{
				while (delta < 0 && logicalOffset >= 0)
				{
					Size desiredSize = default;
					var itemWidth = 0.0;
					var itemOffsetLeft = 0.0;

					if (currentChildIndex >= 0 && currentChildIndex < nRealizedChildrenCount)
					{
						var spChild = spRealizedChildren[currentChildIndex];
						desiredSize = GetDesiredSize(spChild);
						itemWidth = desiredSize.Width;
					}
					else
					{
						ComputeTotalRealizedChildrenDimension(out var totalRealizedDimension, out var nCount);
						itemWidth = totalRealizedDimension / nCount;
					}

					itemWidth *= zoomFactor;
					itemOffsetLeft = itemLogicalOffset * itemWidth;

					itemOffsetLeft += delta;
					delta = Math.Min(0, itemOffsetLeft);

					if (itemOffsetLeft >= 0)
					{
						logicalOffset += itemOffsetLeft / itemWidth;
						m_pTranslatedOffsetState = pCurrentOffsetState;
						m_pTranslatedOffsetState.RequestedOffset = logicalOffset;
						m_pTranslatedOffsetState.UnusedDelta = delta;
					}
					else
					{
						itemLogicalOffset = 1;
						logicalOffset--;
						currentChildIndex--;
					}
				}
			}
			else
			{
				while (delta > 0 && logicalOffset < m_nItemsCount)
				{
					Size desiredSize = default;
					var itemWidth = 0.0;
					var itemOffsetRight = 0.0;

					if (currentChildIndex >= 0 && currentChildIndex < nRealizedChildrenCount)
					{
						var spChild = spRealizedChildren[currentChildIndex];
						desiredSize = GetDesiredSize(spChild);
						itemWidth = desiredSize.Width;
					}
					else
					{
						ComputeTotalRealizedChildrenDimension(out var totalRealizedDimension, out var nCount);
						itemWidth = totalRealizedDimension / nCount;
					}

					itemWidth *= zoomFactor;
					itemOffsetRight = (1 - itemLogicalOffset) * itemWidth;

					itemOffsetRight -= delta;
					delta = Math.Max(0, -itemOffsetRight);

					if (itemOffsetRight >= 0)
					{
						logicalOffset += (itemWidth - itemOffsetRight) / itemWidth;
						m_pTranslatedOffsetState = pCurrentOffsetState;
						m_pTranslatedOffsetState.RequestedOffset = logicalOffset;
						m_pTranslatedOffsetState.UnusedDelta = delta;
					}
					else
					{
						itemLogicalOffset = 0;
						logicalOffset++;
						currentChildIndex++;
					}
				}
			}

			offset = logicalOffset;
		}

		return DoubleUtil.Max(offset, 0.0);
	}

	private protected virtual double TranslateVerticalPixelDeltaToOffset(ref double delta)
	{
		var currentOffset = m_ScrollData.OffsetY;
		var offset = 0.0;

		var zoomFactor = GetZoomFactor();
		MUX_ASSERT(zoomFactor == m_fZoomFactor);

		var spRealizedChildren = GetRealizedChildren();
		var nRealizedChildrenCount = spRealizedChildren.Count;

		var nVisualChildrenCount = Children.Count;

		OffsetMemento pCurrentOffsetState = new(
			Orientation.Vertical,
			nRealizedChildrenCount,
			nVisualChildrenCount,
			m_ScrollData);

		if (pCurrentOffsetState.Equals(m_pTranslatedOffsetState) &&
			m_pTranslatedOffsetState!.CurrentOffset == currentOffset &&
			m_pTranslatedOffsetState.Delta == delta)
		{
			delta = m_pTranslatedOffsetState.UnusedDelta;
			return m_pTranslatedOffsetState.RequestedOffset;
		}

		pCurrentOffsetState.Delta = delta;
		pCurrentOffsetState.CurrentOffset = currentOffset;

		m_pTranslatedOffsetState = null;

		var orientation = GetPhysicalOrientation();
		var bHorizontal = (orientation == Orientation.Horizontal);

		if (!m_bIsVirtualizing || bHorizontal || delta == 0.0)
		{
			offset = currentOffset + delta;
		}
		else
		{
			var logicalOffset = DoubleUtil.Floor(currentOffset);
			var currentChildIndex = m_iFirstVisibleChildIndex + (int)logicalOffset - m_iVisibleStart;
			var itemLogicalOffset = DoubleUtil.Fractional(currentOffset);

			if (delta < 0 && logicalOffset >= 0)
			{
				while (delta < 0)
				{
					Size desiredSize = default;
					var itemHeight = 0.0;
					var itemOffsetTop = 0.0;

					if (currentChildIndex >= 0 && currentChildIndex < nRealizedChildrenCount)
					{
						var spChild = spRealizedChildren[currentChildIndex];
						desiredSize = GetDesiredSize(spChild);
						itemHeight = desiredSize.Height;
					}
					else
					{
						ComputeTotalRealizedChildrenDimension(out var totalRealizedDimension, out var nCount);
						itemHeight = totalRealizedDimension / nCount;
					}

					itemHeight *= zoomFactor;
					itemOffsetTop = itemLogicalOffset * itemHeight;

					itemOffsetTop += delta;
					delta = Math.Min(0, itemOffsetTop);

					if (itemOffsetTop >= 0)
					{
						logicalOffset += itemOffsetTop / itemHeight;
						m_pTranslatedOffsetState = pCurrentOffsetState;
						m_pTranslatedOffsetState.RequestedOffset = logicalOffset;
						m_pTranslatedOffsetState.UnusedDelta = delta;
					}
					else
					{
						itemLogicalOffset = 1;
						logicalOffset--;
						currentChildIndex--;
					}
				}
			}
			else
			{
				while (delta > 0 && logicalOffset < m_nItemsCount)
				{
					Size desiredSize = default;
					var itemHeight = 0.0;
					var itemOffsetBottom = 0.0;

					if (currentChildIndex >= 0 && currentChildIndex < nRealizedChildrenCount)
					{
						var spChild = spRealizedChildren[currentChildIndex];
						desiredSize = GetDesiredSize(spChild);
						itemHeight = desiredSize.Height;
					}
					else
					{
						ComputeTotalRealizedChildrenDimension(out var totalRealizedDimension, out var nCount);
						itemHeight = totalRealizedDimension / nCount;
					}

					itemHeight *= zoomFactor;
					itemOffsetBottom = (1 - itemLogicalOffset) * itemHeight;

					itemOffsetBottom -= delta;
					delta = Math.Max(0, -itemOffsetBottom);

					if (itemOffsetBottom >= 0)
					{
						logicalOffset += (itemHeight - itemOffsetBottom) / itemHeight;
						m_pTranslatedOffsetState = pCurrentOffsetState;
						m_pTranslatedOffsetState.RequestedOffset = logicalOffset;
						m_pTranslatedOffsetState.UnusedDelta = delta;
					}
					else
					{
						itemLogicalOffset = 0;
						logicalOffset++;
						currentChildIndex++;
					}
				}
			}

			offset = logicalOffset;
		}

		return DoubleUtil.Max(offset, 0.0);
	}

	// Returns the Visible start Index
	private protected int VisibleStartItemIndex() => Math.Max(-1, m_iVisibleStart * m_itemsPerLine);

	// Helper method checks whether the given item is first Item in Line or not
	private protected bool IsFirstItemInLine(int itemIndex) => itemIndex % m_itemsPerLine == 0;

	// Returns the Desired size of container
	// In case of FixedSizeItems, returns the calculated Fixed size
	private protected virtual Size GetDesiredSize(UIElement pChild) => pChild.DesiredSize;

	//  IScrollSnapPointsInfo implementation

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::get_AreHorizontalSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True when the horizontal snap points are equidistant
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets a value that indicates whether the horizontal snap points for the OrientedVirtualizingPanel are equidistant from each other.
	/// </summary>
	public bool AreHorizontalSnapPointsRegular
	{
		get
		{
			var value = false;

			var orientation = GetPhysicalOrientation();

			if (orientation == Orientation.Horizontal)
			{
				value = AreScrollSnapPointsRegular();
			}

			// When the orientation is vertical, there are no horizontal snap points.
			// We simply return FALSE then.

			return value;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::get_AreVerticalSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True when the vertical snap points are equidistant
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets a value that indicates whether the vertical snap points for the OrientedVirtualizingPanel are equidistant from each other.
	/// </summary>
	public bool AreVerticalSnapPointsRegular
	{
		get
		{
			var value = false;

			var orientation = GetPhysicalOrientation();

			if (orientation == Orientation.Vertical)
			{
				value = AreScrollSnapPointsRegular();
			}

			// When the orientation is horizontal, there are no vertical snap points.
			// We simply return FALSE then.

			return value;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetIrregularSnapPoints
	//
	//  Synopsis:
	//    Returns a read-only collection of numbers representing the snap points for
	//    the provided orientation. Returns an empty collection when no snap points are present.
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Returns the set of distances between irregular snap points for a specified orientation and alignment.
	/// </summary>
	/// <param name="orientation">The direction of the requested snap points.</param>
	/// <param name="alignment">The alignment used by the caller when applying the requested snap points.</param>
	/// <returns>The read-only collection of snap point distances.</returns>
	public IReadOnlyList<float>? GetIrregularSnapPoints(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment) =>
		GetIrregularSnapPointsInternal(orientation, alignment);

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetRegularSnapPoints
	//
	//  Synopsis:
	//    Returns an original offset and interval for equidistant snap points for
	//    the provided orientation. Returns 0 when no snap points are present.
	//
	//-------------------------------------------------------------------------

	/// <summary>
	/// Gets the distance between regular snap points for a specified orientation and alignment.
	/// </summary>
	/// <param name="orientation">The direction of the requested snap points.</param>
	/// <param name="alignment">The alignment used by the caller when applying the requested snap points.</param>
	/// <param name="offset">The offset of the first snap point.</param>
	/// <returns>The distance between the equidistant snap points. Returns 0 when no snap points are present.</returns>
	public float GetRegularSnapPoints(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment,
		// The offset of the first snap point.
		out float offset)
	{
		float childDim = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;

		offset = 0.0f;
		// The interval between the regular snap points.
		float pInterval = 0.0f;

		var physicalOrientation = GetPhysicalOrientation();

		if (orientation == physicalOrientation)
		{
			var areScrollSnapPointsRegular = AreScrollSnapPointsRegular();

			if (!areScrollSnapPointsRegular)
			{
				// Accessing the regular snap points while AreScrollSnapPointsRegular is False is not supported.
				throw new InvalidOperationException("The snap points are not regular."); // TODO: Replace with custom error code. Something similar to InvalidOperationException.
			}

			ResetSnapPointKeys();

			GetCommonSnapPointKeys(out lowerMarginSnapPointKey, out upperMarginSnapPointKey);

			var spRealizedChildren = GetRealizedChildren();

			debug_AssertRealizedChildrenEqualVisualChildren();

			for (int childIndex = m_iFirstVisibleChildIndex - m_iBeforeTrail;
				childIndex < m_iFirstVisibleChildIndex + m_iVisibleCount;
				childIndex++)
			{
				var spChild = spRealizedChildren[childIndex];
				if (spChild is not null)
				{
					var childDesiredSize = GetDesiredSize(spChild);

					if (orientation == Orientation.Vertical)
					{
						childDim = (float)childDesiredSize.Height;
					}
					else
					{
						childDim = (float)childDesiredSize.Width;
					}

					switch (alignment)
					{
						case SnapPointsAlignment.Near:
							offset = lowerMarginSnapPointKey;
							break;
						case SnapPointsAlignment.Center:
							// Snap points are centered on the children
							offset = childDim / 2 + lowerMarginSnapPointKey;
							break;
						case SnapPointsAlignment.Far:
							offset = upperMarginSnapPointKey;
							break;
					}

					pInterval = childDim;
					break;
				}
			}

			m_regularSnapPointKey = childDim;
			m_lowerMarginSnapPointKey = lowerMarginSnapPointKey;
			m_upperMarginSnapPointKey = upperMarginSnapPointKey;
			m_bAreSnapPointsKeysHorizontal = (orientation == Orientation.Horizontal);

			// Next snap point change needs to raise a notification
			if (m_bAreSnapPointsKeysHorizontal)
			{
				m_bNotifiedHorizontalSnapPointsChanges = false;
			}
			else
			{
				m_bNotifiedVerticalSnapPointsChanges = false;
			}
		}

		return pInterval;
	}

	/// <summary>
	/// Occurs when the measurements for horizontal snap points change.
	/// </summary>
	public event EventHandler<object> HorizontalSnapPointsChanged
	{
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::add_HorizontalSnapPointsChanged
		//
		//  Synopsis:
		//    Adds an event handler for the HorizontalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		add
		{
			if (m_horizontalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					true /*isForHorizontalSnapPoints*/,
					true /*notifyChanges*/);
			}

			m_horizontalSnapPointsChanged += value;
		}
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::remove_HorizontalSnapPointsChanged
		//
		//  Synopsis:
		//    Removes an event handler for the HorizontalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		remove
		{
			m_horizontalSnapPointsChanged -= value;

			if (m_horizontalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					true /*isForHorizontalSnapPoints*/,
					false /*notifyChanges*/);
			}
		}
	}

	/// <summary>
	/// Occurs when the measurements for vertical snap points change.
	/// </summary>
	public event EventHandler<object> VerticalSnapPointsChanged
	{
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::add_VerticalSnapPointsChanged
		//
		//  Synopsis:
		//    Adds an event handler for the VerticalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		add
		{
			if (m_verticalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					false /*isForHorizontalSnapPoints*/,
					true /*notifyChanges*/);
			}

			m_verticalSnapPointsChanged += value;
		}
		//-------------------------------------------------------------------------
		//
		//  Function:   OrientedVirtualizingPanel::remove_VerticalSnapPointsChanged
		//
		//  Synopsis:
		//    Removes an event handler for the VerticalSnapPointsChanged event.
		//
		//-------------------------------------------------------------------------
		remove
		{
			m_verticalSnapPointsChanged -= value;

			if (m_verticalSnapPointsChanged is null)
			{
				SetSnapPointsChangeNotificationsRequirement(
					false /*isForHorizontalSnapPoints*/,
					false /*notifyChanges*/);
			}
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::AreScrollSnapPointsRegular
	//
	//  Synopsis:
	//    Returns True because the base OrientedVirtualizingPanel's snap points are always equidistant.
	//
	//-------------------------------------------------------------------------
	private protected virtual bool AreScrollSnapPointsRegular() => true;

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnAreScrollSnapPointsRegularChanged
	//
	//  Synopsis:
	//    Called when the AreSnapPointsChanged property changed.
	//
	//-------------------------------------------------------------------------
	private protected virtual void OnAreScrollSnapPointsRegularChanged()
	{
		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

		NotifySnapPointsChanges(spRealizedChildren, nCount);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnHorizontalSnapPointsChanged
	//
	//  Synopsis:
	//    Raises the HorizontalSnapPointsChanged event.
	//
	//-------------------------------------------------------------------------
	private void OnHorizontalSnapPointsChanged()
	{
		// Create the args
		var spArgs = new EventArgs();

		// Raise the event
		m_horizontalSnapPointsChanged?.Invoke(this, spArgs);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::OnVerticalSnapPointsChanged
	//
	//  Synopsis:
	//    Raises the VerticalSnapPointsChanged event.
	//
	//-------------------------------------------------------------------------
	private void OnVerticalSnapPointsChanged()
	{
		// Create the args
		var spArgs = new EventArgs();

		// Raise the event
		m_verticalSnapPointsChanged?.Invoke(this, spArgs);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetRegularSnapPointKeys
	//
	//  Synopsis:
	//    Determines the keys for regular snap points.
	//
	//-------------------------------------------------------------------------
	private protected void GetRegularSnapPointKeys(
		Orientation orientation,
		IList<UIElement>? pRealizedChildren,
		int nCount,
		out float pSnapPointKey,
		out float pLowerMarginSnapPointKey,
		out float pUpperMarginSnapPointKey)
	{
		pSnapPointKey = 0.0f;
		pLowerMarginSnapPointKey = 0.0f;
		pUpperMarginSnapPointKey = 0.0f;

		for (int childIndex = m_iFirstVisibleChildIndex - m_iBeforeTrail;
			childIndex < m_iFirstVisibleChildIndex + m_iVisibleCount;
			childIndex++)
		{
			var spChild = pRealizedChildren![childIndex];
			if (spChild is not null)
			{
				var childDesiredSize = GetDesiredSize(spChild);

				if (orientation == Orientation.Vertical)
				{
					pSnapPointKey = (float)childDesiredSize.Height;
				}
				else
				{
					pSnapPointKey = (float)childDesiredSize.Width;
				}
				break;
			}
		}

		GetCommonSnapPointKeys(out pLowerMarginSnapPointKey, out pUpperMarginSnapPointKey);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::GetCommonSnapPointKeys
	//
	//  Synopsis:
	//    Determines the common keys for regular and irregular snap points.
	//    Those keys are the left/right margins for a horizontal panel,
	//    or the top/bottom margins for a vertical panel.
	//
	//-------------------------------------------------------------------------
	private protected void GetCommonSnapPointKeys(
		out float pLowerMarginSnapPointKey,
		out float pUpperMarginSnapPointKey)
	{
		pLowerMarginSnapPointKey = 0.0f;
		pUpperMarginSnapPointKey = 0.0f;

		var orientation = GetPhysicalOrientation();

		var margins = Margin;
		if (orientation == Orientation.Horizontal)
		{
			pLowerMarginSnapPointKey = (float)margins.Left;
			pUpperMarginSnapPointKey = (float)margins.Right;
		}
		else
		{
			pLowerMarginSnapPointKey = (float)margins.Top;
			pUpperMarginSnapPointKey = (float)margins.Bottom;
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::NotifySnapPointsChanges
	//
	//  Synopsis:
	//    Checks if the snap point keys have changed and a notification needs
	//    to be raised.
	//
	//-------------------------------------------------------------------------
	private protected virtual void NotifySnapPointsChanges(
		IList<UIElement>? pRealizedChildren,
		int nCount)
	{
		float snapPointKey = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;
		var notifyForHorizontalSnapPoints = false;
		var notifyForVerticalSnapPoints = false;

		debug_AssertRealizedChildrenEqualVisualChildren();

		var areScrollSnapPointsRegular = AreScrollSnapPointsRegular();
		var orientation = GetPhysicalOrientation();

		if (orientation == Orientation.Vertical)
		{
			if ((m_regularSnapPointKey != -1.0) &&
				m_bAreSnapPointsKeysHorizontal && m_bNotifyHorizontalSnapPointsChanges)
			{
				// Last computed snap point keys were for horizontal orientation.
				// New orientation is vertical.
				// Consumer wants notifications for horizontal snap points.
				notifyForHorizontalSnapPoints = true;
			}
		}
		else
		{
			if ((m_regularSnapPointKey != -1.0) &&
				!m_bAreSnapPointsKeysHorizontal && m_bNotifyVerticalSnapPointsChanges)
			{
				// Last computed snap point keys were for vertical orientation.
				// New orientation is horizontal.
				// Consumer wants notifications for vertical snap points.
				notifyForVerticalSnapPoints = true;
			}
		}

		if ((m_bNotifyHorizontalSnapPointsChanges && orientation == Orientation.Horizontal &&
			m_bAreSnapPointsKeysHorizontal && !m_bNotifiedHorizontalSnapPointsChanges) ||
			(m_bNotifyVerticalSnapPointsChanges && orientation == Orientation.Vertical &&
			!m_bAreSnapPointsKeysHorizontal && !m_bNotifiedVerticalSnapPointsChanges))
		{
			if (m_regularSnapPointKey != -1.0)
			{
				if (areScrollSnapPointsRegular)
				{
					GetRegularSnapPointKeys(orientation, pRealizedChildren, nCount, out snapPointKey, out lowerMarginSnapPointKey, out upperMarginSnapPointKey);
					if (m_regularSnapPointKey != snapPointKey ||
						m_lowerMarginSnapPointKey != lowerMarginSnapPointKey ||
						m_upperMarginSnapPointKey != upperMarginSnapPointKey)
					{
						if (m_bAreSnapPointsKeysHorizontal)
						{
							notifyForHorizontalSnapPoints = true;
						}
						else
						{
							notifyForVerticalSnapPoints = true;
						}
					}
				}
				else
				{
					if (m_bAreSnapPointsKeysHorizontal)
					{
						notifyForHorizontalSnapPoints = true;
					}
					else
					{
						notifyForVerticalSnapPoints = true;
					}
				}
			}
		}

		if (notifyForHorizontalSnapPoints)
		{
			NotifySnapPointChanges(true /*isForHorizontalSnapPoints*/);
		}

		if (notifyForVerticalSnapPoints)
		{
			NotifySnapPointChanges(false /*isForHorizontalSnapPoints*/);
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::NotifySnapPointChanges
	//
	//  Synopsis:
	//
	//
	//
	//-------------------------------------------------------------------------
	private protected void NotifySnapPointChanges(bool isForHorizontalSnapPoints)
	{
		if ((isForHorizontalSnapPoints && m_bNotifyHorizontalSnapPointsChanges && !m_bNotifiedHorizontalSnapPointsChanges) ||
			(!isForHorizontalSnapPoints && m_bNotifyVerticalSnapPointsChanges && !m_bNotifiedVerticalSnapPointsChanges))
		{
			if (isForHorizontalSnapPoints)
			{
				// Raise HorizontalSnapPointsChanged event.
				m_bNotifiedHorizontalSnapPointsChanges = true;
				OnHorizontalSnapPointsChanged();
			}
			else
			{
				// Raise VerticalSnapPointsChanged event.
				m_bNotifiedVerticalSnapPointsChanges = true;
				OnVerticalSnapPointsChanged();
			}
		}
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::RefreshRegularSnapPointKeys
	//
	//  Synopsis:
	//    Refreshes the m_regularSnapPointKey field based on a single child.
	//    Refreshes also the m_lowerMarginSnapPointKey/m_upperMarginSnapPointKey fields based
	//    on the current margins.
	//
	//-------------------------------------------------------------------------
	private protected void RefreshRegularSnapPointKeys()
	{
		float snapPointKey = 0.0f;
		float lowerMarginSnapPointKey = 0.0f;
		float upperMarginSnapPointKey = 0.0f;

		MUX_ASSERT(AreScrollSnapPointsRegular());

		var orientation = GetPhysicalOrientation();

		ResetSnapPointKeys();

		m_regularSnapPointKey = 0.0f;

		var spRealizedChildren = GetRealizedChildren();
		var nCount = spRealizedChildren.Count;

		debug_AssertRealizedChildrenEqualVisualChildren();

		GetRegularSnapPointKeys(orientation, spRealizedChildren, nCount, out snapPointKey, out lowerMarginSnapPointKey, out upperMarginSnapPointKey);

		m_bAreSnapPointsKeysHorizontal = (orientation == Orientation.Horizontal);
		m_regularSnapPointKey = snapPointKey;
		m_lowerMarginSnapPointKey = lowerMarginSnapPointKey;
		m_upperMarginSnapPointKey = upperMarginSnapPointKey;
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::ResetSnapPointKeys
	//
	//  Synopsis:
	//    Resets regular snap point keys.
	//
	//-------------------------------------------------------------------------
	private protected virtual void ResetSnapPointKeys()
	{
		m_regularSnapPointKey = -1.0f;
		m_lowerMarginSnapPointKey = 0;
		m_upperMarginSnapPointKey = 0;
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   OrientedVirtualizingPanel::SetSnapPointsChangeNotificationsRequirement
	//
	//  Synopsis:
	//    Determines whether the OrientedVirtualizingPanel must call NotifySnapPointsChanged
	//    when snap points change or not.
	//
	//-------------------------------------------------------------------------
	private protected virtual void SetSnapPointsChangeNotificationsRequirement(
		bool isForHorizontalSnapPoints,
		bool notifyChanges)
	{
		var orientation = GetPhysicalOrientation();
		if (isForHorizontalSnapPoints)
		{
			m_bNotifyHorizontalSnapPointsChanges = notifyChanges;
			if (orientation == Orientation.Horizontal && notifyChanges)
			{
				RefreshRegularSnapPointKeys();
				m_bNotifiedHorizontalSnapPointsChanges = false;
			}
		}
		else
		{
			m_bNotifyVerticalSnapPointsChanges = notifyChanges;
			if (orientation == Orientation.Vertical && notifyChanges)
			{
				RefreshRegularSnapPointKeys();
				m_bNotifiedVerticalSnapPointsChanges = false;
			}
		}
	}

	// TODO Uno: IManipulationDataProvider does not exist, so nothing calls the next few members yet.
	internal void UpdateInManipulation(
		bool isInManipulation,
		bool isInLiveTree,
		double nonVirtualizingOffset)
	{
		m_bInManipulation = isInManipulation;

		if (isInLiveTree)
		{
			m_bNotifyLayoutRefresh = true;
			InvalidateMeasure();

			if (!isInManipulation)
			{
				IsIgnoringTransitions = true;

				// Since InvalidateMeasure() is skipped when IsInDirectManipulationZoom returns True,
				// the non virtualized offset may not have been updated during the manipulation.
				// This call will push the offset at the end of the manipulation based on the final extent.
				SetNonVirtualizingOffset(nonVirtualizingOffset);

				// force layout to occur synchronously so that the IsIgnoringTransitions flag takes hold
				// this will force layout all the full visual tree, but one would expect not much to be dirty
				// when exiting DM.
				UpdateLayout();    // will reset the isIgnoring flag
			}
		}
	}

	// Updates the zoom factor
	internal void SetZoomFactor(float newZoomFactor)
	{
		if (m_fZoomFactor != newZoomFactor)
		{
			m_fZoomFactor = newZoomFactor;

			var bIsInDMZoom = IsInDirectManipulationZoom();
			if (!bIsInDMZoom)
			{
				InvalidateMeasure();

				// In vsp, a zoom will trigger layout which will trigger unwanted transitions
				IsIgnoringTransitions = true;
			}
		}
	}

	// Gets the scrolling extent in pixels even for logical scrolling scenarios.
	internal double ComputePixelExtent(bool ignoreZoomFactor)
	{
		var zoomFactor = 1.0f;

		if (!ignoreZoomFactor)
		{
			zoomFactor = GetZoomFactor();
			MUX_ASSERT(zoomFactor == m_fZoomFactor);
		}

		// Return the estimated total dimension of unrealized items + dimension of all realized ones.
		var extent = 0.0;

		// Get total dimension of realized children
		ComputeTotalRealizedChildrenDimension(out var cumulatedChildDim, out var nLineCount);

		if (nLineCount > 0)
		{
			// safeguard for subtraction underflow as both m_lineCount & nLineCount are UINT
			if (m_lineCount >= nLineCount)
			{
				extent = (double)(cumulatedChildDim + cumulatedChildDim / nLineCount * (m_lineCount - nLineCount));
			}
			else
			{
				// If measure have not happened at this point after adding / removing items,
				// m_lineCount can go lesser than nLineCount as m_lineCount only gets set during measure,
				// We only need to consider cumulatedChildDim in that case. A measure would be happening at a later point
				// which should give the correct extent value.
				extent = cumulatedChildDim;
			}
			extent = extent * zoomFactor;
		}

		return extent;
	}

	// Gets the offset in pixels even for logical scrolling scenarios.
	internal double ComputePixelOffset(bool isForHorizontalOrientation) =>
		ComputePixelOffset(isForHorizontalOrientation, false /*bUseInputLogicalOffset*/, 0);

	// Gets the logical offset given a pixel delta.
	internal double ComputeLogicalOffset(
		bool isForHorizontalOrientation,
		ref double pixelDelta)
	{
		if (isForHorizontalOrientation)
		{
			return TranslateHorizontalPixelDeltaToOffset(ref pixelDelta);
		}
		else
		{
			return TranslateVerticalPixelDeltaToOffset(ref pixelDelta);
		}
	}

	// Computes the total dimension of all realized children
	private protected virtual void ComputeTotalRealizedChildrenDimension(
		out float cumulatedChildDim,
		out int nlineCount)
	{
		var offsetItemCount = 0;

		cumulatedChildDim = 0.0f;

		var orientation = GetPhysicalOrientation();

		var spRealizedChildren = GetRealizedChildren();
		nlineCount = spRealizedChildren.Count;

		// when the last line has less items than m_itemsPerLine, cumulatedChildDim needs to be adjusted.
		offsetItemCount = nlineCount % m_itemsPerLine;

		if (nlineCount > 0)
		{
			for (var childIndex = 0; childIndex < nlineCount; childIndex++)
			{
				var spChild = spRealizedChildren[childIndex];
				if (spChild is not null)
				{
					var childDesiredSize = GetDesiredSize(spChild);

					if (orientation == Orientation.Horizontal)
					{
						cumulatedChildDim += (float)childDesiredSize.Width;
					}
					else
					{
						cumulatedChildDim += (float)childDesiredSize.Height;
					}
				}
			}
		}

		// if the last line has less items than m_itemsPerCount, add the dimension for those items in cumulatedChildDim
		if (offsetItemCount > 0)
		{
			cumulatedChildDim += (m_itemsPerLine - offsetItemCount) * cumulatedChildDim / nlineCount;
		}

		// use ceil to get line count, when last line has less items, it should return correct nLineCount
		nlineCount = (int)Math.Ceiling((float)nlineCount / (float)m_itemsPerLine);
		cumulatedChildDim = cumulatedChildDim / m_itemsPerLine;
	}

	// Computes the estimated dimension of the unrealized children ahead of the realized ones.
	private protected virtual float ComputeUnrealizedChildrenEstimatedDimension()
	{
		var dimension = 0.0f;

		// calculate before trail lines from m_iBeforeTrail
		var beforeTrailLines = m_iBeforeTrail / m_itemsPerLine;
		if (m_iVisibleStart - beforeTrailLines > 0)
		{
			ComputeTotalRealizedChildrenDimension(out var cumulatedChildDim, out var nLineCount);
			if (nLineCount > 0)
			{
				dimension = (m_iVisibleStart - beforeTrailLines) * cumulatedChildDim / nLineCount;
			}
		}

		return dimension;
	}

	private protected virtual IReadOnlyList<float>? GetIrregularSnapPointsInternal(
		// The direction of the requested snap points.
		Orientation orientation,
		// The alignment used by the caller when applying the requested snap points.
		SnapPointsAlignment alignment) => null;

	Orientation IOrientedPanel.LogicalOrientation => GetLogicalOrientation();

	Orientation IOrientedPanel.PhysicalOrientation => GetPhysicalOrientation();

#if HAS_UNO
	internal override Orientation? PhysicalOrientation => GetPhysicalOrientation();
#endif

	// Logical Orientation override
	private protected virtual Orientation GetLogicalOrientation() => Orientation.Vertical;

	// Physical Orientation override
	private protected virtual Orientation GetPhysicalOrientation() => Orientation.Vertical;

	ElementInfo IItemLookupPanel.GetClosestElementInfo(Point position) => GetClosestElementInfo(position);

	// Get the closest element information to the point.
	private protected virtual ElementInfo GetClosestElementInfo(Point position)
	{
		ElementInfo returnValue = default;

		returnValue.m_childIndex = -1;
		returnValue.m_childIsHeader = false;

		return returnValue;
	}

	int IItemLookupPanel.GetInsertionIndex(Point position) => GetInsertionIndex(position);

	// Get the index where an item should be inserted if it were dropped at
	// the given position.  This will be used by live reordering.
	private protected virtual int GetInsertionIndex(Point position) => -1;

	void IItemLookupPanel.IsLayoutBoundary(
		int index,
		out bool isLeftBoundary,
		out bool isTopBoundary,
		out bool isRightBoundary,
		out bool isBottomBoundary) =>
		IsLayoutBoundary(index, out isLeftBoundary, out isTopBoundary, out isRightBoundary, out isBottomBoundary);

	// Gets a series of BOOLEAN values indicating whether a given index is
	// positioned on the leftmost, topmost, rightmost, or bottommost
	// edges of the layout.  This can be useful for both determining whether
	// to tilt items at the edges of rows or columns as well as providing
	// data for portal animations.
	private protected virtual void IsLayoutBoundary(
		int index,
		out bool isLeftBoundary,
		out bool isTopBoundary,
		out bool isRightBoundary,
		out bool isBottomBoundary)
	{
		isLeftBoundary = false;
		isTopBoundary = false;
		isRightBoundary = false;
		isBottomBoundary = false;
	}

	Rect IItemLookupPanel.GetItemsBounds() => m_arrangedItemsRect;

	// Get the indexes where an item should be inserted if it were dropped at
	// the given position
	/// <summary>
	/// Returns the index values of the items that the specified point is between.
	/// </summary>
	/// <param name="position">The point for which to get insertion indexes.</param>
	/// <param name="first">The index of the item before the specified point.</param>
	/// <param name="second">The index of the item after the specified point.</param>
	public void GetInsertionIndexes(
		Point position,
		out int first,
		out int second)
	{
		bool firstCheck;
		bool secondCheck;

		first = -1;
		second = -1;

		var insertionIndex = GetInsertionIndex(position);
		IsLayoutBoundary(insertionIndex, out var isLeftBoundary, out var isTopBoundary, out var isRightBoundary, out var isBottomBoundary);

		first = insertionIndex - 1;
		second = insertionIndex;

		var orientation = GetPhysicalOrientation();
		if (orientation == Orientation.Vertical)
		{
			firstCheck = isTopBoundary;
			secondCheck = isBottomBoundary;
		}
		else
		{
			firstCheck = isLeftBoundary;
			secondCheck = isRightBoundary;
		}

		// make sure we're not at the edges of the panel
		if (firstCheck)
		{
			first = -1;
		}
		else if (secondCheck)
		{
			second = -1;
		}
	}

	int IPaginatedPanel.GetLastItemIndexInViewport(ScrollViewer scrollViewer) => GetLastItemIndexInViewport(scrollViewer);

	//------------------------------------------------------------------------
	//
	//  Synopsis:
	//      Gets the index of the last element visible in the viewport
	//
	//------------------------------------------------------------------------
	private protected virtual int GetLastItemIndexInViewport(ScrollViewer scrollViewer)
	{
		// m_iVisibleCount contains items which are visible + AfterTrail items, it doesn't contain before trail items
		return m_iVisibleStart * m_itemsPerLine                  // Index of first visible item
			+ (m_iVisibleCount - m_iAfterTrail)                  // Number of visible items after post cache
			- 1;                                                 // First visible item gets included twice
	}

	double IPaginatedPanel.GetItemsPerPage(ScrollViewer scrollViewer) => GetItemsPerPage(scrollViewer);

	//------------------------------------------------------------------------
	//
	//  Synopsis:
	//      Calculates items per page based on the current viewport size.
	//
	//------------------------------------------------------------------------
	private protected virtual double GetItemsPerPage(ScrollViewer scrollViewer)
	{
		// m_iVisibleCount contains items which are visible + AfterTrail items, it doesn't contain before trail items
		return m_iVisibleCount                                   // Number of visible items including post cache
			- m_iAfterTrail;                                     // post cache items
	}

	private protected bool IsHorizontal()
	{
		var orientation = GetPhysicalOrientation();
		return orientation == Orientation.Horizontal;
	}

	private protected float GetZoomFactor()
	{
		// TODO Uno: Missing Uno equivalent (IScrollOwner), so the zoom factor is always 1.
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spScrollOwner));
		// if (spScrollOwner)
		// {
		//     IFC(spScrollOwner->get_ZoomFactorImpl(zoomFactor));
		// }
		return 1.0f;
	}

	private protected bool IsInDirectManipulationZoom()
	{
		var bIsInDirectManipulationZoom = false;

		// TODO Uno: Missing Uno equivalent (IScrollOwner).
		// Original C++:
		// IFC(m_ScrollData.get_ScrollOwner(&spScrollOwner));
		// if (spScrollOwner)
		// {
		//     IFC(spScrollOwner->IsInDirectManipulationZoom(bIsInDirectManipulationZoom));
		// }

		return bIsInDirectManipulationZoom;
	}

	private protected void RaiseVirtualizedCollectionUpdatedEvent(Rect contentBounds)
	{
		// TODO Uno: VirtualizedCollectionUpdatedInfo is an ETW event.
		// Original C++:
		// if (EventEnabledVirtualizedCollectionUpdatedInfo())
		// {
		//     ctl::ComPtr<IScrollOwner> spOuterOwner;
		//     IFC(m_ScrollData.get_ScrollOwner(&spOuterOwner));
		//     if (spOuterOwner)
		//     {
		//         ctl::ComPtr<IScrollInfo> spScrollInfo;
		//         IFC(spOuterOwner.As(&spScrollInfo));
		//         if (spScrollInfo)
		//         {
		//             ctl::ComPtr<IScrollOwner> spInnerOwner;
		//             IFC(spScrollInfo->get_ScrollOwner(&spInnerOwner));
		//             if (spInnerOwner)
		//             {
		//                 ctl::ComPtr<IScrollViewer> spScrollViewer;
		//                 IFC(spInnerOwner.As(&spScrollViewer));
		//                 if (spScrollViewer)
		//                 {
		//                     DOUBLE viewportWidth = 0;
		//                     DOUBLE viewportHeight = 0;
		//                     DOUBLE extentWidth = 0;
		//                     DOUBLE extentHeight = 0;
		//
		//                     IFC(spScrollViewer.Cast<ScrollViewer>()->ComputePixelViewportWidth(NULL, FALSE, &viewportWidth));
		//                     IFC(spScrollViewer.Cast<ScrollViewer>()->ComputePixelViewportHeight(NULL, FALSE, &viewportHeight));
		//                     IFC(spScrollViewer.Cast<ScrollViewer>()->ComputePixelExtentWidth(&extentWidth));
		//                     IFC(spScrollViewer.Cast<ScrollViewer>()->ComputePixelExtentHeight(&extentHeight));
		//
		//                     TraceVirtualizedCollectionUpdatedInfo(
		//                         (UINT64)spScrollViewer.Cast<ScrollViewer>()->GetHandle(),
		//                         DoubleUtil::IsPositiveInfinity(contentBounds.X) ? 0 : contentBounds.X,
		//                         DoubleUtil::IsPositiveInfinity(contentBounds.Y) ? 0 : contentBounds.Y,
		//                         contentBounds.Width,
		//                         contentBounds.Height,
		//                         static_cast<FLOAT>(viewportWidth),
		//                         static_cast<FLOAT>(viewportHeight),
		//                         static_cast<FLOAT>(extentWidth),
		//                         static_cast<FLOAT>(extentHeight),
		//                         FALSE
		//                         );
		//                 }
		//             }
		//         }
		//     }
		// }
	}

	// Updates the non-virtualized offset irrespective of the extent, before the coming MeasureOverride
	// execution updates the extent based on the new zoom factor.
	private void SetNonVirtualizingOffset(double offset)
	{
		MUX_ASSERT(!m_bInMeasure);
		MUX_ASSERT(!m_bItemBasedScrolling);

		if (offset < 0.0f)
		{
			return;
		}

		var orientation = GetPhysicalOrientation();
		if (orientation == Orientation.Horizontal)
		{
			m_ScrollData.OffsetY = offset;
		}
		else
		{
			m_ScrollData.OffsetX = offset;
		}
	}

	// Since we don't disconnect/distroy the containers, there may be extra visual child/container
	// where there is no associated items. These containers are arranged outside view
	private protected void ArrangeExtraContainers(
		// is Horizontal Orientation
		bool isHorizontal)
	{
		var realizedIndex = 0;
		Rect extraChild = new(0, 0, 0, 0);

#if DEBUG
		var extraContainerCount = 0;
#endif

		var spChildren = Children;
		var nVisualCount = spChildren.Count;

		if (nVisualCount > 0)
		{
			var spRealizedChildren = GetRealizedChildren();
			var nRealizedCount = spRealizedChildren.Count;
			MUX_ASSERT(nRealizedCount <= nVisualCount, "Realized children are more than visual children");

			if (nRealizedCount < nVisualCount)
			{
				for (var i = 0; i < nVisualCount; i++)
				{
					UIElement? spRealizedChild = null;

					var spVisualChild = spChildren[i];
					if (nRealizedCount > realizedIndex)
					{
						spRealizedChild = spRealizedChildren[realizedIndex];
					}

					if (spVisualChild == spRealizedChild)
					{
						realizedIndex++;
					}
					else
					{
						var childDesiredSize = spVisualChild.DesiredSize;

						// Arranging elements at the FLT_MAX could cause issues with
						// graphics stack. For e.g. anything greater than 1<<21 may cause
						// issues with D2D glyph computations. Hence we arrange the extra child at a
						// large offset but not at FLT_MAX.
						if (isHorizontal)
						{
							extraChild.Y = ExtraContainerArrangeOffset;
						}
						else
						{
							extraChild.X = ExtraContainerArrangeOffset;
						}

						extraChild.Height = childDesiredSize.Height;
						extraChild.Width = childDesiredSize.Width;
						// Turn off layout transitions
						CoreImports.UIElement_SetIsEntering(spVisualChild, false);
						CoreImports.UIElement_SetCurrentTransitionLocation(spVisualChild, (float)extraChild.X, (float)extraChild.Y, (float)extraChild.Width, (float)extraChild.Height);
						spVisualChild.Arrange(extraChild);
#if DEBUG
						extraContainerCount++;
#endif
					}
				}
			}
		}

#if OVP_DEBUG
		if (extraContainerCount > 0)
		{
			Debug.WriteLine($"extraContainerCount: {extraContainerCount}");
		}
#endif
	}

	internal Size GetSizeOfFirstVisibleChild()
	{
		Size size = default;

		var spRealizedChildren = GetRealizedChildren();
		if (spRealizedChildren is not null)
		{
			var nRealizedCount = spRealizedChildren.Count;
			if (nRealizedCount > 0 && m_iFirstVisibleChildIndex >= 0 && m_iFirstVisibleChildIndex < nRealizedCount)
			{
				var spRealizedChild = spRealizedChildren[m_iFirstVisibleChildIndex];
				size = spRealizedChild.DesiredSize;
			}
		}

		return size;
	}
}
