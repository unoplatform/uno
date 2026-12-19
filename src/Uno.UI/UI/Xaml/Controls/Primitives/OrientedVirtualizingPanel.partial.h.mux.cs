// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// MUX Reference OrientedVirtualizingPanel_Partial.h, tag winui3/release/2.7.0

#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class OrientedVirtualizingPanel
{
	// TODO Uno: NOT PORTED - scrolling, virtualization and container generation members.
	// The snap points read the next three, but only measuring (not ported) updates them.

	private protected int m_iVisibleCount;                  // count of the number of data items visible in the viewport

	// UIElement collection index of the first visible child container.  This is NOT the data item index. If the first visible container
	// is the 3rd child in the visual tree and contains data item 312, _firstVisibleChildIndex will be 2, while _visibleStart is 312.
	// This is useful because could be several live containers in the collection offscreen (maybe we cleaned up lazily, they couldn't be virtualized, etc).
	// This actually maps directly to realized containers inside the Generator.  It's the index of the first visible realized container.
	// Note that when RecyclingMode is active this is the index into the _realizedChildren collection, not the Children collection.
	private protected int m_iFirstVisibleChildIndex;

	// Cleanup
	private protected int m_iBeforeTrail;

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

	// Event sources
	private EventHandler<object>? m_horizontalSnapPointsChanged;
	private EventHandler<object>? m_verticalSnapPointsChanged;
}
