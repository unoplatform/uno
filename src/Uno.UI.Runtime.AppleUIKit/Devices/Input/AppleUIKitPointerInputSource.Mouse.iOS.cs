using System;
using System.Collections.Generic;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using UIKit;
using Uno.UI.Xaml.Extensions;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using PointerEventArgs = Windows.UI.Core.PointerEventArgs;

namespace Uno.UI.Runtime.AppleUIKit;

// Mouse and trackpad. UIKit splits them over three sources, merged here into a single pointer: touches while a button is
// pressed, a hover gesture otherwise, and pan gestures for the wheel (see HandleScrollFromGesture).
internal sealed partial class AppleUIKitCorePointerInputSource
{
	private const uint MousePointerId = 1;
	private const float BeamLength = 20;
	private const float CrossSize = 20;
	private const float CrossThickness = 2;

	private readonly MouseButtonTracker _mouseButtons = new();
	private Point _mousePosition;
	private VirtualKeyModifiers _mouseModifiers;
	private bool _isMouseOver;

	private CoreCursor? _pointerCursor = new(CoreCursorType.Arrow, 0);
	private UIPointerInteraction? _pointerInteraction;
	private PointerInteractionDelegate? _pointerInteractionDelegate;

	public Point PointerPosition => _mousePosition;

	public CoreCursor? PointerCursor
	{
		get => _pointerCursor;
		set
		{
			var hasChanged = _pointerCursor?.Type != value?.Type;
			_pointerCursor = value;

			if (hasChanged)
			{
				_pointerInteraction?.Invalidate();
			}
		}
	}

	internal void AttachMouse(UIView view)
	{
		view.AddGestureRecognizer(new UIHoverGestureRecognizer(gesture => OnHover(view, gesture))
		{
			// An Apple Pencil hovers too, but it is not a mouse.
			AllowedTouchTypes = [NSNumber.FromInt64((long)UITouchType.IndirectPointer)],
			CancelsTouchesInView = false,
			ShouldRecognizeSimultaneously = (_, _) => true,
		});

		// UIKit only keeps a weak reference to the delegate.
		_pointerInteractionDelegate = new(this);
		_pointerInteraction = new(_pointerInteractionDelegate);
		view.AddInteraction(_pointerInteraction);
	}

