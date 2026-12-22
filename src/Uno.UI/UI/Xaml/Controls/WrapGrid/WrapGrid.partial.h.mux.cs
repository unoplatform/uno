// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference WrapGrid_Partial.h, commit 502893e0a

#nullable enable

using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

//  Abstract:
//      WrapGrid provides the default layout experience for the GridView
//      control. By default this is UI virtualized, it generates only those
//      containers which are being visible or focused
partial class WrapGrid
{
	// ItemSize
	// This is calculated ItemSize using ItemWidth/ItemHeight and first child's Desired Size
	private Size m_itemSize;

	// Starting size
	// The extra spaces on TopLeft in the case when number of items are less then the WrapGrid Size and
	// HorizontalChildrenAlignment=Right or VerticalChildrenAlignment=Bottom
	private Size m_startingSize;

	// Justification size
	// The extra spaces around all items in the case when number of items are less then the WrapGrid Size and
	// HorizontalChildrenAlignment=Center or VerticalChildrenAlignment=Center
	private Size m_justificationSize;

	// position from which new items still start transitioning in
	private Point m_newItemsStartPosition;

	// number of lines to cache
	private int m_preCacheLines;

	// whether to compute ItemSize or not
	// m_itemSize, m_itemsPerLine, m_lineCount will be compute on first time
	// It will be measured again when dataSource, alignment, ItemWidth, ItemHeight is changed.
	private bool m_bShouldComputeItemSize;

	// The most recent size at which we arranged.
	// In data virtualization scenarios when we load items async, we need to know how many items can be loaded per page.
	private Size m_lastArrangeSize;

	// a wrapgrid is able to portal (AddDeleteTransition)
	internal bool IsPortallingSupported() => true;
}
