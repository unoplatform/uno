// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.
//
// Base interactions with libinput derived from https://github.com/AvaloniaUI/Avalonia

#nullable enable

using System;
using Microsoft.UI.Input;
using static Microsoft.UI.Input.PointerUpdateKind;
using PointerEventArgs = global::Windows.UI.Core.PointerEventArgs;
using PointerDeviceType = global::Windows.Devices.Input.PointerDeviceType;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Runtime.Native;
using static Uno.UI.Runtime.Native.LibInput;
using static Uno.UI.Runtime.Native.libinput_event_type;
using Uno.Foundation.Logging;
using Uno.UI.Runtime.Linux.FrameBuffer.UI;

namespace Uno.UI.Runtime;

internal partial class FrameBufferPointerInputSource
{
	private Point _mousePosition;
	private bool _receivedMouseEvent;
	private bool _isMouseWheelReversed;

	public Point MousePosition
	{
		get => _mousePosition;
		set
		{
			var bounds = FrameBufferWindowWrapper.Instance.Bounds;
			var x = Math.Max(0, Math.Min(value.X, bounds.Width));
			var y = Math.Max(0, Math.Min(value.Y, bounds.Height));
			_mousePosition = new Point(x, y);
			// To update the cursor position
			FrameBufferWindowWrapper.Instance.XamlRoot?.VisualTree.RootElement.Visual.CompositionTarget?.RequestNewFrame();
		}
	}

	public bool ReceivedMouseEvent
	{
		get => _receivedMouseEvent;
		private set => _receivedMouseEvent = value;
	}

	internal bool IsMouseWheelReversed
	{
		get => _isMouseWheelReversed;
		set => _isMouseWheelReversed = value;
	}

	public event Action? MouseEventReceived;

	public void ProcessMouseEvent(IntPtr rawEvent, libinput_event_type type)
	{
		ReceivedMouseEvent = true;
		MouseEventReceived?.Invoke();

		var rawPointerEvent = libinput_event_get_pointer_event(rawEvent);

		var timestamp = libinput_event_pointer_get_time_usec(rawPointerEvent);
		var properties = new PointerPointProperties();
		Action<PointerEventArgs>? raisePointerEvent = null;

		if (type == LIBINPUT_EVENT_POINTER_MOTION)
		{
			var dx = libinput_event_pointer_get_dx(rawPointerEvent);
			var dy = libinput_event_pointer_get_dy(rawPointerEvent);
			MousePosition += new Point(dx, dy);

			raisePointerEvent = RaisePointerMoved;
		}
		else if (type == LIBINPUT_EVENT_POINTER_MOTION_ABSOLUTE)
		{
			var (x, y) = GetOrientationAdjustedAbsolutionPosition(rawPointerEvent, libinput_event_pointer_get_absolute_x_transformed, libinput_event_pointer_get_absolute_y_transformed);
			MousePosition = new Point(x, y);

			raisePointerEvent = RaisePointerMoved;
		}
		else if (type == LIBINPUT_EVENT_POINTER_AXIS)
		{
			double GetAxisValue(libinput_pointer_axis axis)
			{
				var source = libinput_event_pointer_get_axis_source(rawPointerEvent);
				return source == libinput_pointer_axis_source.Wheel
					? libinput_event_pointer_get_axis_value_discrete(rawPointerEvent, axis)
					: libinput_event_pointer_get_axis_value(rawPointerEvent, axis);
			}

			var wheelMultiplier = _isMouseWheelReversed ? 1 : -1;

			if (libinput_event_pointer_has_axis(rawPointerEvent, libinput_pointer_axis.ScrollHorizontal) != 0)
			{
				properties.IsHorizontalMouseWheel = true;
				properties.MouseWheelDelta = wheelMultiplier * (int)(GetAxisValue(libinput_pointer_axis.ScrollHorizontal) * ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);
				raisePointerEvent = RaisePointerWheelChanged;
			}
			else if (libinput_event_pointer_has_axis(rawPointerEvent, libinput_pointer_axis.ScrollVertical) != 0)
			{
				properties.IsHorizontalMouseWheel = false;
				properties.MouseWheelDelta = wheelMultiplier * (int)(GetAxisValue(libinput_pointer_axis.ScrollVertical) * ScrollContentPresenter.ScrollViewerDefaultMouseWheelDelta);
				raisePointerEvent = RaisePointerWheelChanged;
			}
		}
		else if (type == LIBINPUT_EVENT_POINTER_BUTTON)
		{
			var button = libinput_event_pointer_get_button(rawPointerEvent);
			var buttonState = libinput_event_pointer_get_button_state(rawPointerEvent);

			if (buttonState == libinput_button_state.Pressed)
			{
				_pointerPressed.Add(button);

				properties.PointerUpdateKind = button switch
				{
					libinput_event_code.BTN_LEFT => LeftButtonPressed,
					libinput_event_code.BTN_MIDDLE => MiddleButtonPressed,
					libinput_event_code.BTN_RIGHT => RightButtonPressed,
					_ => Other
				};

				raisePointerEvent = RaisePointerPressed;
			}
			else
			{
				_pointerPressed.Remove(button);

				properties.PointerUpdateKind = button switch
				{
					libinput_event_code.BTN_LEFT => LeftButtonReleased,
					libinput_event_code.BTN_MIDDLE => MiddleButtonReleased,
					libinput_event_code.BTN_RIGHT => RightButtonReleased,
					_ => Other
				};

				raisePointerEvent = RaisePointerReleased;
			}
		}

		properties.IsLeftButtonPressed = _pointerPressed.Contains(libinput_event_code.BTN_LEFT);
		properties.IsMiddleButtonPressed = _pointerPressed.Contains(libinput_event_code.BTN_MIDDLE);
		properties.IsRightButtonPressed = _pointerPressed.Contains(libinput_event_code.BTN_RIGHT);

		var timestampInMicroseconds = timestamp;
		var pointerPoint = new global::Microsoft.UI.Input.PointerPoint(
			frameId: (uint)timestamp, // UNO TODO: How should set the frame, timestamp may overflow.
			timestamp: timestampInMicroseconds,
			device: PointerDevice.For(PointerDeviceType.Mouse),
			pointerId: 1, // Not 0, which means "no pointer" (e.g. in Slider); 1 like the mouse on Win32.
			rawPosition: MousePosition,
			position: MousePosition,
			isInContact: properties.HasPressedButton,
			properties: properties
		);

		if (raisePointerEvent != null)
		{
			var args = new PointerEventArgs(pointerPoint, GetCurrentModifiersState());

			RaisePointerEvent(raisePointerEvent, args);
		}
		else
		{
			this.Log().LogWarning($"Pointer event type {type} was not handled");
		}
	}
}
