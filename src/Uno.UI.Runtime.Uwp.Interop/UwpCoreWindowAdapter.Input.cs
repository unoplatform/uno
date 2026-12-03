#nullable enable

using System;
using Windows.Devices.Input;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Input;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	public event EventHandler<UwpKeyEventArgs>? KeyDown;

	public event EventHandler<UwpKeyEventArgs>? KeyUp;

	public event EventHandler<UwpCharacterReceivedEventArgs>? CharacterReceived;

	public event EventHandler<UwpPointerEventArgs>? PointerChanged;

	private void SubscribeInput()
	{
		_window.KeyDown += OnKeyDown;
		_window.KeyUp += OnKeyUp;
		_window.CharacterReceived += OnCharacterReceived;
		_window.PointerEntered += OnPointerEntered;
		_window.PointerExited += OnPointerExited;
		_window.PointerPressed += OnPointerPressed;
		_window.PointerMoved += OnPointerMoved;
		_window.PointerReleased += OnPointerReleased;
		_window.PointerWheelChanged += OnPointerWheelChanged;
		_window.PointerCaptureLost += OnPointerCaptureLost;
	}

	private void UnsubscribeInput()
	{
		_window.KeyDown -= OnKeyDown;
		_window.KeyUp -= OnKeyUp;
		_window.CharacterReceived -= OnCharacterReceived;
		_window.PointerEntered -= OnPointerEntered;
		_window.PointerExited -= OnPointerExited;
		_window.PointerPressed -= OnPointerPressed;
		_window.PointerMoved -= OnPointerMoved;
		_window.PointerReleased -= OnPointerReleased;
		_window.PointerWheelChanged -= OnPointerWheelChanged;
		_window.PointerCaptureLost -= OnPointerCaptureLost;
	}

	private void OnKeyDown(CoreWindow sender, KeyEventArgs e) => RaiseKey(KeyDown, e);

	private void OnKeyUp(CoreWindow sender, KeyEventArgs e) => RaiseKey(KeyUp, e);

	private void RaiseKey(EventHandler<UwpKeyEventArgs>? handler, KeyEventArgs e)
	{
		if (handler is null)
		{
			return;
		}

		var status = e.KeyStatus;
		UwpKeyEventArgs args = new()
		{
			VirtualKey = (int)e.VirtualKey,
			Modifiers = GetModifiers(),
			ScanCode = status.ScanCode,
			RepeatCount = status.RepeatCount,
			IsExtendedKey = status.IsExtendedKey,
			IsMenuKeyDown = status.IsMenuKeyDown,
			WasKeyDown = status.WasKeyDown,
			IsKeyReleased = status.IsKeyReleased,
			DeviceId = e.DeviceId,
			Handled = e.Handled,
		};

		handler(this, args);
		e.Handled = args.Handled;
	}

	private void OnCharacterReceived(CoreWindow sender, CharacterReceivedEventArgs e)
	{
		if (CharacterReceived is not { } handler)
		{
			return;
		}

		var status = e.KeyStatus;
		UwpCharacterReceivedEventArgs args = new()
		{
			KeyCode = e.KeyCode,
			ScanCode = status.ScanCode,
			RepeatCount = status.RepeatCount,
			IsExtendedKey = status.IsExtendedKey,
			IsMenuKeyDown = status.IsMenuKeyDown,
			WasKeyDown = status.WasKeyDown,
			IsKeyReleased = status.IsKeyReleased,
			Handled = e.Handled,
		};

		handler(this, args);
		e.Handled = args.Handled;
	}

	private UwpKeyModifiers GetModifiers()
	{
		var modifiers = UwpKeyModifiers.None;
		modifiers |= IsDown(VirtualKey.Control) ? UwpKeyModifiers.Control : 0;
		modifiers |= IsDown(VirtualKey.Menu) ? UwpKeyModifiers.Menu : 0;
		modifiers |= IsDown(VirtualKey.Shift) ? UwpKeyModifiers.Shift : 0;
		modifiers |= IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows) ? UwpKeyModifiers.Windows : 0;
		return modifiers;
	}

	private bool IsDown(VirtualKey key) => (_window.GetKeyState(key) & CoreVirtualKeyStates.Down) != 0;

	private void OnPointerEntered(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.Entered, e);

	private void OnPointerExited(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.Exited, e);

	private void OnPointerPressed(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.Pressed, e);

	private void OnPointerMoved(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.Moved, e);

	private void OnPointerReleased(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.Released, e);

	private void OnPointerWheelChanged(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.WheelChanged, e);

	private void OnPointerCaptureLost(CoreWindow sender, PointerEventArgs e) => RaisePointer(UwpPointerEventKind.CaptureLost, e);

	private void RaisePointer(UwpPointerEventKind kind, PointerEventArgs e)
	{
		if (PointerChanged is not { } handler)
		{
			return;
		}

		var point = e.CurrentPoint;
		var props = point.Properties;

		var buttons = UwpPointerButtons.None;
		buttons |= props.IsLeftButtonPressed ? UwpPointerButtons.Left : 0;
		buttons |= props.IsRightButtonPressed ? UwpPointerButtons.Right : 0;
		buttons |= props.IsMiddleButtonPressed ? UwpPointerButtons.Middle : 0;
		buttons |= props.IsXButton1Pressed ? UwpPointerButtons.XButton1 : 0;
		buttons |= props.IsXButton2Pressed ? UwpPointerButtons.XButton2 : 0;
		buttons |= props.IsBarrelButtonPressed ? UwpPointerButtons.Barrel : 0;

		var modifiers = UwpKeyModifiers.None;
		var keyModifiers = e.KeyModifiers;
		modifiers |= (keyModifiers & VirtualKeyModifiers.Control) != 0 ? UwpKeyModifiers.Control : 0;
		modifiers |= (keyModifiers & VirtualKeyModifiers.Menu) != 0 ? UwpKeyModifiers.Menu : 0;
		modifiers |= (keyModifiers & VirtualKeyModifiers.Shift) != 0 ? UwpKeyModifiers.Shift : 0;
		modifiers |= (keyModifiers & VirtualKeyModifiers.Windows) != 0 ? UwpKeyModifiers.Windows : 0;

		UwpPointerEventArgs args = new()
		{
			Kind = kind,
			PointerId = point.PointerId,
			DeviceType = (UwpPointerDeviceType)(int)point.PointerDevice.PointerDeviceType,
			FrameId = point.FrameId,
			Timestamp = point.Timestamp,
			X = point.Position.X,
			Y = point.Position.Y,
			RawX = point.RawPosition.X,
			RawY = point.RawPosition.Y,
			IsInContact = point.IsInContact,
			IsInRange = props.IsInRange,
			IsPrimary = props.IsPrimary,
			Buttons = buttons,
			UpdateKind = (UwpPointerUpdateKind)(int)props.PointerUpdateKind,
			WheelDelta = props.MouseWheelDelta,
			IsHorizontalWheel = props.IsHorizontalMouseWheel,
			Modifiers = modifiers,
			Pressure = props.Pressure,
			XTilt = props.XTilt,
			YTilt = props.YTilt,
			Twist = props.Twist,
			Orientation = props.Orientation,
			IsEraser = props.IsEraser,
			IsInverted = props.IsInverted,
			ContactRect = ToRect(props.ContactRect),
			Handled = e.Handled,
		};

		handler(this, args);
		e.Handled = args.Handled;
	}
}
