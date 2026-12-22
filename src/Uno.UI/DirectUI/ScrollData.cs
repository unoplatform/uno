// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ScrollData.h, ScrollData.cpp, commit 502893e0a

// Belongs in src/Uno.UI/DirectUI.

#nullable enable

using System;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DirectUI;

// Simple struct to track scroll offsets in the ScrollData.
internal struct ScrollVector
{
	public double X;
	public double Y;
}

// Representation of a ScrollContentPresenter's state.
internal sealed class ScrollData
{
	// Whether the view can be scrolled horizontally.
	public bool m_canHorizontallyScroll;

	// Whether the view can be scrolled vertically.
	public bool m_canVerticallyScroll;

	// Minimal value of scroll offset of content.
	public ScrollVector m_MinOffset;

	// Computed offset based on _offset set by the IScrollInfo methods.  Set
	// at the end of a successful Measure pass.  This is the offset used by
	// Arrange and exposed externally.  Thus an offset set by PageDown via
	// IScrollInfo isn't reflected publicly (e.g. via the VerticalOffset
	// property) until a Measure pass.
	public ScrollVector m_ComputedOffset;

	public ScrollVector m_ArrangedOffset;

	// ViewportSize is in {pixels x items} (or vice-versa).
	public Size m_viewport;

	// Extent is the total number of children (logical dimension) or
	// physical size
	public Size m_extent;

	// Hold onto the maximum desired size to avoid re-laying out the parent
	// ScrollViewer.
	public Size m_MaxDesiredSize;

	// TODO Uno: IScrollOwner does not exist, so there is no owner to store or notify.
	// Original C++:
	// // The ScrollViewer whose state is represented by this data.
	// ctl::WeakRefPtr m_wrScrollOwner;

	// Scroll offset of content.  Positive corresponds to a visually upward
	// offset.  Set by methods like LineUp, PageDown, etc.
	// Private field to ensure the put_OffsetX/put_OffsetY setters are
	// consistently used so no ScrollViewer.ViewChanging notification is missed.
	private ScrollVector m_Offset;

	// Creates a new instance of the ScrollData class.
	public ScrollData()
	{
		ClearLayout();
	}

	// Clears layout generated data.  It does not clear m_wrScrollOwner, because
	// unless resetting due to a m_wrScrollOwner change, we won't get reattached.
	public void ClearLayout()
	{
		Size emptySize = default;
		ScrollVector emptyVector = default;
		m_viewport = m_extent = m_MaxDesiredSize = emptySize;
		m_Offset = m_MinOffset = m_ComputedOffset = m_ArrangedOffset = emptyVector;
	}

	// Records a request for a new horizontal and vertical offset,
	// and notifies the scroll owner of this request.
	public ScrollVector Offset
	{
		get => m_Offset;
		// TODO Uno: NotifyHorizontalOffsetChanging/NotifyVerticalOffsetChanging need IScrollOwner.
		set => m_Offset = value;
	}

	// Records a request for a new horizontal offset,
	// and notifies the scroll owner of this request.
	public double OffsetX
	{
		get => m_Offset.X;
		// TODO Uno: NotifyHorizontalOffsetChanging needs IScrollOwner.
		set => m_Offset.X = value;
	}

	// Records a request for a new vertical offset,
	// and notifies the scroll owner of this request.
	public double OffsetY
	{
		get => m_Offset.Y;
		// TODO Uno: NotifyVerticalOffsetChanging needs IScrollOwner.
		set => m_Offset.Y = value;
	}
}

internal sealed class OffsetMemento
{
	private double? m_pStateDelta;
	private double? m_pStateUnusedDelta;
	private double? m_pStateCurrentOffset;
	private double? m_pStateRequestedOffset;
	private readonly Orientation m_Orientation;
	private readonly int m_nRealizedItemsCount;
	private readonly int m_nVisualItemsCount;
	private readonly ScrollVector m_ComputedOffset;
	private readonly ScrollVector m_ArrangedOffset;
	private readonly Size m_MaxDesiredSize;

	public OffsetMemento(
		Orientation orientation,
		int realizedChildrenCount,
		int visualChildrenCount,
		ScrollData scrollData)
	{
		m_Orientation = orientation;
		m_nRealizedItemsCount = realizedChildrenCount;
		m_nVisualItemsCount = visualChildrenCount;
		m_ComputedOffset = scrollData.m_ComputedOffset;
		m_ArrangedOffset = scrollData.m_ArrangedOffset;
		m_MaxDesiredSize = scrollData.m_MaxDesiredSize;
	}

	public double Delta
	{
		get => m_pStateDelta ?? 0.0;
		set => SetOnce(ref m_pStateDelta, value);
	}

	public double UnusedDelta
	{
		get => m_pStateUnusedDelta ?? 0.0;
		set => SetOnce(ref m_pStateUnusedDelta, value);
	}

	public double CurrentOffset
	{
		get => m_pStateCurrentOffset ?? 0.0;
		set => SetOnce(ref m_pStateCurrentOffset, value);
	}

	public double RequestedOffset
	{
		get => m_pStateRequestedOffset ?? 0.0;
		set => SetOnce(ref m_pStateRequestedOffset, value);
	}

	public bool Equals(OffsetMemento? pOffsetMemento)
	{
		if (pOffsetMemento is null)
		{
			return false;
		}

		return pOffsetMemento.m_Orientation == m_Orientation &&
			pOffsetMemento.m_nRealizedItemsCount == m_nRealizedItemsCount &&
			pOffsetMemento.m_nVisualItemsCount == m_nVisualItemsCount &&
			pOffsetMemento.m_MaxDesiredSize.Height == m_MaxDesiredSize.Height &&
			pOffsetMemento.m_MaxDesiredSize.Width == m_MaxDesiredSize.Width &&
			(pOffsetMemento.m_Orientation == Orientation.Horizontal ?
			pOffsetMemento.m_ComputedOffset.X == m_ComputedOffset.X :
			pOffsetMemento.m_ComputedOffset.Y == m_ComputedOffset.Y) &&
			(pOffsetMemento.m_Orientation == Orientation.Horizontal ?
			pOffsetMemento.m_ArrangedOffset.X == m_ArrangedOffset.X :
			pOffsetMemento.m_ArrangedOffset.Y == m_ArrangedOffset.Y);
	}

	private static void SetOnce(ref double? field, double value)
	{
		if (field is not null)
		{
			throw new InvalidOperationException();
		}

		field = value;
	}
}
