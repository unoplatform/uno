using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Uno.Foundation.Logging;
using Uno.UI.Core;
using Uno.UI.Dispatching;
using Uno.UI.Xaml;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

using PointerDeviceType = global::Windows.Devices.Input.PointerDeviceType;
using PointerEventArgs = global::Windows.UI.Core.PointerEventArgs;
using _PointerIdentifier = Windows.Devices.Input.PointerIdentifier; // internal type (should be in Uno namespace)
using _PointerIdentifierPool = Windows.Devices.Input.PointerIdentifierPool; // internal type (should be in Uno namespace)

namespace Uno.UI.Runtime;

internal unsafe partial class BrowserPointerInputSource : IUnoCorePointerInputSource
{
	private static readonly Logger _log = typeof(BrowserPointerInputSource).Log();
	private static readonly Action<string>? _trace = _log.IsTraceEnabled() ? _log.Trace : null;

	private ulong _bootTime;
	private PointerPoint? _lastPoint;

	// The browser reports raw fractional CSS-pixel wheel deltas on every event (unlike Win32/X11, where
	// the OS already accumulates fractional notches into an int before delivering the message), so a
	// per-axis accumulator is needed to avoid dropping sub-unit deltas. See WheelDeltaAccumulator.
	private WheelDeltaAccumulator _verticalWheelAccumulator;
	private WheelDeltaAccumulator _horizontalWheelAccumulator;

	// Whether the last raised wheel event came back unhandled, which also decides for the ticks that are held back.
	private bool _isLastWheelUnhandled;
	private VirtualKeyModifiers _lastWheelModifiers;

#pragma warning disable CS0067 // Some event are not raised on skia browser ... yet!
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerCaptureLost;
#pragma warning restore CS0067 // Some event are not raised on skia browser ... yet!
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerEntered;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerExited;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerMoved;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerPressed;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerReleased;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerWheelChanged;
	public event TypedEventHandler<object, Windows.UI.Core.PointerEventArgs>? PointerCancelled; // Uno Only

	public BrowserPointerInputSource()
	{
		_trace?.Invoke("Initializing BrowserPointerInputSource");

		Initialize(this);
	}

	[JSImport("globalThis.Uno.UI.Runtime.BrowserPointerInputSource.initialize")]
	private static partial void Initialize([JSMarshalAs<JSType.Any>] object inputSource);

	[JSExport]
	private static void OnInitialized([JSMarshalAs<JSType.Any>] object inputSource, double bootTime)
	{
		((BrowserPointerInputSource)inputSource)._bootTime = (ulong)bootTime;

		_trace?.Invoke("Complete initialization of BrowserPointerInputSource, we are now ready to receive pointer events!");
	}

	[JSExport]
	private static Task OnInitializedAsync([JSMarshalAs<JSType.Any>] object inputSource, double bootTime)
	{
		OnInitialized(inputSource, bootTime);

		return Task.CompletedTask;
	}

