// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference TextBlock.cpp, RichTextBlock.cpp, RichTextBlockOverflow.cpp (the link parts of OnPointerPressed,
// OnPointerReleased, OnPointerMoved, OnPointerExited, OnPointerCaptureLost and OnTapped), tag winui3/release/2.4.0,
// commit e8442d07a

#nullable enable

using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls.Text.Core;

// An element that shows links: TextBlock, RichTextBlock and RichTextBlockOverflow.
internal interface ITextLinkInputOwner
{
	// The link at the point (in the element's coordinates), or null. Cheap when the element shows no link.
	Hyperlink? HitTestLink(Point point);

	TextLinkPointerState? LinkPointerState { get; }

	TextLinkPointerState EnsureLinkPointerState();

	// The link under the pointer changed: the element updates its cursor.
	void OnLinkUnderPointerChanged();
}

// CTextBlock::m_currentLink and m_pressedHyperlink. Created on the first link the pointer reaches.
internal sealed class TextLinkPointerState
{
	// The link under the pointer.
	public Hyperlink? Current;

	// The link the last press landed on: a tap on it clicks it.
	public Hyperlink? Pressed;
}

// The link input the three text elements share. The element passes its pointer events here before its selection manager
// sees them, as CTextBlock's handlers do: the press records the link, the tap clicks it, and moves set its visual state.
internal static class TextElementPointerInput
{
	// CTextBlock::OnPointerPressed: a press on a link (the left button, or a pointer that isn't a mouse) focuses the link
	// and marks it pressed. Returns the link; the element marks the press handled. A selectable TextBlock passes it to its
	// selection manager too; RichTextBlock and the overflow page don't (processSelection = false).
	public static Hyperlink? OnPointerPressed(UIElement element, ITextLinkInputOwner owner, PointerRoutedEventArgs e)
	{
		if (e.Handled || e.OriginalSource != element)
		{
			return null;
		}

		var point = e.GetCurrentPoint(element);
		if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed)
		{
			return null;
		}

		if (owner.HitTestLink(point.Position) is not { } link)
		{
			// A press off a link ends the last link press: the hosts read Pressed as this gesture's link.
			if (owner.LinkPointerState is { } offLinkState)
			{
				offLinkState.Pressed = null;
			}

			return null;
		}

		link.Focus(FocusState.Pointer);

		var state = owner.EnsureLinkPointerState();
		state.Pressed = link;
		link.SetVisualState(HyperlinkVisualState.Pressed);
		SetCurrent(owner, state, link);

		return link;
	}

	// CTextBlock::OnPointerReleased: never clicks. A mouse with the button up shows the link as pointed at; touch, or a
	// mouse with the button still down, shows it as normal.
	public static void OnPointerReleased(UIElement element, ITextLinkInputOwner owner, PointerRoutedEventArgs e)
	{
		if (e.Handled || e.OriginalSource != element)
		{
			return;
		}

		var point = e.GetCurrentPoint(element);
		var link = owner.HitTestLink(point.Position);
		var state = owner.LinkPointerState;
		if (state?.Current is { } current && current != link)
		{
			current.SetVisualState(HyperlinkVisualState.Normal);
		}

		if (link is not null)
		{
			state ??= owner.EnsureLinkPointerState();
			SetCurrent(owner, state, link);
			link.SetVisualState(
				e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed
					? HyperlinkVisualState.PointerOver
					: HyperlinkVisualState.Normal);
		}
		else if (state is not null)
		{
			SetCurrent(owner, state, null);
		}
	}

	// CTextBlock::OnPointerMoved: a link under the pointer shows as pressed for a mouse whose left button is down over the
	// link it pressed; else as pointed at. WinUI shows any pointer that isn't a mouse as pressed; Uno only while it touches,
	// so a pen hovering in range shows the link as pointed at.
	public static void OnPointerMoved(UIElement element, ITextLinkInputOwner owner, PointerRoutedEventArgs e)
	{
		if (e.Handled)
		{
			return;
		}

		var point = e.GetCurrentPoint(element);
		var link = e.OriginalSource == element ? owner.HitTestLink(point.Position) : null;
		var state = owner.LinkPointerState;
		if (state?.Current is { } current && current != link)
		{
			current.SetVisualState(HyperlinkVisualState.Normal);
		}

		if (link is not null)
		{
			state ??= owner.EnsureLinkPointerState();
			SetCurrent(owner, state, link);
			var pressed = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
				? point.Properties.IsLeftButtonPressed && link == state.Pressed
				: point.IsInContact;
			link.SetVisualState(pressed ? HyperlinkVisualState.Pressed : HyperlinkVisualState.PointerOver);
		}
		else if (state is not null)
		{
			SetCurrent(owner, state, null);
		}
	}

	// CTextBlock::OnPointerExited: leaving the element ends the press, so coming back and releasing on the link won't click.
	public static void OnPointerExited(ITextLinkInputOwner owner)
	{
		if (owner.LinkPointerState is not { } state)
		{
			return;
		}

		state.Current?.SetVisualState(HyperlinkVisualState.Normal);
		SetCurrent(owner, state, null);
		state.Pressed = null;
	}

	// CTextBlock::OnPointerCaptureLost
	public static void OnPointerCaptureLost(ITextLinkInputOwner owner)
	{
		if (owner.LinkPointerState is { } state)
		{
			state.Pressed?.SetVisualState(HyperlinkVisualState.Normal);
			state.Current?.SetVisualState(HyperlinkVisualState.Normal);
		}
	}

	// CTextBlock::OnTapped: a tap on the link the press landed on clicks it and is handled, so the element's selection
	// manager and the app's Tapped handlers after it see it handled. Returns whether it clicked. The press ends either way.
	public static bool OnTapped(UIElement element, ITextLinkInputOwner owner, TappedRoutedEventArgs e)
	{
		if (owner.LinkPointerState is not { Pressed: { } pressed } state)
		{
			return false;
		}

		state.Pressed = null;
		if (e.Handled || e.OriginalSource != element || owner.HitTestLink(e.GetPosition(element)) != pressed)
		{
			return false;
		}

		pressed.Navigate();
		e.Handled = true;
		return true;
	}

	// A link left the element: it shows as normal and no longer counts as under the pointer or pressed.
	public static void OnLinkRemoved(ITextLinkInputOwner owner, Hyperlink link)
	{
		link.SetVisualState(HyperlinkVisualState.Normal);
		if (owner.LinkPointerState is { } state)
		{
			if (state.Current == link)
			{
				SetCurrent(owner, state, null);
			}

			if (state.Pressed == link)
			{
				state.Pressed = null;
			}
		}
	}

	private static void SetCurrent(ITextLinkInputOwner owner, TextLinkPointerState state, Hyperlink? link)
	{
		if (state.Current != link)
		{
			state.Current = link;
			owner.OnLinkUnderPointerChanged();
		}
	}
}
