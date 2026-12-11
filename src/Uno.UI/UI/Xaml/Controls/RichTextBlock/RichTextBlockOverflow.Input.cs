// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference RichTextBlockOverflow.cpp (OnPointerMoved/Exited/Pressed/Released, OnTapped, OnDoubleTapped, HitTestLink),
// tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using Windows.Foundation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;

namespace Microsoft.UI.Xaml.Controls;

// An overflow column hosts the master's content, so it has to answer for the links and the selection inside
// its own slice: without this every column after the first is inert - no cursor, no click, no selection.
partial class RichTextBlockOverflow : ITextLinkInputOwner
{
	private TextLinkPointerState? _linkPointerState;

	// CRichTextBlockOverflow::HitTestLocalInternal hits the whole inner bounds, whatever the content.
	internal override bool IsViewHit() => true;

	private void SubscribeToInput()
	{
		PointerPressed += OnOverflowPointerPressed;
		PointerReleased += OnOverflowPointerReleased;
		PointerMoved += OnOverflowPointerMoved;
		PointerExited += OnOverflowPointerExited;
		Tapped += OnOverflowTapped;
		DoubleTapped += OnOverflowDoubleTapped;

		// A drag that ends with no release passed to the manager ends its press; for handled events too, as the master's.
		AddHandler(PointerCanceledEvent, new PointerEventHandler(OnOverflowPointerCanceled), handledEventsToo: true);
		AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnOverflowPointerCaptureLost), handledEventsToo: true);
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

	// CRichTextBlockOverflow::OnPointerPressed: a link press is the link's alone (processSelection = false); any other press
	// goes to the master's selection manager.
	private void OnOverflowPointerPressed(object sender, PointerRoutedEventArgs e)
	{
		if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
		{
			return;
		}

		if (TextElementPointerInput.OnPointerPressed(this, this, e) is not null)
		{
			e.Handled = true;
		}
		else
		{
			SelectionManagerForInput?.OnPointerPressed(this, e, _pTextView!);
		}
	}

	private void OnOverflowPointerReleased(object sender, PointerRoutedEventArgs e)
	{
		TextElementPointerInput.OnPointerReleased(this, this, e);
		SelectionManagerForInput?.OnPointerReleased(this, e, _pTextView!);
	}

	private void OnOverflowPointerMoved(object sender, PointerRoutedEventArgs e)
	{
		if (_linkPointerState is not null || _pMaster?.GetHyperlinks().Count > 0)
		{
			TextElementPointerInput.OnPointerMoved(this, this, e);
		}

		SelectionManagerForInput?.OnPointerMoved(this, e, _pTextView!);
	}

	// CRichTextBlockOverflow::OnTapped/OnDoubleTapped: a tap on the pressed link clicks it; another tap selects a word or
	// places the caret, as on the master.
	private void OnOverflowTapped(object sender, TappedRoutedEventArgs e)
	{
		if (!TextElementPointerInput.OnTapped(this, this, e))
		{
			SelectionManagerForInput?.OnTapped(this, e, _pTextView!);
		}
	}

	private void OnOverflowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		=> SelectionManagerForInput?.OnDoubleTapped(this, e, _pTextView!);

	private void OnOverflowPointerExited(object sender, PointerRoutedEventArgs e)
		=> TextElementPointerInput.OnPointerExited(this);

	// A press the system cancels: WinUI raises PointerCaptureLost for a canceled pointer even with no capture
	// (PointerInputProcessor::ProcessPointerInput); Uno doesn't, so the cancel does what that capture-lost would. An Uno
	// addition here: WinUI's overflow page has no capture-lost handler and keeps the pressed colour.
	private void OnOverflowPointerCanceled(object sender, PointerRoutedEventArgs e)
	{
		TextElementPointerInput.OnPointerCaptureLost(this);
		OnPressEndedWithoutRelease(sender, e);
	}

	private void OnOverflowPointerCaptureLost(object sender, PointerRoutedEventArgs e)
	{
		TextElementPointerInput.OnPointerCaptureLost(this);
		OnPressEndedWithoutRelease(sender, e);
	}

	private void OnPressEndedWithoutRelease(object sender, PointerRoutedEventArgs e)
	{
		if (SelectionManagerForInput is { } manager && manager.IsPressedBy(e.Pointer.PointerId))
		{
			manager.OnPressEndedWithoutRelease();
		}
	}

	// CRichTextBlockOverflow::OnPointerMoved: the hand over a link, else the I-beam while the master's text is selectable,
	// as CRichTextBlock::OnSelectionEnabledChanged sets it on every column.
	internal void UpdateProtectedCursor()
		=> ProtectedCursor = _linkPointerState?.Current is not null
			? InputSystemCursor.Create(InputSystemCursorShape.Hand)
			: _pMaster is { IsTextSelectionEnabled: true }
				? InputSystemCursor.Create(InputSystemCursorShape.IBeam)
				: null;

	TextLinkPointerState? ITextLinkInputOwner.LinkPointerState => _linkPointerState;

	TextLinkPointerState ITextLinkInputOwner.EnsureLinkPointerState() => _linkPointerState ??= new();

	void ITextLinkInputOwner.OnLinkUnderPointerChanged() => UpdateProtectedCursor();

	// CRichTextBlockOverflow::HitTestLink, through this column's own view.
	Hyperlink? ITextLinkInputOwner.HitTestLink(Point point)
		=> _pTextView is { } view && _pPageNode is { } page && _pMaster is { } master && master.GetHyperlinks().Count > 0
			? RichTextBlock.HitTestLink(view, page, master.Blocks.GetTextContainer(), point)
			: null;
}