	[JSExport]
	[return: JSMarshalAs<JSType.Number>]
	private static int OnNativeEvent(
		[JSMarshalAs<JSType.Any>] object inputSource,
		byte @event, // ONE of NativePointerEvent
		double timestamp,
		int deviceType, // ONE of _PointerDeviceType
		double pointerId, // Warning: This is a Number in JS, and it might be negative on safari for iOS
		double x,
		double y,
		bool ctrl,
		bool shift,
		bool alt,
		bool meta,
		int buttons,
		int buttonUpdate,
		double pressure,
		double wheelDeltaX,
		double wheelDeltaY,
		bool hasRelatedTarget)
	{

		try
		{
			_trace?.Invoke($"Pointer evt={(HtmlPointerEvent)@event}|id={pointerId}|x={x}|y={x}|ctrl={ctrl}|shift={shift}|alt={alt}|meta={meta}|bts={buttons}|btUpdate={buttonUpdate}|type={(PointerDeviceType)deviceType}|ts={timestamp}|pres={pressure}|wheelX={wheelDeltaX}|wheelY={wheelDeltaY}|relTarget={hasRelatedTarget}");

			// Ensure that the async context is set properly, since we're raising
			// events from outside the dispatcher.
			using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

			var that = (BrowserPointerInputSource)inputSource;
			var evt = (HtmlPointerEvent)@event;
			var pointerType = (PointerDeviceType)deviceType;
			var pointerDevice = PointerDevice.For(pointerType);
			var pointerIdentifier = _PointerIdentifierPool.RentManaged(new _PointerIdentifier((PointerDeviceType)deviceType, ToNativePointerId(pointerId)));

			var frameId = ToFrameId(timestamp);
			var ts = that.ToTimestamp(timestamp);
			var isInContact = buttons != 0;
			var isInRange = GetIsInRange(@event, hasRelatedTarget, pointerType, isInContact);
			var keyModifiers = GetKeyModifiers(ctrl, shift, alt, meta);
			var position = new Point(x, y);

			// Pointer events carry the browser's own ctrl/shift on every occurrence, so they can repair a
			// modifier whose key up was never delivered - an on-screen keyboard raising Shift during
			// auto-capitalization, for instance - in a session where nothing else would: a touch-only
			// interaction raises no key event, and no window blur happens either. Alt and Meta state is
			// left to the key event path.
			KeyboardStateTracker.SyncModifierState(VirtualKey.Control, ctrl);
			KeyboardStateTracker.SyncModifierState(VirtualKey.Shift, shift);

			// Needed here for the properties below; 0 for anything but a wheel event, which leaves the remainder as it is.
			var verticalWheelDelta = that._verticalWheelAccumulator.Accumulate(-wheelDeltaY);
			var properties = GetProperties(pointerType, isInRange, (HtmlPointerButtonsState)buttons, (HtmlPointerButtonUpdate)buttonUpdate, wheel: (false, verticalWheelDelta), pressure);

			var point = new PointerPoint(frameId, ts, pointerDevice, pointerIdentifier.Id, position, position, isInContact, properties);
			var args = new PointerEventArgs(point, keyModifiers);

			that._lastPoint = point;

			switch (evt)
			{
				case HtmlPointerEvent.pointerover:
					that.PointerEntered?.Invoke(that, args);
					break;

				case HtmlPointerEvent.pointerout:
					that.PointerExited?.Invoke(that, args);
					break;

				case HtmlPointerEvent.pointerdown:
					that.PointerPressed?.Invoke(that, args);
					break;

				case HtmlPointerEvent.pointerup:
					//case HtmlPointerEvent.lostpointercapture: // if pointer is captured, we don't get a up, just a capture lost (with skia for wasm)
					that.PointerReleased?.Invoke(that, args);
					break;

				case HtmlPointerEvent.pointermove:
					that.PointerMoved?.Invoke(that, args);
					break;

				case HtmlPointerEvent.wheel:
					if (that._lastWheelModifiers != keyModifiers)
					{
						// The app may handle the wheel only with some modifiers (e.g. zoom on Ctrl+wheel), so the last result no longer applies.
						that._lastWheelModifiers = keyModifiers;
						that._isLastWheelUnhandled = false;
					}

					if (verticalWheelDelta is not 0)
					{
						that.PointerWheelChanged?.Invoke(that, args);
						that._isLastWheelUnhandled = !args.Handled;
					}

					if (wheelDeltaX is not 0)
					{
						var horizontalWheelDelta = that._horizontalWheelAccumulator.Accumulate(wheelDeltaX);
						if (horizontalWheelDelta is not 0)
						{
							properties = GetProperties(pointerType, isInRange, (HtmlPointerButtonsState)buttons, (HtmlPointerButtonUpdate)buttonUpdate, wheel: (true, horizontalWheelDelta), pressure);
							point = new PointerPoint(frameId, ts, pointerDevice, pointerIdentifier.Id, position, position, isInContact, properties);
							args = new PointerEventArgs(point, keyModifiers);

							that.PointerWheelChanged?.Invoke(that, args);
							that._isLastWheelUnhandled = !args.Handled;
						}
					}

					// A tick too small to be raised must not reach the browser (e.g. zoom on Ctrl+wheel) if the app handles the wheel.
					return (int)(that._isLastWheelUnhandled ? HtmlEventDispatchResult.Ok : HtmlEventDispatchResult.PreventDefault);

				case HtmlPointerEvent.pointercancel:
					that.PointerCancelled?.Invoke(that, args);
					break;

				default:
					throw new ArgumentOutOfRangeException(nameof(@event), $"Unknown event ({@event}-{evt}).");
			}

			return (int)(args.Handled ? HtmlEventDispatchResult.PreventDefault : HtmlEventDispatchResult.Ok);
		}
		catch (Exception error)
		{
			if (_log.IsEnabled(LogLevel.Error))
			{
				_log.Error($"Failed to dispatch native pointer event: {error}");
			}

			return (int)Uno.UI.Xaml.HtmlEventDispatchResult.Ok; // TODO
		}
	}

