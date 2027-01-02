using System;
using System.Runtime.CompilerServices;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using UIKit;
using Uno.Foundation.Logging;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Extensions;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using PointerEventArgs = Windows.UI.Core.PointerEventArgs;

#if !HAS_UNO_WINUI
using Windows.UI.Input;
#endif

namespace Uno.UI.Runtime.AppleUIKit;

/// <summary>
/// One instance per window/scene, owned by its <see cref="Uno.UI.Runtime.AppleUIKit.RootViewController"/>.
/// Native touches are already scoped to the window's own <see cref="TopViewLayer"/>, so this must not be a
/// process-wide singleton, or every window's pointer manager would observe every other window's touches.
/// </summary>
internal sealed partial class AppleUIKitCorePointerInputSource : IUnoCorePointerInputSource
{
#if __IOS__
	// Approximate iOS logical pts reported by UIPanGestureRecognizer per one discrete mouse-wheel notch.
	// Used to normalize discrete scroll events to the WinUI standard of 120 units/notch, so that
	// GetScrollWheelDelta produces the same per-notch scroll distance as on Windows.
	private const double DiscreteScrollLineSize = 10.0;
	private const double DiscreteScrollScale = 120.0 / DiscreteScrollLineSize; // = 12
	private const double InertiaDecelerationRate = 0.95;
	// Stop the display link once velocity drops below ~30 pt/s (0.5 pt/frame).
	// Sub-pixel accumulation handles smooth deceleration down to this point.
	// Using a higher threshold avoids running the display link for 2+ seconds of
	// imperceptible movement, which could delay gesture recognition callbacks.
	private const double InertiaMagnitudeThreshold = 0.5;
	// Cap accumulated momentum so repeated rapid flicks cannot over-accelerate.
	private const double InertiaMaxVelocity = 50.0;
	// Maximum time between gesture end and next gesture start for momentum to be
	// preserved across the two gestures (rapid back-to-back flicking).
	private const double RapidFlickWindowSeconds = 0.35;
	// Divide velocity (pts/s) by display refresh rate to get per-frame delta,
	// matching the scale of active-scroll translation deltas for a smooth handoff.
	private const double InertiaVelocityScale = 60.0;

	private CADisplayLink? _momentumDisplayLink;
	private CADisplayLink? _activeScrollDisplayLink;
	private double _momentumVelocityX;
	private double _momentumVelocityY;
	// Sub-pixel accumulator: collects fractional pts across frames so inertia
	// decelerates smoothly all the way to InertiaMagnitudeThreshold instead of
	// stopping abruptly when velocity drops below 1 pt/frame.
	private double _inertiaPendingX;
	private double _inertiaPendingY;
	private double _lastGestureEndTime;
	private double _gestureBeganTime;
	private Point _scrollPosition;
	private VirtualKeyModifiers _scrollModifiers;
	private bool _isScrollReversed;
	private double _activeScrollPendingX;
	private double _activeScrollPendingY;
#endif
#pragma warning disable CS0067
	public event TypedEventHandler<object, PointerEventArgs>? PointerCaptureLost;
	public event TypedEventHandler<object, PointerEventArgs>? PointerEntered;
	public event TypedEventHandler<object, PointerEventArgs>? PointerExited;
	public event TypedEventHandler<object, PointerEventArgs>? PointerMoved;
	public event TypedEventHandler<object, PointerEventArgs>? PointerPressed;
	public event TypedEventHandler<object, PointerEventArgs>? PointerReleased;
	public event TypedEventHandler<object, PointerEventArgs>? PointerWheelChanged;
	public event TypedEventHandler<object, PointerEventArgs>? PointerCancelled; // Uno Only
#pragma warning restore CS0067

	public bool HasCapture => false;

#if !__IOS__
	public Point PointerPosition => default;

	public CoreCursor? PointerCursor
	{
		get => new(CoreCursorType.Arrow, 0);
		set { }
	}
#endif

	public void SetPointerCapture()
	{

	}

	public void SetPointerCapture(PointerIdentifier pointer)
	{
	}

	public void ReleasePointerCapture()
	{
	}

	public void ReleasePointerCapture(PointerIdentifier pointer)
	{
	}