	private void OnHover(UIView source, UIHoverGestureRecognizer gesture)
	{
		try
		{
			switch (gesture.State)
			{
				case UIGestureRecognizerState.Began:
				case UIGestureRecognizerState.Changed:
					OnHoverMoved(gesture.LocationInView(source), VirtualKeyHelper.FromModifierFlags(gesture.ModifierFlags));
					break;

				case UIGestureRecognizerState.Ended:
				case UIGestureRecognizerState.Cancelled:
				case UIGestureRecognizerState.Failed:
					OnHoverEnded();
					break;
			}
		}
		catch (Exception e)
		{
			TraceError(e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	private void OnHoverMoved(CGPoint location, VirtualKeyModifiers modifiers)
	{
		var isEntering = !_isMouseOver;
		_isMouseOver = true;

		if (_mouseButtons.IsInContact)
		{
			// The touch reports the moves.
			return;
		}

		var position = new Point(location.X, location.Y);
		if (!isEntering && position == _mousePosition && modifiers == _mouseModifiers)
		{
			// UIKit repeats the hover for each scroll and each click.
			return;
		}

		_mousePosition = position;
		_mouseModifiers = modifiers;

		if (isEntering)
		{
			PointerEntered?.Invoke(this, CreateMouseEventArgs());
		}

		RaiseMouseMoved();
	}

	private void OnHoverEnded()
	{
		if (!_isMouseOver)
		{
			return;
		}

		_isMouseOver = false;

		// While a button is pressed, the exit is raised after the release.
		if (!_mouseButtons.IsInContact)
		{
			PointerExited?.Invoke(this, CreateMouseEventArgs());
		}
	}

	private void OnMouseTouch(UIView source, UITouch touch, UIEvent? evt)
	{
		var wasInContact = _mouseButtons.IsInContact;
		var buttons = (ulong)(evt?.ButtonMask ?? 0);
		var location = touch.GetPreciseLocation(source);

		_mousePosition = new Point(location.X, location.Y);
		_mouseModifiers = GetModifiers(evt);

		switch (touch.Phase)
		{
			case UITouchPhase.Ended:
				RaiseMouseChanges(_mouseButtons.OnContactEnded(buttons), touch.Timestamp);
				break;

			case UITouchPhase.Cancelled when wasInContact:
				_mouseButtons.Reset();
				PointerCancelled?.Invoke(this, CreateMouseEventArgs(touch.Timestamp));
				break;

			case UITouchPhase.Cancelled:
				break;

			default:
				RaiseMouseChanges(_mouseButtons.OnContact(buttons), touch.Timestamp);
				break;
		}

		if (wasInContact && !_mouseButtons.IsInContact && !_isMouseOver)
		{
			PointerExited?.Invoke(this, CreateMouseEventArgs(touch.Timestamp));
		}
	}

	private void RaiseMouseChanges(IReadOnlyList<MouseButtonChange> changes, double nativeTimestamp)
	{
		foreach (var change in changes)
		{
			var args = CreateMouseEventArgs(nativeTimestamp, change.Buttons, change.UpdateKind);

			TraceSingle(args);

			switch (change.Action)
			{
				case MouseButtonAction.Press:
					StopInertiaScrolling();
					PointerPressed?.Invoke(this, args);
					break;

				case MouseButtonAction.Release:
					PointerReleased?.Invoke(this, args);
					break;

				default:
					PointerMoved?.Invoke(this, args);
					break;
			}
		}
	}

	private void RaiseMouseMoved()
	{
		var args = CreateMouseEventArgs();

		TraceSingle(args);

		PointerMoved?.Invoke(this, args);
	}

	/// <summary>
	/// Updates the element under the mouse once a scroll moved the content below it.
	/// </summary>
	private void RefreshHover()
	{
		if (_isMouseOver && !_mouseButtons.IsInContact)
		{
			RaiseMouseMoved();
		}
	}

	private PointerEventArgs CreateMouseEventArgs()
		=> CreateMouseEventArgs(CAAnimation.CurrentMediaTime());

	private PointerEventArgs CreateMouseEventArgs(double nativeTimestamp)
		=> CreateMouseEventArgs(nativeTimestamp, _mouseButtons.Buttons, PointerUpdateKind.Other);

	private PointerEventArgs CreateMouseEventArgs(double nativeTimestamp, ulong buttons, PointerUpdateKind updateKind)
	{
		var properties = CreateMouseProperties(buttons);
		properties.PointerUpdateKind = updateKind;

		return CreateMouseEventArgs(nativeTimestamp, _mousePosition, properties, _mouseModifiers);
	}

	private PointerEventArgs CreateWheelEventArgs(Point position, int delta, bool isHorizontal, bool isTouchPad, VirtualKeyModifiers modifiers)
	{
		var properties = CreateMouseProperties(_mouseButtons.Buttons);
		properties.MouseWheelDelta = delta;
		properties.IsHorizontalMouseWheel = isHorizontal;
		properties.IsTouchPad = isTouchPad;

		return CreateMouseEventArgs(CAAnimation.CurrentMediaTime(), position, properties, modifiers);
	}

	private static PointerPointProperties CreateMouseProperties(ulong buttons)
		=> new()
		{
			IsLeftButtonPressed = (buttons & (1 << 0)) != 0,
			IsRightButtonPressed = (buttons & (1 << 1)) != 0,
			IsMiddleButtonPressed = (buttons & (1 << 2)) != 0,
			IsXButton1Pressed = (buttons & (1 << 3)) != 0,
			IsXButton2Pressed = (buttons & (1 << 4)) != 0,
			IsPrimary = true,
			IsInRange = true,
		};

	private static PointerEventArgs CreateMouseEventArgs(double nativeTimestamp, Point position, PointerPointProperties properties, VirtualKeyModifiers modifiers)
	{
		var point = new PointerPoint(
			PointerHelpers.ToFrameId(nativeTimestamp),
			PointerHelpers.ToTimestamp(nativeTimestamp),
			PointerDevice.For(Windows.Devices.Input.PointerDeviceType.Mouse),
			MousePointerId,
			position,
			position,
			properties.HasPressedButton,
			properties);

		return new PointerEventArgs(point, modifiers);
	}

	// iPadOS has no cursor catalog: a cursor without a counterpart keeps the system pointer.
	private UIPointerStyle CreatePointerStyle()
		=> _pointerCursor?.Type switch
		{
			null => UIPointerStyle.CreateHiddenPointerStyle(),
			CoreCursorType.IBeam => UIPointerStyle.Create(UIPointerShape.CreateBeam(BeamLength, UIAxis.Vertical), UIAxis.Neither),
			CoreCursorType.Cross => UIPointerStyle.Create(UIPointerShape.Create(CreateCrossPath()), UIAxis.Neither),
			CoreCursorType.SizeWestEast => CreateResizeStyle(UIPointerAccessoryPosition.Left, UIPointerAccessoryPosition.Right),
			CoreCursorType.SizeNorthSouth => CreateResizeStyle(UIPointerAccessoryPosition.Top, UIPointerAccessoryPosition.Bottom),
			CoreCursorType.SizeNorthwestSoutheast => CreateResizeStyle(UIPointerAccessoryPosition.TopLeft, UIPointerAccessoryPosition.BottomRight),
			CoreCursorType.SizeNortheastSouthwest => CreateResizeStyle(UIPointerAccessoryPosition.TopRight, UIPointerAccessoryPosition.BottomLeft),
			CoreCursorType.SizeAll => CreateResizeStyle(UIPointerAccessoryPosition.Left, UIPointerAccessoryPosition.Top, UIPointerAccessoryPosition.Right, UIPointerAccessoryPosition.Bottom),
			_ => UIPointerStyle.CreateSystemPointerStyle(),
		};

	private static UIPointerStyle CreateResizeStyle(params UIPointerAccessoryPosition[] arrows)
	{
		var style = UIPointerStyle.CreateSystemPointerStyle();
		style.Accessories = Array.ConvertAll(arrows, UIPointerAccessory.CreateArrow);
		return style;
	}

	private static UIBezierPath CreateCrossPath()
	{
		var path = UIBezierPath.FromRect(new CGRect(-CrossSize / 2, -CrossThickness / 2, CrossSize, CrossThickness));
		path.AppendPath(UIBezierPath.FromRect(new CGRect(-CrossThickness / 2, -CrossSize / 2, CrossThickness, CrossSize)));
		return path;
	}

	private sealed class PointerInteractionDelegate(AppleUIKitCorePointerInputSource source) : UIPointerInteractionDelegate
	{
		public override UIPointerStyle? GetStyleForRegion(UIPointerInteraction interaction, UIPointerRegion region)
			=> source.CreatePointerStyle();
	}
}