	[JSExport]
	private static Task OnNativeEventAsync(
		[JSMarshalAs<JSType.Any>] object inputSource,
		byte @event,
		double timestamp,
		int deviceType,
		double pointerId,
		double x,
		double y,
		bool ctrl,
		bool shift,
		bool alt,
		bool meta,
		int buttons,
		int buttonUpdate,
		double pressure,
		double wheelDeltaX,
		double wheelDeltaY,
		bool hasRelatedTarget)
	{
		OnNativeEvent(inputSource, @event, timestamp, deviceType, pointerId,
			x, y, ctrl, shift, alt, meta, buttons, buttonUpdate, pressure,
			wheelDeltaX, wheelDeltaY, hasRelatedTarget);

		return Task.CompletedTask;
	}

	[JSExport]
	private static bool OnNativeScrollDelta(
		nint unoElementId,
		double horizontalDelta,
		double verticalDelta,
		bool isIntermediate,
		bool isInertial)
	{
		try
		{
			// Ensure that the async context is set properly, since we're scrolling (and therefore raising
			// ViewChanged and running layout) from outside the dispatcher.
			using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

			return BrowserNativeElementHostingExtension.ApplyNegotiatedScroll(unoElementId, horizontalDelta, verticalDelta, isIntermediate, isInertial);
		}
		catch (Exception error)
		{
			if (_log.IsEnabled(LogLevel.Error))
			{
				_log.Error($"Failed to apply negotiated native scroll: {error}");
			}

			return false;
		}
	}

	[JSExport]
	private static Task<bool> OnNativeScrollDeltaAsync(
		nint unoElementId,
		double horizontalDelta,
		double verticalDelta,
		bool isIntermediate,
		bool isInertial)
		=> Task.FromResult(OnNativeScrollDelta(unoElementId, horizontalDelta, verticalDelta, isIntermediate, isInertial));

	[JSExport]
	private static void OnNativeScrollCompleted(nint unoElementId)
	{
		try
		{
			using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

			BrowserNativeElementHostingExtension.CompleteNegotiatedScroll(unoElementId);
		}
		catch (Exception error)
		{
			if (_log.IsEnabled(LogLevel.Error))
			{
				_log.Error($"Failed to complete negotiated native scroll: {error}");
			}
		}
	}

	[JSExport]
	private static Task OnNativeScrollCompletedAsync(nint unoElementId)
	{
		OnNativeScrollCompleted(unoElementId);

		return Task.CompletedTask;
	}

	[NotImplemented] public bool HasCapture => false;

	private CoreCursor _pointerCursor = new(CoreCursorType.Arrow, 0);

	public CoreCursor PointerCursor
	{
		get => _pointerCursor;
		set
		{
			_pointerCursor = value;
			SetCursor(value.Type.ToCssCursor());
		}
	}

	[JSImport("globalThis.Uno.UI.Runtime.WebAssemblyWindowWrapper.setCursor")]
	private static partial void SetCursor(string cssCursor);

	public Point PointerPosition => _lastPoint?.Position ?? default;

	#region Captures
	public void SetPointerCapture()
	{
		if (_lastPoint is not null)
		{
			SetPointerCapture(_lastPoint.Pointer);
		}
	}
	public void SetPointerCapture(PointerIdentifier pointer)
	{
		if (_PointerIdentifierPool.TryGetNative(pointer, out var native))
		{
			SetPointerCaptureNative(ToBrowserPointerId(native.Id));
		}
		else if (this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn($"Cannot capture pointer, could not find native pointer id for managed pointer id {pointer}");
		}
	}

