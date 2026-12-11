// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBoxItem_Partial.h, tag winui3/release/2.7.2, commit 1b5b1a0c

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

partial class ListBoxItem
{
	internal void SetExpectingGotFocusEventFromParentInteraction(bool expectingGotFocus)
		=> m_expectingGotFocusEventFromParentInteraction = expectingGotFocus;

	// Item pressed
	private bool m_bIsPressed;

	// Flag indicating that we expect to receive and handle a GotFocus event coming from the
	// parent ListBox calling Focus() on this ListBoxItem.
	private bool m_expectingGotFocusEventFromParentInteraction;

	// On pointer released we perform some actions depending on control. We decide to whether to perform them
	// depending on some parameters including but not limited to whether released is followed by a pressed, which
	// mouse button is pressed, what type of pointer is it etc. This BOOLEAN keeps our decision.
	private bool m_shouldPerformActions;
}
