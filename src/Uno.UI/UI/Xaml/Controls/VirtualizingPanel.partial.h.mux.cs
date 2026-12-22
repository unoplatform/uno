// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VirtualizingPanel_Partial.h, commit 502893e0a

#nullable enable

using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

// Represents a VirtualizingPanel.
//
partial class VirtualizingPanel
{
	// Virtual methods.
	internal virtual void ScrollIntoView(
		uint index,
		bool isGroupItemIndex,
		ScrollIntoViewAlignment alignment)
	{
	}

	// The method is being accessed from GetDesiredItemWidth\GetDesiredItemHeight of FlipView

	// During first measure of FlipView we have to know the Layout size which we are passing to
	// FlipView items. If we don't pass it then the Virtualizing panel might realize all items
	// which breaks virtualization.
	internal Size GetMeasureAvailableSize() => m_LastSetAvailableSize;

	internal int GetItemsHostValidatedTick() => m_itemsHostValidatedTick;
	internal void SetItemsHostValidatedTick(int tick) => m_itemsHostValidatedTick = tick;

	// Public for Selector class.
	internal const float ExtraContainerArrangeOffset = 50000.0f;  // The offset at which off screen elements are arranged.

	private DispatcherTimer? m_tpFillBuffersTimer;
	private bool m_bGeneratorHooked;

	private int m_itemsHostValidatedTick;

	private protected bool m_isGeneratingNewContainers;

	// Used to keep track of available size sent during last Measure pass.
	// This value is used to calculate how many items should be generated when new items get added.
	private protected Size m_LastSetAvailableSize;

	// This value is used to generate and measure containers when new items get added/replaced.
	private protected Size m_LastSetChildLayoutSlotSize;

	// Tracks if items should be measure in buffers.
	// Used for perf optimization for startup.
	private protected bool m_bShouldMeasureBuffers;

	private protected int m_IndexToEnsureInView = -1;                        // index of item which is below currently realized items and needs to be scrolled into view.
}