	[JSImport("globalThis.Uno.UI.Runtime.BrowserPointerInputSource.setPointerCapture")]
	private static partial void SetPointerCaptureNative(double pointerId); // double as it might be negative on safari for iOS

	public void ReleasePointerCapture()
	{
		if (_lastPoint is not null)
		{
			ReleasePointerCapture(_lastPoint.Pointer);
		}
	}

	public void ReleasePointerCapture(PointerIdentifier pointer)
	{
		if (_PointerIdentifierPool.TryGetNative(pointer, out var native))
		{
			ReleasePointerCaptureNative(ToBrowserPointerId(native.Id));
		}
		else if (this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn($"Cannot release pointer, could not find native pointer id for managed pointer id {pointer}");
		}
	}

	[JSImport("globalThis.Uno.UI.Runtime.BrowserPointerInputSource.releasePointerCapture")]
	private static partial void ReleasePointerCaptureNative(double pointerId); // double as it might be negative on safari for iOS
	#endregion

	#region Native to manage convertion helpers
	private static VirtualKeyModifiers GetKeyModifiers(bool ctrl, bool shift, bool alt, bool meta)
	{
		var keyModifiers = VirtualKeyModifiers.None;
		if (ctrl) keyModifiers |= VirtualKeyModifiers.Control;
		if (shift) keyModifiers |= VirtualKeyModifiers.Shift;
		if (alt) keyModifiers |= VirtualKeyModifiers.Menu;
		if (meta) keyModifiers |= VirtualKeyModifiers.Windows;
		return keyModifiers;
	}

	private static bool GetIsInRange(byte @event, bool hasRelatedTarget, PointerDeviceType pointerType, bool isInContact)
	{
		const int cancel = (int)HtmlPointerEvent.pointercancel;
		const int exitOrUp = (int)(HtmlPointerEvent.pointerout | HtmlPointerEvent.pointerup);

		var isInRange = true;
		if (@event is cancel)
		{
			isInRange = false;
		}
		else if ((@event & exitOrUp) != 0)
		{
			isInRange = pointerType switch
			{
				PointerDeviceType.Mouse => true, // Mouse is always in range (unless for 'cancel' eg. if it was unplugged from computer)
				PointerDeviceType.Touch => false, // If we get a pointer out for touch, it means that pointer left the screen (pt up - a.k.a. Implicit capture)
				PointerDeviceType.Pen => hasRelatedTarget, // If the relatedTarget is null it means pointer left the detection range ... but only for out event!
				_ => !isInContact // Safety!
			};
		}

		return isInRange;
	}

	private static PointerPointProperties GetProperties(
		PointerDeviceType deviceType,
		bool isInRange,
		HtmlPointerButtonsState buttons,
		HtmlPointerButtonUpdate buttonUpdate,
		(bool isHorizontalWheel, int delta) wheel,
		double pressure)
	{
		var props = new PointerPointProperties
		{
			IsPrimary = true,
			IsInRange = isInRange,
			IsLeftButtonPressed = buttons.HasFlag(HtmlPointerButtonsState.Left),
			IsMiddleButtonPressed = buttons.HasFlag(HtmlPointerButtonsState.Middle),
			IsRightButtonPressed = buttons.HasFlag(HtmlPointerButtonsState.Right),
			IsXButton1Pressed = buttons.HasFlag(HtmlPointerButtonsState.X1),
			IsXButton2Pressed = buttons.HasFlag(HtmlPointerButtonsState.X2),
			IsEraser = buttons.HasFlag(HtmlPointerButtonsState.Eraser),
			IsHorizontalMouseWheel = wheel.isHorizontalWheel,
			MouseWheelDelta = wheel.delta
		};

		switch (deviceType)
		{
			// For touch and mouse, we keep the default pressure of .5, as WinUI

			case PointerDeviceType.Pen:
				// !!! WARNING !!! Here we have a slight different behavior compared to WinUI:
				// On WinUI we will get IsRightButtonPressed (with IsBarrelButtonPressed) only if the user is pressing
				// the barrel button when pen goes "in contact" (i.e. touches the screen), otherwise we will get
				// IsLeftButtonPressed and IsBarrelButtonPressed.
				// Here we set IsRightButtonPressed as soon as the barrel button was pressed, no matter
				// if the pen was already in contact or not.
				// This is acceptable since the UIElement pressed state is **per pointer** (not buttons of pointer)
				// and GestureRecognizer always checks that pressed buttons didn't changed for a single gesture.
				props.IsBarrelButtonPressed = props.IsRightButtonPressed;
				props.Pressure = (float)pressure;
				break;
		}

		// Needs to be computed only after the props is almost completed
		props.PointerUpdateKind = ToUpdateKind(buttonUpdate, props);

		return props;
	}

