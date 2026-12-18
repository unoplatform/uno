// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CoreImports.h, CoreImports.cpp, commit 2b8c7757e

#nullable enable

using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.Extensions;
using Windows.Foundation;
using Windows.System;

namespace DirectUI;

internal enum VisualRelativeKind
{
	Child = 0,
	Parent = 1,
	Root = 2,
}

internal static class CoreImports
{
	internal static DependencyObject? DependencyObject_GetVisualRelative(UIElement element, VisualRelativeKind relativeLinkKind)
	{
		ArgumentNullException.ThrowIfNull(element);

		return relativeLinkKind switch
		{
			VisualRelativeKind.Parent => element.GetParentInternal(),
			VisualRelativeKind.Root => element.GetTreeRoot(publicParentOnly: true),
			VisualRelativeKind.Child => throw new NotSupportedException("VisualRelativeKind.Child is not ported: it has no caller in Uno."),
			_ => throw new ArgumentOutOfRangeException(nameof(relativeLinkKind)),
		};
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static VirtualKeyModifiers Input_GetKeyboardModifiers() => PlatformHelpers.GetKeyboardModifiers();

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static short LayoutManager_GetLayoutTickForTransition(Microsoft.UI.Xaml.UIElement target) => Transition.GetLayoutCounter();

	// MUX Reference CoreImports.cpp, tag winui3/release/2.5.1, commit ba3a8d59e6d
	internal static void UIElement_SetCurrentTransitionLocation(Microsoft.UI.Xaml.UIElement pTarget, float left, float top, float width, float height)
	{
		if (pTarget.m_pLayoutTransitionStorage is { } pStorage)
		{
			pStorage.m_currentOffset = pStorage.m_nextGenerationOffset = new Point(left, top);
			pStorage.m_currentSize = pStorage.m_nextGenerationSize = new Size(width, height);
			pStorage.m_nextGenerationCounter = Transition.GetLayoutCounter() + 1;
		}
	}

	internal static void UIElement_SetIsEntering(Microsoft.UI.Xaml.UIElement pTarget, bool fValue)
	{
		if (pTarget.m_pLayoutTransitionStorage is { } pStorage)
		{
			pStorage.m_enteredTreeCounter = fValue ? Transition.EnteredInThisTick : Transition.GetLayoutCounter() - 1;
		}
	}

	internal static void UIElement_SetIsLeaving(Microsoft.UI.Xaml.UIElement pTarget, bool fValue)
	{
		if (pTarget.m_pLayoutTransitionStorage is { } pStorage)
		{
			pStorage.m_leftTreeCounter = fValue ? Transition.LeftInThisTick : Transition.GetLayoutCounter() - 1;
		}
	}

	// Also takes the payload WinUI stores in ItemContainerGenerator.DeferredUnlinkingPayload.
	internal static void UIElement_SetDeferUnlinkContainer(Microsoft.UI.Xaml.UIElement pTarget, DeferredUnlinkActionPayload pPayload)
		=> pTarget.m_pLayoutTransitionStorage!.m_deferredUnlinkingPayload = pPayload;

	internal static void UIElement_GetHasTransition(Microsoft.UI.Xaml.UIElement pTarget, out bool pHasTransition, out TransitionTrigger pTransitionTrigger)
	{
		pTransitionTrigger = pTarget.m_pLayoutTransitionStorage?.GetTrigger() ?? TransitionTrigger.NoTrigger;
		pHasTransition = pTransitionTrigger != TransitionTrigger.NoTrigger;
	}

	internal static void UIElement_CancelTransition(Microsoft.UI.Xaml.UIElement pTarget) => Transition.CancelTransitions(pTarget);

	// MUX Reference CoreImports.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc
	internal static int CPanel_PanelGetClosestIndexSlow(Panel pNativeInstance, Point location) => pNativeInstance.PanelGetClosestIndexSlow(location);
}
