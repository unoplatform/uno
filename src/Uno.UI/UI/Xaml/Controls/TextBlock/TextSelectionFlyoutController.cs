// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// MUX Reference TextSelectionManager.cpp (QueueUpdateSelectionFlyoutVisibility, UpdateSelectionFlyoutVisibility),
// tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Internal;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The element a <see cref="TextSelectionFlyoutController"/> shows the selection flyout for: a TextBlock or a RichTextBlock.
/// </summary>
internal interface ITextSelectionFlyoutOwner
{
	FlyoutBase? SelectionFlyout { get; }

	/// <summary>The selection, as character indices, start before end.</summary>
	(int Start, int End) FlyoutSelection { get; }

	/// <summary>The selection's manager, once the element has one.</summary>
	TextSelectionManager? FlyoutSelectionManager { get; }
}

/// <summary>
/// Shows the selection flyout of a TextBlock or a RichTextBlock after touch or pen input, and closes it, as WinUI's
/// TextSelectionManager does. Created on the element's first touch, pen or flyout interaction.
/// </summary>
internal sealed class TextSelectionFlyoutController
{
	private readonly FrameworkElement _element;
	private readonly ITextSelectionFlyoutOwner _owner;

	private bool _isUpdateQueued;
	private PointerDeviceType? _lastInputDeviceType;

	// In the element's coordinates.
	private Point _lastPointerPosition;

	// The selection when a touch or pen press found the selection flyout open, or closed it on its way in (a transient
	// flyout passes that press on once closed, see FlyoutBase.WasDismissedBy). The update that press's release queues
	// consumes it: a tap that leaves the selection as it was just closes the flyout, rather than showing it again.
	private (int Start, int End)? _selectionAtFlyoutClosingPress;

	public TextSelectionFlyoutController(FrameworkElement element, ITextSelectionFlyoutOwner owner)
	{
		_element = element;
		_owner = owner;
	}

	/// <summary>A touch or pen press on the text: the flyout closes, and the press remembers the selection if it was open.</summary>
	public void OnTouchPressed(PointerRoutedEventArgs args)
	{
		_lastPointerPosition = args.GetCurrentPoint(_element).Position;
		var flyout = _owner.SelectionFlyout;
		_selectionAtFlyoutClosingPress = flyout is not null && (flyout.IsOpen || flyout.WasDismissedBy(args))
			? _owner.FlyoutSelection
			: null;

		// The gesture shows the flyout again (a tap) or yields to the context menu (a hold).
		TextControlFlyoutHelper.CloseIfOpen(flyout);
	}

	/// <summary>
	/// A press that ends with no release for the flyout: a pan took it (capture lost to direct manipulation), the system
	/// canceled it, or it was a link's. An exit while in contact is not one: the finger may come back and lift on the text.
	/// </summary>
	public void OnPressEndedWithoutRelease() => _selectionAtFlyoutClosingPress = null;

	/// <summary>A touch or pen release on the text queues the update its press's record is for.</summary>
	public void OnPointerReleased(PointerRoutedEventArgs args)
	{
		if (args.Pointer.PointerDeviceType is not PointerDeviceType.Mouse)
		{
			Queue(args.Pointer.PointerDeviceType, args.GetCurrentPoint(_element).Position);
		}
	}

	/// <summary>A tap or the end of a drag on a selection handle: no press on the text precedes it.</summary>
	public void OnGripperReleased(PointerRoutedEventArgs args)
	{
		_selectionAtFlyoutClosingPress = null;
		Queue(args.Pointer.PointerDeviceType, args.GetCurrentPoint(_element).Position);
	}

	/// <summary>The selection manager asks for an update (a touch selection, the end of a pen drag).</summary>
	public void OnManagerQueued(PointerDeviceType? deviceType)
	{
		if (deviceType is { } type)
		{
			_lastInputDeviceType = type;
		}

		Queue();
	}

	/// <summary>Where the last touch or pen press or release was, in the element's coordinates.</summary>
	public Point LastPointerPosition => _lastPointerPosition;

	private void Queue(PointerDeviceType deviceType, Point position)
	{
		_lastInputDeviceType = deviceType;
		_lastPointerPosition = position;
		Queue();
	}

	private void Queue()
	{
		if (!_isUpdateQueued)
		{
			_isUpdateQueued = true;
			_element.DispatcherQueue.TryEnqueue(Update);
		}
	}

	// TextSelectionManager::UpdateSelectionFlyoutVisibility
	private void Update()
	{
		_isUpdateQueued = false;
		_owner.FlyoutSelectionManager?.UpdateSelectionFlyoutVisibility();

		var selectionAtFlyoutClosingPress = _selectionAtFlyoutClosingPress;
		_selectionAtFlyoutClosingPress = null;
		var deviceType = _lastInputDeviceType;
		_lastInputDeviceType = null;

		var flyout = _owner.SelectionFlyout;
		if (flyout is null || TextControlFlyoutHelper.IsOpen(_element.ContextFlyout))
		{
			return;
		}

		var selection = _owner.FlyoutSelection;
		if (deviceType is PointerDeviceType.Touch or PointerDeviceType.Pen
			&& selection.End > selection.Start
			&& selectionAtFlyoutClosingPress != selection)
		{
			// The flyout goes at the top of the selection, so it opens above the selection rather than over the point that
			// was tapped, and keeps clear of the selection's bounds.
			var position = _lastPointerPosition;
			var selectionRect = _owner.FlyoutSelectionManager?.GetSelectionBoundingRect() ?? Rect.Empty;
			if (!selectionRect.IsEmpty)
			{
				position.Y = selectionRect.Y;
			}

			TextControlFlyoutHelper.ShowAt(flyout, _element, position, selectionRect.IsEmpty ? default : selectionRect, FlyoutShowMode.Transient);
		}
		else if (flyout.IsOpen)
		{
			flyout.Hide();
		}
	}
}