	internal static uint ToFrameId(double timestamp)
		// Known limitation: After 49 days, we will overflow the uint and frame IDs will restart at 0.
		=> (uint)(timestamp % uint.MaxValue);

	private static uint ToNativePointerId(double pointerId)
		// pointerId is a WebIDL long (signed 32-bit) and Safari for iOS reports negative values.
		// A negative double cast to uint saturates to 0, which would merge all touches into a single pointer.
		=> unchecked((uint)(int)pointerId);

	private static double ToBrowserPointerId(uint nativeId)
		=> unchecked((int)nativeId);

	private ulong ToTimestamp(double timestamp)
		=> _bootTime + (ulong)(timestamp * 1000);

	private static PointerUpdateKind ToUpdateKind(HtmlPointerButtonUpdate update, PointerPointProperties props)
		=> update switch
		{
			HtmlPointerButtonUpdate.Left when props.IsLeftButtonPressed => PointerUpdateKind.LeftButtonPressed,
			HtmlPointerButtonUpdate.Left => PointerUpdateKind.LeftButtonReleased,
			HtmlPointerButtonUpdate.Middle when props.IsMiddleButtonPressed => PointerUpdateKind.MiddleButtonPressed,
			HtmlPointerButtonUpdate.Middle => PointerUpdateKind.MiddleButtonReleased,
			HtmlPointerButtonUpdate.Right when props.IsRightButtonPressed => PointerUpdateKind.RightButtonPressed,
			HtmlPointerButtonUpdate.Right => PointerUpdateKind.RightButtonReleased,
			HtmlPointerButtonUpdate.X1 when props.IsXButton1Pressed => PointerUpdateKind.XButton1Pressed,
			HtmlPointerButtonUpdate.X1 => PointerUpdateKind.XButton1Released,
			HtmlPointerButtonUpdate.X2 when props.IsXButton2Pressed => PointerUpdateKind.XButton2Pressed,
			HtmlPointerButtonUpdate.X2 => PointerUpdateKind.XButton2Released,
			_ => PointerUpdateKind.Other
		};

	private enum HtmlPointerEvent : byte
	{
		// WARNING: This enum has a corresponding version in TypeScript!

		// Minimal default pointer required to maintain state
		pointerover = 1,
		pointerout = 1 << 1,
		pointerdown = 1 << 2,
		pointerup = 1 << 3,
		pointercancel = 1 << 4,
		pointermove = 1 << 5, // Required since when pt is captured, isOver will be maintained by the moveWithOverCheck
		lostpointercapture = 1 << 6, // Required to get pointer up when pointer is captured

		// Optional pointer events
		wheel = 1 << 7,
	}

	[Flags]
	internal enum HtmlPointerButtonsState
	{
		// https://developer.mozilla.org/en-US/docs/Web/API/Pointer_events#Determining_button_states

		None = 0,
		Left = 1,
		Middle = 4,
		Right = 2,
		X1 = 8,
		X2 = 16,
		Eraser = 32,
	}

	private enum HtmlPointerButtonUpdate
	{
		None = -1,
		Left = 0,
		Middle = 1,
		Right = 2,
		X1 = 3,
		X2 = 4,
		Eraser = 5
	}
	#endregion
}
