#nullable enable

using System;
using Microsoft.UI.Input;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using PointerEventArgs = Windows.UI.Core.PointerEventArgs;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IUnoCorePointerInputSource
{
	public event TypedEventHandler<object, PointerEventArgs>? PointerCaptureLost;
	public event TypedEventHandler<object, PointerEventArgs>? PointerEntered;
	public event TypedEventHandler<object, PointerEventArgs>? PointerExited;
	public event TypedEventHandler<object, PointerEventArgs>? PointerMoved;
	public event TypedEventHandler<object, PointerEventArgs>? PointerPressed;
	public event TypedEventHandler<object, PointerEventArgs>? PointerReleased;
	public event TypedEventHandler<object, PointerEventArgs>? PointerWheelChanged;
	public event TypedEventHandler<object, PointerEventArgs>? PointerCancelled;

	private Point _pointerPosition;
	private bool _hasCapture;
	private CoreCursor? _pointerCursor;

	public bool HasCapture => _hasCapture;

	public CoreCursor? PointerCursor
	{
		get => _pointerCursor;
		set
		{
			_pointerCursor = value;

			// As on Win32, a custom cursor (it needs a resource id) and no cursor fall back to the arrow.
			var type = value?.Type is { } cursorType and not CoreCursorType.Custom ? cursorType : CoreCursorType.Arrow;
			_adapter.SetPointerCursor((int)type);
		}
	}

	public Point PointerPosition => _pointerPosition;

	// The CoreWindow captures the mouse as a whole, not per pointer.
	public void SetPointerCapture()
	{
		_adapter.SetPointerCapture();
		_hasCapture = true;
	}

	public void ReleasePointerCapture()
	{
		_hasCapture = false;
		_adapter.ReleasePointerCapture();
	}

	void IUnoCorePointerInputSource.SetPointerCapture(PointerIdentifier pointer) => SetPointerCapture();

	void IUnoCorePointerInputSource.ReleasePointerCapture(PointerIdentifier pointer) => ReleasePointerCapture();

	private void InitializePointers() => _adapter.PointerChanged += OnAdapterPointerChanged;

	private void OnAdapterPointerChanged(object? sender, UwpPointerEventArgs e)
	{
		if (e.Kind == UwpPointerEventKind.CaptureLost)
		{
			_hasCapture = false;
		}

		var metrics = _metrics;
		var position = metrics.ToEffective(e.X, e.Y);
		var rawPosition = metrics.ToEffective(e.RawX, e.RawY);
		_pointerPosition = position;

		var contact = e.ContactRect;
		var contactTopLeft = metrics.ToEffective(contact.X, contact.Y);
		var properties = new PointerPointProperties
		{
			IsPrimary = e.IsPrimary,
			IsInRange = e.IsInRange,
			IsLeftButtonPressed = (e.Buttons & UwpPointerButtons.Left) != 0,
			IsRightButtonPressed = (e.Buttons & UwpPointerButtons.Right) != 0,
			IsMiddleButtonPressed = (e.Buttons & UwpPointerButtons.Middle) != 0,
			IsXButton1Pressed = (e.Buttons & UwpPointerButtons.XButton1) != 0,
			IsXButton2Pressed = (e.Buttons & UwpPointerButtons.XButton2) != 0,
			IsBarrelButtonPressed = (e.Buttons & UwpPointerButtons.Barrel) != 0,
			IsEraser = e.IsEraser,
			IsInverted = e.IsInverted,
			IsCanceled = e.Kind == UwpPointerEventKind.Cancelled,
			IsHorizontalMouseWheel = e.IsHorizontalWheel,
			MouseWheelDelta = e.WheelDelta,
			PointerUpdateKind = (Microsoft.UI.Input.PointerUpdateKind)e.UpdateKind,
			Pressure = e.Pressure,
			XTilt = e.XTilt,
			YTilt = e.YTilt,
			Twist = e.Twist,
			Orientation = e.Orientation,
			ContactRect = new Rect(
				contactTopLeft.X,
				contactTopLeft.Y,
				contact.Width * metrics.ViewToEffective,
				contact.Height * metrics.ViewToEffective),
		};

		var point = new PointerPoint(
			e.FrameId,
			e.Timestamp,
			PointerDevice.For((Windows.Devices.Input.PointerDeviceType)(int)e.DeviceType),
			e.PointerId,
			rawPosition,
			position,
			e.IsInContact,
			properties);

		var args = new PointerEventArgs(point, (VirtualKeyModifiers)e.Modifiers);

		var handler = e.Kind switch
		{
			UwpPointerEventKind.Entered => PointerEntered,
			UwpPointerEventKind.Exited => PointerExited,
			UwpPointerEventKind.Pressed => PointerPressed,
			UwpPointerEventKind.Moved => PointerMoved,
			UwpPointerEventKind.Released => PointerReleased,
			UwpPointerEventKind.WheelChanged => PointerWheelChanged,
			UwpPointerEventKind.CaptureLost => PointerCaptureLost,
			UwpPointerEventKind.Cancelled => PointerCancelled,
			_ => null,
		};

		handler?.Invoke(this, args);
		e.Handled = args.Handled;
	}
}