	internal void TouchesBegan(UIView source, NSSet touches, UIEvent? evt)
	{
		try
		{
			TraceStart(source, touches);

			foreach (UITouch touch in touches)
			{
				if (IsRemoteTouch(touch) || TryHandleMouseTouch(source, touch, evt))
				{
					continue;
				}

				var args = CreatePointerEventArgs(source, touch, evt);

				TraceSingle(args);

				PointerPressed?.Invoke(this, args);
			}

			TraceEnd();
		}
		catch (Exception e)
		{
			TraceError(e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	internal void TouchesMoved(UIView source, NSSet touches, UIEvent? evt)
	{
		try
		{
			TraceStart(source, touches);

			foreach (UITouch touch in touches)
			{
				if (IsRemoteTouch(touch) || TryHandleMouseTouch(source, touch, evt))
				{
					continue;
				}

				var args = CreatePointerEventArgs(source, touch, evt);

				TraceSingle(args);

				PointerMoved?.Invoke(this, args);
			}

			TraceEnd();
		}
		catch (Exception e)
		{
			TraceError(e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	internal void TouchesEnded(UIView source, NSSet touches, UIEvent? evt)
	{
		try
		{
			TraceStart(source, touches);

			foreach (UITouch touch in touches)
			{
				if (IsRemoteTouch(touch) || TryHandleMouseTouch(source, touch, evt))
				{
					continue;
				}

				var args = CreatePointerEventArgs(source, touch, evt);

				TraceSingle(args);

				PointerReleased?.Invoke(this, args);
			}

			TraceEnd();
		}
		catch (Exception e)
		{
			TraceError(e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	internal void TouchesCancelled(UIView source, NSSet touches, UIEvent? evt)
	{
		try
		{
			TraceStart(source, touches);

			foreach (UITouch touch in touches)
			{
				if (IsRemoteTouch(touch) || TryHandleMouseTouch(source, touch, evt))
				{
					continue;
				}

				var args = CreatePointerEventArgs(source, touch, evt);

				TraceSingle(args);

				PointerCancelled?.Invoke(this, args);
			}

			TraceEnd();
		}
		catch (Exception e)
		{
			TraceError(e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

#if __IOS__
	internal void HandleScrollFromGesture(UIView source, UIPanGestureRecognizer gesture, bool isReversed, bool isDiscreteScroll)
	{
		try
		{
			_scrollModifiers = VirtualKeyHelper.FromModifierFlags(gesture.ModifierFlags);
			_isScrollReversed = isReversed;

			if (isDiscreteScroll)
			{
				HandleDiscreteScroll(source, gesture);
			}
			else
			{
				HandleContinuousScroll(source, gesture);
			}
		}
		catch (Exception e)
		{
			_trace?.Invoke($"</ScrollGesture error=true>\r\n" + e);
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	/// <summary>
	/// Handles discrete (mouse wheel) scroll gestures. Each notch is dispatched
	/// immediately with no accumulation, display link, or inertia.
	/// On iPadOS a single notch fires Began → Ended with no Changed event,
	/// so translation is read in both Changed and Ended to cover all cases.
	/// </summary>
	private void HandleDiscreteScroll(UIView source, UIPanGestureRecognizer gesture)
	{
		switch (gesture.State)
		{
			case UIGestureRecognizerState.Began:
				StopInertiaScrolling();
				BeginScroll(source, gesture);
				return;

			case UIGestureRecognizerState.Changed:
				// Rapid notches: iOS batches multiple notches into one gesture,
				// firing Changed for each. Scale and dispatch immediately.
				DispatchDiscreteTranslation(gesture.TranslationInView(source));
				gesture.SetTranslation(CGPoint.Empty, source);
				return;

			case UIGestureRecognizerState.Ended:
				// Single notch: iPadOS fires Began → Ended with no Changed.
				// For rapid notches, Changed already called SetTranslation,
				// so translation here is only the remaining delta.
				DispatchDiscreteTranslation(gesture.TranslationInView(source));
				RefreshHover();
				return;
		}
	}

	private void DispatchDiscreteTranslation(CGPoint translation)
	{
		if (_isMouseOver)
		{
			// Unlike a trackpad scroll, a wheel follows the mouse to another element.
			_scrollPosition = _mousePosition;
		}

		RaiseWheel(translation.X * DiscreteScrollScale, translation.Y * DiscreteScrollScale, isTouchPad: false);
	}

	private void BeginScroll(UIView source, UIPanGestureRecognizer gesture)
	{
		if (!_isMouseOver)
		{
			// The location of the gesture moves along with its translation, but the mouse does not.
			var location = gesture.LocationInView(source);
			var translation = gesture.TranslationInView(source);
			_mousePosition = new Point(location.X - translation.X, location.Y - translation.Y);

			// Avoids a PointerExited/PointerEntered flash on the first wheel event.
			RaiseMouseMoved();
		}

		_scrollPosition = _mousePosition;
	}

	private void RaiseWheel(double translationX, double translationY, bool isTouchPad)
	{
		var (delta, isHorizontal) = AppleUIKitWheelDelta.FromTranslation(translationX, translationY, _isScrollReversed);
		if (delta != 0)
		{
			PointerWheelChanged?.Invoke(this, CreateWheelEventArgs(_scrollPosition, delta, isHorizontal, isTouchPad, _scrollModifiers));
		}
	}

	/// <summary>
	/// Handles continuous (trackpad) scroll gestures. Deltas are accumulated
	/// and dispatched once per vsync via a display link to avoid starving the
	/// render pass. Inertia provides momentum after the gesture ends.
	/// </summary>
	private void HandleContinuousScroll(UIView source, UIPanGestureRecognizer gesture)
	{
		switch (gesture.State)
		{
			case UIGestureRecognizerState.Began:
				// Preserve momentum for rapid back-to-back flicks (within the
				// time window). For slower starts the previous inertia is stale.
				var timeSinceLastEnd = CoreAnimation.CAAnimation.CurrentMediaTime() - _lastGestureEndTime;
				if (timeSinceLastEnd <= RapidFlickWindowSeconds)
				{
					PauseInertiaScrolling();
				}
				else
				{
					StopInertiaScrolling();
				}

				_activeScrollPendingX = 0;
				_activeScrollPendingY = 0;
				_gestureBeganTime = CoreAnimation.CAAnimation.CurrentMediaTime();
				BeginScroll(source, gesture);
				return;

			case UIGestureRecognizerState.Changed:
				var translation = gesture.TranslationInView(source);
				gesture.SetTranslation(CGPoint.Empty, source);

				// Accumulate and defer dispatch to a display link so that
				// scroll events are processed once per vsync frame.
				_activeScrollPendingX += (double)translation.X;
				_activeScrollPendingY += (double)translation.Y;
				if (_activeScrollDisplayLink is null)
				{
					_activeScrollDisplayLink = CADisplayLink.Create(FlushContinuousScroll);
					_activeScrollDisplayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
				}
				return;

			case UIGestureRecognizerState.Ended:
				FlushContinuousScroll();
				StopActiveScrollDisplayLink();
				if (_scrollModifiers.HasFlag(VirtualKeyModifiers.Control))
				{
					// A zoom stops with the fingers.
					StopInertiaScrolling();
					RefreshHover();
					return;
				}

				// If the gesture lasted longer than the rapid-flick window, the preserved
				// momentum is unrelated to the current scroll — discard it.
				if (CoreAnimation.CAAnimation.CurrentMediaTime() - _gestureBeganTime > RapidFlickWindowSeconds)
				{
					_momentumVelocityX = 0;
					_momentumVelocityY = 0;
				}
				AccumulateInertiaScrolling(gesture.VelocityInView(source));
				return;

			case UIGestureRecognizerState.Cancelled:
			case UIGestureRecognizerState.Failed:
				StopActiveScrollDisplayLink();
				StopInertiaScrolling();
				RefreshHover();
				return;
		}
	}

	// Dispatch accumulated continuous (trackpad) scroll deltas as a single
	// PointerWheelChanged event, once per vsync frame. Uses sub-pixel accumulation
	// so fractional remainders carry over to the next frame.
	private void FlushContinuousScroll()
	{
		if (_activeScrollPendingX == 0 && _activeScrollPendingY == 0)
		{
			return;
		}

		if (_scrollModifiers.HasFlag(VirtualKeyModifiers.Control))
		{
			FlushContinuousZoom();
			return;
		}

		var scrollX = Math.Truncate(_activeScrollPendingX);
		var scrollY = Math.Truncate(_activeScrollPendingY);
		// Subtract only the integer part so the fractional remainder (e.g. 3.7 → 0.7)
		// carries over to the next frame. This preserves sub-pixel precision across
		// vsync frames, preventing choppy trackpad scroll at low velocities.
		_activeScrollPendingX -= scrollX;
		_activeScrollPendingY -= scrollY;

		if (scrollX == 0 && scrollY == 0)
		{
			return;
		}

		try
		{
			RaiseWheel(scrollX, scrollY, isTouchPad: true);
		}
		catch (Exception e)
		{
			StopActiveScrollDisplayLink();
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	// Ctrl + wheel zooms by a fixed step per event, so it needs whole notches rather than one event per frame.
	private void FlushContinuousZoom()
	{
		var notches = Math.Truncate(_activeScrollPendingY / DiscreteScrollLineSize);
		if (notches == 0)
		{
			return;
		}

		_activeScrollPendingX = 0;
		_activeScrollPendingY -= notches * DiscreteScrollLineSize;

		try
		{
			RaiseWheel(0, notches * DiscreteScrollLineSize * DiscreteScrollScale, isTouchPad: true);
		}
		catch (Exception e)
		{
			StopActiveScrollDisplayLink();
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	private void StopActiveScrollDisplayLink()
	{
		_activeScrollDisplayLink?.Invalidate();
		_activeScrollDisplayLink = null;
	}

	// Pause the display link but preserve velocity so the next gesture's Ended
	// can accumulate momentum rather than starting from zero.
	private void PauseInertiaScrolling()
	{
		_momentumDisplayLink?.Invalidate();
		_momentumDisplayLink = null;
		_inertiaPendingX = 0;
		_inertiaPendingY = 0;
	}

	// Add the new gesture velocity to any preserved momentum, then (re)start the
	// display link. Called on gesture Ended so repeated quick flicks accumulate.
	private void AccumulateInertiaScrolling(CGPoint velocity)
	{
		var newVX = velocity.X / InertiaVelocityScale;
		var newVY = velocity.Y / InertiaVelocityScale;

		// If the new gesture ends in the opposite direction from preserved momentum,
		// discard the old momentum so it does not fight the user's intended direction.
		if (newVX != 0 && Math.Sign(newVX) != Math.Sign(_momentumVelocityX))
		{
			_momentumVelocityX = 0;
		}

		if (newVY != 0 && Math.Sign(newVY) != Math.Sign(_momentumVelocityY))
		{
			_momentumVelocityY = 0;
		}

		_momentumVelocityX += newVX;
		_momentumVelocityY += newVY;
		_momentumVelocityX = Math.Clamp(_momentumVelocityX, -InertiaMaxVelocity, InertiaMaxVelocity);
		_momentumVelocityY = Math.Clamp(_momentumVelocityY, -InertiaMaxVelocity, InertiaMaxVelocity);
		_lastGestureEndTime = CoreAnimation.CAAnimation.CurrentMediaTime();
		_momentumDisplayLink = CADisplayLink.Create(UpdateInertiaScrolling);
		_momentumDisplayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
	}

	private void StopInertiaScrolling()
	{
		_momentumDisplayLink?.Invalidate();
		_momentumDisplayLink = null;
		_momentumVelocityX = 0;
		_momentumVelocityY = 0;
		_inertiaPendingX = 0;
		_inertiaPendingY = 0;
	}

	private void UpdateInertiaScrolling()
	{
		_momentumVelocityX *= InertiaDecelerationRate;
		_momentumVelocityY *= InertiaDecelerationRate;

		var magnitude = Math.Sqrt(_momentumVelocityX * _momentumVelocityX + _momentumVelocityY * _momentumVelocityY);
		if (magnitude < InertiaMagnitudeThreshold)
		{
			StopInertiaScrolling();

			try
			{
				RefreshHover();
			}
			catch (Exception e)
			{
				Application.Current.RaiseRecoverableUnhandledException(e);
			}

			return;
		}

		// Accumulate sub-pixel motion so inertia decelerates smoothly all the way
		// to InertiaMagnitudeThreshold instead of stopping abruptly when velocity
		// drops below 1 pt/frame (the old integer-truncation early-stop at ~60 pt/s).
		_inertiaPendingX += _momentumVelocityX;
		_inertiaPendingY += _momentumVelocityY;

		var scrollX = Math.Truncate(_inertiaPendingX);
		var scrollY = Math.Truncate(_inertiaPendingY);

		if (scrollX == 0 && scrollY == 0)
			return; // sub-pixel this frame — keep display link running

		_inertiaPendingX -= scrollX;
		_inertiaPendingY -= scrollY;

		try
		{
			RaiseWheel(scrollX, scrollY, isTouchPad: true);
		}
		catch (Exception e)
		{
			StopInertiaScrolling();
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}
#endif

	// The Siri Remote touch surface is not a pointer: it drives focus through TvRemoteInputHandler.
	private static bool IsRemoteTouch(UITouch touch)
#if __TVOS__
		=> touch.Type == UITouchType.Indirect;
#else
		=> false;
#endif

	private bool TryHandleMouseTouch(UIView source, UITouch touch, UIEvent? evt)
	{
#if __IOS__
		if (touch.Type == UITouchType.IndirectPointer)
		{
			OnMouseTouch(source, touch, evt);
			return true;
		}
#endif

		return false;
	}

	private PointerEventArgs CreatePointerEventArgs(UIView source, UITouch touch, UIEvent? evt)
	{
#if __TVOS__
		var position = touch.LocationInView(source);
#else
		var position = touch.GetPreciseLocation(source);
#endif
		var pointerDeviceType = touch.Type.ToPointerDeviceType();
		var isInContact = touch.Phase == UITouchPhase.Began
			|| touch.Phase == UITouchPhase.Moved
			|| touch.Phase == UITouchPhase.Stationary;
		var pointerDevice = PointerDevice.For(pointerDeviceType);
		var id = (uint)(int)touch.Handle;
		var properties = new PointerPointProperties
		{
			IsLeftButtonPressed = isInContact,
			IsRightButtonPressed = false,
			IsMiddleButtonPressed = false,
			IsXButton1Pressed = false,
			IsXButton2Pressed = false,
			PointerUpdateKind = touch.Phase switch
			{
				UITouchPhase.Began => PointerUpdateKind.LeftButtonPressed,
				UITouchPhase.Ended => PointerUpdateKind.LeftButtonReleased,
				_ => PointerUpdateKind.Other
			},
			IsBarrelButtonPressed = false,
			IsEraser = false,
			IsHorizontalMouseWheel = false,
			IsPrimary = true,
			IsInRange = true,
			Orientation = 0,
			Pressure = (float)(touch.Force / touch.MaximumPossibleForce),
			TouchConfidence = isInContact,
		};

		var frameId = PointerHelpers.ToFrameId(touch.Timestamp);
		var timestamp = PointerHelpers.ToTimestamp(touch.Timestamp);
		var pointerPoint = new PointerPoint(
			frameId,
			timestamp,
			pointerDevice,
			id,
			position,
			position,
			isInContact,
			properties);
		return new PointerEventArgs(pointerPoint, GetModifiers(evt));
	}

	private static VirtualKeyModifiers GetModifiers(UIEvent? evt)
		=> evt is null ? VirtualKeyModifiers.None : VirtualKeyHelper.FromModifierFlags(evt.ModifierFlags);

	#region Tracing
	private static readonly Action<string>? _trace = typeof(AppleUIKitCorePointerInputSource).Log().IsTraceEnabled()
		? typeof(AppleUIKitCorePointerInputSource).Log().Trace
		: null;

	private void TraceStart(UIView source, NSSet touches, [CallerMemberName] string action = "")
#if __TVOS__
		=> _trace?.Invoke($"<{action} touches={touches.Count} src={source.GetDebugName()}>");
#else
		=> _trace?.Invoke($"<{action} touches={touches.Count} src={source.GetDebugName()} multi={source.MultipleTouchEnabled} exclusive={source.ExclusiveTouch}>");
#endif

	private void TraceSingle(PointerEventArgs args, [CallerMemberName] string action = "")
		=> _trace?.Invoke($"{action}: {args}>");

	private void TraceEnd([CallerMemberName] string action = "")
		=> _trace?.Invoke($"</{action}>");

	private void TraceError(Exception error, [CallerMemberName] string action = "")
		=> _trace?.Invoke($"</{action} error=true>\r\n" + error);
	#endregion
}
