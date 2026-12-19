#if UNO_HAS_MANAGED_POINTERS
#nullable enable

using System.Collections.Generic;
using Windows.Devices.Input;
using Windows.Foundation;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;

namespace Uno.UI.Xaml.Core;

internal partial class InputManager
{
	internal partial class PointerManager
	{
		// WinUI reports, on the PointerReleased of a touch or pen hold, that a RightTapped follows (PointerRoutedEventArgs.GestureFollowing),
		// so the controls wait for it instead of acting on the release. Each UIElement recognizer only decides on the up once it has
		// raised its own PointerReleased, so the prediction is made from what is known of the press, and a RightTapped is raised if no recognizer did.
		private sealed class PressedGesture(UIElement source, ulong timestamp, Point position)
		{
			public UIElement Source { get; } = source;

			public ulong Timestamp { get; } = timestamp;

			// In the window, like the positions the recognizers measure the tap range on.
			public Point Position { get; } = position;

			public bool HasMovedOutOfTapRange { get; set; }

			// A recognizer raised Holding for the press: the holding timer can elapse before the pointer timestamps do.
			public bool IsHoldingStarted { get; set; }

			// A gesture of the press was completed (e.g. by a hyperlink) before the release: it is not predicted to be a hold.
			public bool IsGestureCompleted { get; set; }

			public bool IsRightTapRaised { get; set; }
		}

		private readonly Dictionary<PointerIdentifier, PressedGesture> _pressedGestures = new();

		private void TrackPressedGesture(PointerRoutedEventArgs routedArgs, UIElement source)
		{
			var point = routedArgs.GetCurrentPoint(null);

			// Like the recognizers, only a left button (or contact) press can be a hold: another one is the barrel button right-tap.
			if (!WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold
				|| point.PointerDeviceType is not (PointerDeviceType.Touch or PointerDeviceType.Pen)
				|| !point.Properties.IsLeftButtonPressed)
			{
				return;
			}

			_pressedGestures[point.Pointer] = new PressedGesture(source, point.Timestamp, point.RawPosition);
		}

		private void UpdatePressedGesture(PointerRoutedEventArgs routedArgs)
		{
			if (_pressedGestures.Count != 0
				&& _pressedGestures.TryGetValue(routedArgs.Pointer.UniqueId, out var press)
				&& !press.HasMovedOutOfTapRange)
			{
				press.HasMovedOutOfTapRange = GestureRecognizer.IsOutOfTapRange(press.Position, routedArgs.GetCurrentPoint(null).RawPosition);
			}
		}

		private GestureModes GetGestureFollowing(PointerRoutedEventArgs routedArgs)
		{
			if (_pressedGestures.Count == 0
				|| !_pressedGestures.TryGetValue(routedArgs.Pointer.UniqueId, out var press)
				|| press.HasMovedOutOfTapRange
				|| press.IsGestureCompleted)
			{
				return GestureModes.None;
			}

			var up = routedArgs.GetCurrentPoint(null);

			return !GestureRecognizer.IsOutOfTapRange(press.Position, up.RawPosition)
				&& (press.IsHoldingStarted || GestureRecognizer.IsLongPress(press.Timestamp, up.Timestamp))
					? GestureModes.RightTapped
					: GestureModes.None;
		}

		/// <summary>
		/// Gets the element a touch or pen press landed on, until the pointer is released.
		/// </summary>
		/// <remarks>
		/// A RightTapped is raised from it, like on WinUI where the gesture is tracked on the element from the press: the element
		/// under the pointer on release can be unrelated (e.g. the overlay of a flyout opened by the hold).
		/// </remarks>
		internal UIElement? GetPressedGestureSource(PointerIdentifier pointer)
			=> _pressedGestures.TryGetValue(pointer, out var press) && press.Source.XamlRoot is not null
				? press.Source
				: null;

		/// <summary>
		/// Tells that a recognizer raised Holding for a pointer: the press is a hold even if the pointer timestamps did not advance yet.
		/// </summary>
		internal void NotifyHoldingStarted(PointerIdentifier pointer)
		{
			if (_pressedGestures.TryGetValue(pointer, out var press))
			{
				press.IsHoldingStarted = true;
			}
		}

		/// <summary>
		/// Tells that the gesture of the pointer being dispatched was completed, so no RightTapped follows its release.
		/// </summary>
		internal void NotifyGestureCompleted()
		{
			if (_pressedGestures.Count != 0
				&& Current is { } current
				&& _pressedGestures.TryGetValue(current.Pointer.UniqueId, out var press))
			{
				press.IsGestureCompleted = true;
			}
		}

		/// <summary>
		/// Tells that a recognizer raised the RightTapped of a pointer, so it is not raised again once PointerReleased has bubbled.
		/// </summary>
		internal void NotifyRightTapRaised(PointerIdentifier pointer)
		{
			if (_pressedGestures.TryGetValue(pointer, out var press))
			{
				press.IsRightTapRaised = true;
			}
		}

		/// <summary>
		/// Raises the RightTapped which the controls were told to wait for, when no recognizer did
		/// (a recognizer only raises it if its element, or one of its ancestors, listens to RightTapped or ContextRequested).
		/// </summary>
		private void RaiseExpectedRightTap(PointerRoutedEventArgs routedArgs)
		{
			if (routedArgs.GestureFollowing != GestureModes.RightTapped
				|| !_pressedGestures.TryGetValue(routedArgs.Pointer.UniqueId, out var press)
				|| press.IsRightTapRaised)
			{
				return;
			}

			press.IsRightTapRaised = true;

			var source = press.Source.XamlRoot is not null ? press.Source : routedArgs.OriginalSource as UIElement;
			source?.RaiseRightTappedForHold(routedArgs.Pointer, press.Position);
		}

		private void ForgetPressedGesture(PointerIdentifier pointer)
		{
			if (_pressedGestures.Count != 0)
			{
				_pressedGestures.Remove(pointer);
			}
		}
	}
}
#endif
