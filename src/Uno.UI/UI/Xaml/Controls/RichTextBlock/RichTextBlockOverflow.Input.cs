// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference RichTextBlockOverflow.cpp (OnPointerEntered/Moved/Exited/Pressed/Released, OnTapped, OnDoubleTapped,
// HitTestLink),
// tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using Windows.Foundation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;

namespace Microsoft.UI.Xaml.Controls;

// An overflow column hosts the master's content, so it has to answer for the links and the selection inside
// its own slice: without this every column after the first is inert - no cursor, no click, no selection.
partial class RichTextBlockOverflow
{
	private Hyperlink? _hyperlinkOver;
	private uint? _linkPressPointerId;

	private Hyperlink? HyperlinkOver
	{
		get => _hyperlinkOver;
		set
		{
			if (_hyperlinkOver != value)
			{
				_hyperlinkOver = value;
				UpdateProtectedCursor();
			}
		}
	}

	// CRichTextBlockOverflow::HitTestLocalInternal hits the whole inner bounds, whatever the content.
	internal override bool IsViewHit() => true;

	private void SubscribeToInput()
	{
		PointerPressed += OnOverflowPointerPressed;
		PointerReleased += OnOverflowPointerReleased;
		PointerMoved += OnOverflowPointerMoved;
		PointerExited += OnPointerExitedForLinks;
		PointerCanceled += OnPointerCanceledForLinks;
		PointerCaptureLost += OnPointerCanceledForLinks;
		Tapped += OnOverflowTapped;
		DoubleTapped += OnOverflowDoubleTapped;

		// A drag that ends with no release passed to the manager ends its press; for handled events too, as the master's.
		var pressEnded = new PointerEventHandler(OnPressEndedWithoutRelease);
		AddHandler(PointerCanceledEvent, pressEnded, handledEventsToo: true);
		AddHandler(PointerCaptureLostEvent, pressEnded, handledEventsToo: true);
	}

	// CRichTextBlockOverflow::OnHolding: the master's selection manager takes the column's hold.
	private protected override void OnHoldingClassHandler(HoldingRoutedEventArgs args)
	{
		if (SelectionManagerForInput is { } manager)
		{
			manager.OnHolding(this, args, _pTextView!);
		}
	}

	// CRichTextBlockOverflow::OnPointerPressed/Moved/Released feed the master's TextSelectionManager. Like the
	// master, the column resolves the hit through its own view.
	private TextSelectionManager? SelectionManagerForInput
		=> _pMaster is { IsTextSelectionEnabled: true } master && _pTextView is not null ? master.GetSelectionManager() : null;

	private void OnOverflowPointerPressed(object sender, PointerRoutedEventArgs e)
	{
		if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
		{
			return;
		}

		// Hyperlink clicks are prioritized above selection.
		if (FindHyperlinkAt(e) is { } hyperlink)
		{
			if (CapturePointer(e.Pointer))
			{
				_linkPressPointerId = e.Pointer.PointerId;
				hyperlink.SetPointerPressed(e.Pointer);
				e.Handled = true;
				CompleteGesture();
			}
		}
		else if (SelectionManagerForInput is { } manager)
		{
			manager.OnPointerPressed(this, e, _pTextView!);
		}
	}

	private void OnOverflowPointerReleased(object sender, PointerRoutedEventArgs e)
	{
		// WinUI takes no capture for a link press, so releasing the one taken here must raise no PointerCaptureLost.
		// A selection drag's capture belongs to the selection manager, which releases it below.
		if (_linkPressPointerId == e.Pointer.PointerId && IsCaptured(e.Pointer))
		{
			_linkPressPointerId = null;
			var hyperlink = FindHyperlinkAt(e);
			ReleasePointerCapture(e.Pointer.UniqueId, muteEvent: true);

			if (hyperlink?.ReleasePointerPressed(e.Pointer) ?? false)
			{
				e.Handled = true;
			}
			else
			{
				// The muted release raises no PointerCaptureLost, so the press has to be cleared here.
				AbortHyperlinkPress(e);
			}
		}

		SelectionManagerForInput?.OnPointerReleased(this, e, _pTextView!);
	}

	private void OnOverflowPointerMoved(object sender, PointerRoutedEventArgs e)
	{
		HyperlinkOver = FindHyperlinkAt(e);
		SelectionManagerForInput?.OnPointerMoved(this, e, _pTextView!);
	}

	// CRichTextBlockOverflow::OnTapped/OnDoubleTapped: a tap selects a word or places the caret, as on the master.
	// A link press completes the gesture, so a link click raises no Tapped here.
	private void OnOverflowTapped(object sender, TappedRoutedEventArgs e)
		=> SelectionManagerForInput?.OnTapped(this, e, _pTextView!);

	private void OnOverflowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		=> SelectionManagerForInput?.OnDoubleTapped(this, e, _pTextView!);

	private void OnPointerExitedForLinks(object sender, PointerRoutedEventArgs e)
		=> HyperlinkOver = null;

	private void OnPressEndedWithoutRelease(object sender, PointerRoutedEventArgs e)
	{
		if (SelectionManagerForInput is { } manager && manager.IsPressedBy(e.Pointer.PointerId))
		{
			manager.OnPressEndedWithoutRelease();
		}
	}

	private void OnPointerCanceledForLinks(object sender, PointerRoutedEventArgs e)
	{
		_linkPressPointerId = null;
		AbortHyperlinkPress(e);
		HyperlinkOver = null;
	}

	private void AbortHyperlinkPress(PointerRoutedEventArgs e)
	{
		if (_pMaster is not null)
		{
			foreach (var hyperlink in _pMaster.GetHyperlinks())
			{
				hyperlink.AbortPointerPressed(e.Pointer);
			}
		}
	}

	private void UpdateProtectedCursor()
		=> ProtectedCursor = HyperlinkOver is not null
			? InputSystemCursor.Create(InputSystemCursorShape.Hand)
			: null;

	// CRichTextBlockOverflow::HitTestLink, through this column's own view.
	private Hyperlink? FindHyperlinkAt(PointerRoutedEventArgs e)
		=> _pTextView is { } view && _pPageNode is { } page && _pMaster is { } master && master.GetHyperlinks().Count > 0
			? RichTextBlock.HitTestLink(view, page, master.Blocks.GetTextContainer(), e.GetCurrentPoint(this).Position)
			: null;
}
