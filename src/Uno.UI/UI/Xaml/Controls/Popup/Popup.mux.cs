// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// Popup.h, Popup.cpp

using System;
using DirectUI;
using Uno.UI.Xaml.Controls;
using static Uno.UI.FeatureConfiguration;

namespace Microsoft.UI.Xaml.Controls.Primitives;

public partial class Popup
{
	internal virtual void OnClosing(ref bool cancel)
	{
		// If this popup is associated with a flyout, then give it a chance to cancel closing.
		if (AssociatedFlyout is { } flyout)
		{
			cancel = flyout.Hide(canCancel: true);
		}
	}

	internal static FlyoutBase GetClosestFlyoutAncestor(UIElement pUIElement)
	{
		UIElement pNode = pUIElement;

		while (pNode is not null)
		{
			if (pNode is Popup popup)
			{
				if (popup.IsFlyout)
				{
					return popup.AssociatedFlyout;
				}
			}

			pNode = pNode.GetUIElementAdjustedParentInternal(false);
		}

		return null;
	}

	// Based on a combination of any special lightDismissFlags and the state of the core IsLightDismissEnabled property
	// determine whether the supplied reason should result in dismissing the popup
	private bool ShouldDismiss(DismissalTriggerFlags reason)
	{
		bool returnValue = false;

		// No special flags have been set. Defer to IsLightDismissEnabled
		if (m_dismissalTriggerFlags == DismissalTriggerFlags.None)
		{
			returnValue = IsLightDismissEnabled;
		}
		else
		{

			returnValue = ((reason & m_dismissalTriggerFlags) != 0);
		}

		// During a drag and drop operation, the current window might lose
		// focus. If that happens, we don't want to close the popup because it could
		// be the source or the target of the dnd operation.
		if (returnValue && reason == DismissalTriggerFlags.WindowDeactivated)
		{
			returnValue = !DXamlCore.IsWinRTDndOperationInProgress();
		}

		return returnValue;
	}

	bool IBackButtonListener.OnBackButtonPressed()
	{
		var handled = false;
		var shouldDismiss = ShouldDismiss(DismissalTriggerFlags.BackPress);
		if (shouldDismiss)
		{
			IsOpen = false;
			handled = true;
		}

		return handled;
	}

	/// <summary>
	/// Shortens a default automation name taken from content: it ends at the first line break or after twenty words.
	/// </summary>
	internal static string TruncateAutomationName(string stringToTruncate)
	{
		if (string.IsNullOrEmpty(stringToTruncate))
		{
			return stringToTruncate;
		}

		var wordCount = 0;
		var isInSpace = true;
		var shouldTruncate = false;
		var truncatePosition = 0;
		var lastWordEndPosition = 0;

		for (var i = 0; i < stringToTruncate.Length; i++)
		{
			var c = stringToTruncate[i];
			if (c is '\n' or '\r')
			{
				shouldTruncate = true;
				truncatePosition = i;
				break;
			}

			if (isInSpace && !IsSpace(c))
			{
				isInSpace = false;
				wordCount++;

				if (wordCount > 20)
				{
					shouldTruncate = true;
					truncatePosition = lastWordEndPosition;
					break;
				}
			}
			else if (!isInSpace && IsSpace(c))
			{
				isInSpace = true;
				lastWordEndPosition = i;
			}
		}

		return shouldTruncate ? string.Concat(stringToTruncate.AsSpan(0, truncatePosition), "...") : stringToTruncate;

		// C's isspace, which WinUI uses.
		static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';
	}
}
