// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference OrientedVirtualizingPanel_Partial.h, commit 502893e0a

#nullable enable

using System;
using System.Collections.Generic;
using DirectUI;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls.Primitives;

//  Abstract:
//      Represents a OrientedVirtualizingPanel.
//      It is a base class for VirtualizingStackPanel and WrapGrid
//      Responsibilities:
//      - Scrolling (Implements IScrollInfo)
//      - Generating containers, clearing them, reclycling themainers which are focused
//        or visible. Also it recuses the containers for better performance
//      - Generates only those cont
//      - Insert, add, remove containers
//      - Implements IOrientedPanel interface for logical and physical Orientation
partial class OrientedVirtualizingPanel
{
	private protected OffsetMemento? m_pTranslatedOffsetState;

	// Scrolling and virtualization data.  Only used when this is the scrolling panel (IsScrolling is true).
	// When OVP is in pixel mode _scrollData is in units of pixels.  Otherwise the units are logical.
	private protected readonly ScrollData m_ScrollData = new();

	// Screen Height is 800 pix. We will use this value for vertical and horizontal (in case when app in in horizontal mode.
	// We don't have reliable way to get this values from RootVisual is always in 800x480 size no matter what orientation is.
	// In case when plugin shows splash screen we got 0x0 as actual size of RootVisual
	private protected double m_dPrecacheWindowSize;
	private protected double m_dPrecacheBeforeTrailSize;
	private protected double m_dPrecacheAfterTrailSize;

	private protected bool m_bInMeasure;

	private protected Rect m_arrangedItemsRect;

	// Allow item based scrolling
	private protected bool m_bItemBasedScrolling;

	private protected int m_iVisibleStart;                  // index of of the first visible data item
	private protected int m_iVisibleCount;                  // count of the number of data items visible in the viewport
	private protected int m_nItemsCount;                    // count of te data items during measure of VSP
	private protected int m_iCacheStart;                    // index of the first data item in the container cache.  This is always <= _visibleStart

	// UIElement collection index of the first visible child container.  This is NOT the data item index. If the first visible container
	// is the 3rd child in the visual tree and contains data item 312, _firstVisibleChildIndex will be 2, while _visibleStart is 312.
	// This is useful because could be several live containers in the collection offscreen (maybe we cleaned up lazily, they couldn't be virtualized, etc).
	// This actually maps directly to realized containers inside the Generator.  It's the index of the first visible realized container.
	// Note that when RecyclingMode is active this is the index into the _realizedChildren collection, not the Children collection.
	private protected int m_iFirstVisibleChildIndex;

	// Cleanup
	private protected int m_iBeforeTrail;
	private protected int m_iAfterTrail;

	// Items per line
	// in case of stack panel, this will be always 1
	// while in case of wrap grid, this will be set by WrapGrid
	// This is basically the number of rows if scroll side is Horizontal
	private protected int m_itemsPerLine;

	// Number of lines in grid
	// This is basically the number of columns if scroll side is Horizontal
	// else it will be number of rows
	private protected int m_lineCount;

	// Virtualization state
	private protected VirtualizationMode m_VirtualizationMode;

	private protected bool m_bIsVirtualizing;

	// Used by the Recycling mode to maintain the list of actual realized children (a realized child is one that the ItemContainerGenerator has
	// generated).  We need a mapping between children in the UIElementCollection and realized containers in the generator.  In standard virtualization
	// mode these lists are identical; in recycling mode they are not. When a container is recycled the Generator removes it from its realized list, but
	// for perf reasons the panel keeps these containers in its UIElement collection.  This list is the actual realized children -- i.e. the InternalChildren
	// list minus all recycled containers.
	private protected IList<UIElement>? m_tpRealizedChildren;

	private protected bool m_bInManipulation;                        // True when a DirectManipulation manip is in progress
	private protected bool m_bNotifyLayoutRefresh;                   // True when m_bInManipulation is changed and the next ArrangeOverride needs to call IScrollOwner::NotifyLayoutRefreshed
	private protected bool m_bNotifyHorizontalSnapPointsChanges;     // True when NotifySnapPointsChanged needs to be called when horizontal snap points change
	private protected bool m_bNotifyVerticalSnapPointsChanges;       // True when NotifySnapPointsChanged needs to be called when vertical snap points change
	private protected bool m_bNotifiedHorizontalSnapPointsChanges;   // True when NotifySnapPointsChanged was already called once and horizontal snap points have not been accessed since
	private protected bool m_bNotifiedVerticalSnapPointsChanges;     // True when NotifySnapPointsChanged was already called once and vertical snap points have not been accessed since
	private protected bool m_bAreSnapPointsKeysHorizontal;           // True when the snap point keys are for horizontal snap points
	private protected float m_lowerMarginSnapPointKey;               // Top/left margin dimension used to compute regular and irregular snap points
	private protected float m_upperMarginSnapPointKey;               // Bottom/right margin dimension used to compute regular and irregular snap points
	private protected float m_irregularSnapPointKeysOffset;          // Dimension of the unrealized children ahead of the realized children ones
	private protected float m_regularSnapPointKey;                   // Unique identifier for regular snap points (independent of snap point alignment)
	private protected int m_cIrregularSnapPointKeys;                 // Number of irregular snap point keys

	// this field will be used later as we finish discovering all scenarios where we need to propagate new zoom factor.
	// IScrollOwner.GetZoomFactor API will go away. And for now we use result from that API with ASSERT comparing with the field.
	private protected float m_fZoomFactor;                           // Zoom factor from SetZoomFactor

	// Event sources
	private EventHandler<object>? m_horizontalSnapPointsChanged;
	private EventHandler<object>? m_verticalSnapPointsChanged;

	internal int GetFirstCacheIndex() => m_nItemsCount == 0 ? -1 : m_iCacheStart;

	internal int GetLastCacheIndex() => m_nItemsCount == 0 ? -1 : Math.Max(0, m_iCacheStart + m_iBeforeTrail + m_iVisibleCount - 1);

	private protected bool InRecyclingMode() => m_VirtualizationMode == VirtualizationMode.Recycling;

	private protected virtual void MeasureChildForItemsChanged(UIElement pChild)
	{
	}
}
