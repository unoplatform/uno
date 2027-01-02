#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;

using Uno;
using Uno.Foundation.Logging;

#if IS_UNO_UI_PROJECT
namespace Microsoft.UI.Input
#else
namespace Windows.UI.Input
#endif
{
	public partial class GestureRecognizer
	{
		public static bool IsOutOfTapRange(Point p1, Point p2)
			=> Math.Abs(p1.X - p2.X) > TapMaxXDelta
			   || Math.Abs(p1.Y - p2.Y) > TapMaxYDelta;

		/// <summary>
		/// This is the state machine which handles the gesture ([Double|Right]Tapped and Holding gestures)
		/// </summary>
		private class Gesture
		{
			private readonly GestureRecognizer _recognizer;
			private readonly Point _downTapRangePosition;
			private DispatcherQueueTimer? _holdingTimer;
			private HoldingState? _holdingState;
			private readonly object? _source;
			private readonly ulong _pressId = _currentPressId;
			private readonly bool _isDoubleTapEnabled;
			private bool _isPartOfDoubleTap;

			public ulong PointerIdentifier { get; }

			public PointerDeviceType PointerType { get; }

			public global::Microsoft.UI.Input.PointerPoint Down { get; }

			public global::Microsoft.UI.Input.PointerPoint? Up { get; private set; }

			public bool IsCompleted { get; private set; }

			public bool IsDoubleTap { get; }

			public bool HasMovedOutOfTapRange { get; private set; }

			public bool HasChangedPointerIdentifier { get; private set; }

			public bool HasExceedMinHoldPressure { get; private set; }

			internal GestureSettings Settings
			{
				get;
				private set;
			}

			public Gesture(GestureRecognizer recognizer, global::Microsoft.UI.Input.PointerPoint down, bool isDoubleTapEnabled, bool isPartOfDoubleTap, object? source)
			{
				_recognizer = recognizer;
				_source = source;
				_isDoubleTapEnabled = isDoubleTapEnabled;
				Settings = recognizer.GetPressSettings(isDoubleTapEnabled, source);

				Down = down;
				_downTapRangePosition = recognizer.GetTapRangePosition(down);
				PointerIdentifier = GetPointerIdentifier(down);
				PointerType = (PointerDeviceType)down.PointerDevice.PointerDeviceType;

				if (isPartOfDoubleTap)
				{
					JoinDoubleTap();
					if (IsCompleted)
					{
						return;
					}
				}

				// This is how WinUI behaves: it will fire the double tap
				// on Down for a double tap instead of the Up.
				if (TryRecognizeMultiTap())
				{
					IsDoubleTap = true;
					if (_recognizer._gestureSettings.HasFlag(GestureSettings.DoubleTap))
					{
						// An element that listens to DoubleTapped: its double-tap ends the gesture of the press, as it always did.
						IsCompleted = true;
					}
					else
					{
						// A double-tap from IsDoubleTapEnabled alone: the press is no tap, but it can still be held (touch right-tap and context menu).
						_isPartOfDoubleTap = true;
						PreventGestures(GestureSettings.Tap | GestureSettings.DoubleTap);
						if (!IsCompleted && SupportsHolding())
						{
							StartHoldingTimer();
						}
					}
				}
				else if (SupportsHolding())
				{
					StartHoldingTimer();
				}
			}

			public void ProcessMove(global::Microsoft.UI.Input.PointerPoint point)
			{
				if (IsCompleted)
				{
					return;
				}

				// Update internal state
				HasMovedOutOfTapRange = HasMovedOutOfTapRange || IsOutOfTapRange(_downTapRangePosition, _recognizer.GetTapRangePosition(point));
				HasChangedPointerIdentifier |= PointerIdentifier != GetPointerIdentifier(point);
				HasExceedMinHoldPressure |= point.Properties.Pressure >= HoldMinPressure;

				// Process the pointer
#if IS_UNO_UI_PROJECT
				if (_holdingTimer is not null && !HasMovedOutOfTapRange && !HasChangedPointerIdentifier && IsLongPress(Down, point))
				{
					// As on the timer's tick: the hold is raised once, bubbling from the deepest element, also when a move gets there before the timers.
					foreach (var deeper in GetDescendantHoldsOfSamePress(this))
					{
						deeper.OnHoldingTimeElapsed();
					}

					if (IsCompleted)
					{
						return;
					}
				}
#endif

				TryUpdateHolding(point);
			}

			public void ProcessUp(global::Microsoft.UI.Input.PointerPoint up)
			{
				if (IsCompleted)
				{
					return;
				}

				// Update internal state
				IsCompleted = true;
				Up = up;

				// Process the pointer
				TryEndHolding(HoldingState.Completed);
				TryRecognize();
			}

			public void ProcessComplete()
			{
				if (IsCompleted)
				{
					return;
				}

				// Update internal state
				IsCompleted = true;

				// Process the pointer
				TryEndHolding(HoldingState.Canceled);
				TryRecognize();
			}

			/// <summary>
			/// Ends the gesture as a cancel would, without recognizing a tap: only a hold that started ends, as canceled.
			/// </summary>
			public void Abort()
			{
				IsCompleted = true;
				TryEndHolding(HoldingState.Canceled);
			}

			/// <summary>
			/// Ends the gesture without raising anything, not even the end of a hold that started.
			/// </summary>
			public void Drop()
			{
				IsCompleted = true;
				StopHoldingTimer();
			}

			/// <summary>
			/// Makes this press part of a double-tap that another recognizer raised for two presses on the same element:
			/// like on WinUI, it is neither a tap nor a double-tap, and it ends this recognizer's run of taps.
			/// </summary>
			public void JoinDoubleTap()
			{
				_isPartOfDoubleTap = true;
				_recognizer._lastSingleTap = default;
				PreventGestures(GestureSettings.Tap | GestureSettings.DoubleTap);
			}

			public void PreventGestures(GestureSettings gestures)
			{
				if ((gestures & GestureSettings.Hold) != 0)
				{
					StopHoldingTimer();
				}

				Settings &= ~gestures;
				if (Settings == GestureSettings.None)
				{
					IsCompleted = true;
				}
			}

			private void TryRecognize()
			{
				var recognized = TryRecognizeRightTap() // We check right tap first as for touch a right tap is a press and hold of the finger :)
					|| TryRecognizeTap();

				if (!recognized && _recognizer._log.IsEnabled(LogLevel.Debug))
				{
					_recognizer._log.Debug("No gesture recognized");
				}
			}

			private bool TryRecognizeTap()
			{
				var isTapGesture = IsTapGesture(LeftButton, this);
				if (isTapGesture && !_isPartOfDoubleTap)
				{
					// Returning before the single tap is recorded also prevents the hold from starting a double-tap.
					if (_recognizer.SuppressesTapOnHold && PointerType is PointerDeviceType.Touch or PointerDeviceType.Pen && IsHeld())
					{
						if (_recognizer._log.IsEnabled(LogLevel.Debug))
						{
							_recognizer._log.Debug($"{_recognizer.Owner}: {PointerType} hold of {Up!.Timestamp - Down.Timestamp} µs (holding: {_holdingState}) is not a tap.");
						}

						return false;
					}

					// Note: Up cannot be 'null' here!
					// Like WinUI, which resets an element's tracker when its IsDoubleTapEnabled changes (ElementGestureTracker::SetConfiguration),
					// a tap made while double-taps were disabled doesn't start one.
					_recognizer._lastSingleTap = _isDoubleTapEnabled ? (PointerIdentifier, Up!.Timestamp, _recognizer.GetTapRangePosition(Up)) : default;
					_recognizer._lastSingleTapSource = _source;
					_recognizer._lastSingleTapPressId = _isDoubleTapEnabled ? _pressId : 0;

					if (Settings.HasFlag(GestureSettings.Tap))
					{
						_recognizer.Tapped?.Invoke(_recognizer, new TappedEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition, tapCount: 1));
						return true;
					}
				}

				return false;
			}

			private bool TryRecognizeMultiTap()
			{
				if (Settings.HasFlag(GestureSettings.DoubleTap) && _recognizer.IsMultiTapGesture(Down))
				{
					_recognizer._lastSingleTap = default; // The Recognizer supports only double tap, even on UWP
					_recognizer.Tapped?.Invoke(_recognizer, new TappedEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition, tapCount: 2)
					{
						IsDoubleTapOfSameElement = _source is not null && ReferenceEquals(_source, _recognizer._lastSingleTapSource),
					});

					return true;
				}
				else
				{
					return false;
				}
			}

			private bool TryRecognizeRightTap()
			{
				if (Settings.HasFlag(GestureSettings.RightTap) && IsRightTapGesture(this, out var isLongPress))
				{
					_recognizer.RightTapped?.Invoke(_recognizer, new RightTappedEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition));

					return true;
				}
				else
				{
					return false;
				}
			}

			private void TryUpdateHolding(global::Microsoft.UI.Input.PointerPoint? current = null, bool timeElapsed = false)
			{
				Debug.Assert(timeElapsed || current != null);

				if (HasMovedOutOfTapRange)
				{
					StopHoldingTimer();

					var currentState = _holdingState;
					_holdingState = HoldingState.Canceled;

					if (currentState == HoldingState.Started)
					{
						_recognizer.Holding?.Invoke(
							_recognizer,
							new HoldingEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition, HoldingState.Canceled));
					}
				}
				else if (SupportsHolding()
					&& _holdingState is null
					&& (timeElapsed || IsLongPress(Down, current!))
					&& IsBeginningOfTapGesture(LeftButton, this))
				{
					StopHoldingTimer();

					_holdingState = HoldingState.Started;
					if (_recognizer.SuppressesTapOnHold)
					{
						_lastHeldPress = (Down.Pointer, Down.Timestamp);
					}

					_recognizer.Holding?.Invoke(
						_recognizer,
						new HoldingEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition, HoldingState.Started));
				}
			}

			// Holding and Tapped are mutually exclusive: once Holding was raised for the press, by this or another UIElement recognizer, it is a hold.
			private bool IsHeld()
				=> Up is { } up
					&& (_recognizer.SuppressesTapOnHold
						? _holdingState is not null || IsHold(Down.Pointer, Down.Timestamp, up.Timestamp)
						: IsLongPress(Down, up));

			private void TryEndHolding(HoldingState state)
			{
				Debug.Assert(state != HoldingState.Started);

				StopHoldingTimer();

				if (_holdingState == HoldingState.Started)
				{
					_holdingState = state;
					_recognizer.Holding?.Invoke(_recognizer, new HoldingEventArgs(Down.PointerId, PointerType, Down.Position, Down.RawPosition, state));
				}
			}

			#region Holding timer
			private bool SupportsHolding()
				=> PointerType switch
				{
					PointerDeviceType.Mouse => Settings.HasFlag(GestureSettings.HoldWithMouse),
					_ => Settings.HasFlag(GestureSettings.Hold)
				};

			private void StartHoldingTimer()
			{
				// Keeps the timer and its PendingHolds entry one-to-one.
				StopHoldingTimer();

				_holdingTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
				_holdingTimer.Interval = TimeSpan.FromMicroseconds(HoldMinDelayMicroseconds);
				_holdingTimer.State = this;
				_holdingTimer.Tick += OnHoldingTimerTick;
				_holdingTimer.Start();
				PendingHolds.Add(this);
			}

			private void StopHoldingTimer()
			{
				if (_holdingTimer is { } timer)
				{
					timer.Stop();
					_holdingTimer = null;
					PendingHolds.Remove(this);
				}
			}

			private static void OnHoldingTimerTick(DispatcherQueueTimer timer, object _)
			{
				var gesture = (Gesture)timer.State;

#if IS_UNO_UI_PROJECT
				// Each element which listens to Holding runs its own timer for the press, and they can tick in any order.
				// Like WinUI, the hold must be raised once, bubbling from the deepest element (which prevents its ancestors' hold).
				foreach (var deeper in GetDescendantHoldsOfSamePress(gesture))
				{
					deeper.OnHoldingTimeElapsed();
				}
#endif

				gesture.OnHoldingTimeElapsed();
			}

			private void OnHoldingTimeElapsed()
			{
				StopHoldingTimer();
				if (IsCompleted)
				{
					// Dropped (its owner left the tree) by a Holding handler of a deeper element raised from the same tick.
					return;
				}

				TryUpdateHolding(timeElapsed: true);
			}

#if IS_UNO_UI_PROJECT
			// The pending holds of the same press owned by descendants of the gesture's owner, deepest first.
			private static Gesture[] GetDescendantHoldsOfSamePress(Gesture gesture)
			{
				if (PendingHolds.Count < 2 || gesture._recognizer.Owner is not global::Microsoft.UI.Xaml.UIElement owner)
				{
					return [];
				}

				return PendingHolds
					.Where(other => other != gesture
						&& other.PointerIdentifier == gesture.PointerIdentifier
						&& other.Down.Timestamp == gesture.Down.Timestamp)
					.Select(other => (other, depth: GetDepthBelow(other._recognizer.Owner as global::Microsoft.UI.Xaml.UIElement, owner)))
					.Where(x => x.depth > 0)
					.OrderByDescending(x => x.depth)
					.Select(x => x.other)
					.ToArray();
			}

			// The number of levels between the ancestor and the element, 0 if the element is not one of its descendants.
			private static int GetDepthBelow(global::Microsoft.UI.Xaml.UIElement? element, global::Microsoft.UI.Xaml.UIElement ancestor)
			{
				var depth = 0;
				for (var current = element; current is not null; current = global::Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current) as global::Microsoft.UI.Xaml.UIElement)
				{
					if (current == ancestor)
					{
						return depth;
					}

					depth++;
				}

				return 0;
			}
#endif
			#endregion

			#region Gestures recognition (static helpers that defines the actual gestures behavior)

			// The beginning of a Tap gesture is: 1 down -> * moves close to the down with same buttons pressed
			private static bool IsBeginningOfTapGesture(CheckButton isExpectedButton, Gesture points)
			{
				if (!isExpectedButton(points.Down)) // We validate only the start as for other points we validate the full pointer identifier
				{
					return false;
				}

				// Validate tap gesture
				// Note: There is no limit for the duration of the tap!
				if (points.HasMovedOutOfTapRange || points.HasChangedPointerIdentifier)
				{
					return false;
				}

				return true;
			}

			// A Tap gesture is: 1 down -> * moves close to the down with same buttons pressed -> 1 up
			private static bool IsTapGesture(CheckButton isExpectedButton, Gesture points)
			{
				if (points.Up == null) // no tap if no up!
				{
					return false;
				}

				// Validate that all the intermediates points are valid
				if (!IsBeginningOfTapGesture(isExpectedButton, points))
				{
					return false;
				}

				// For the pointer up, we check only the distance, as it's expected that the pressed button changed!
				if (IsOutOfTapRange(points._downTapRangePosition, points._recognizer.GetTapRangePosition(points.Up)))
				{
					return false;
				}

				return true;
			}

			private static bool IsRightTapGesture(Gesture points, out bool isLongPress)
			{
				switch (points.PointerType)
				{
					case PointerDeviceType.Touch:
						var isLeftTap = IsTapGesture(LeftButton, points);
						if (isLeftTap && points.IsHeld())
						{
							isLongPress = true;
							return true;
						}
						isLongPress = false;
						return false;

					case PointerDeviceType.Pen:
						if (IsTapGesture(BarrelButton, points))
						{
							isLongPress = false;
							return true;
						}

						// Some pens does not have a barrel button, so we also allow long press (and anyway it's the UWP behavior)
						if (IsTapGesture(LeftButton, points) && points.IsHeld())
						{
							isLongPress = true;
							return true;
						}

						isLongPress = false;
						return false;

					case PointerDeviceType.Mouse:
						if (IsTapGesture(RightButton, points))
						{
							isLongPress = false;
							return true;
						}
						isLongPress = false;
						return false;

					default:
						isLongPress = false;
						return false;
				}
			}

			private static bool IsLongPress(global::Microsoft.UI.Input.PointerPoint down, global::Microsoft.UI.Input.PointerPoint current)
				=> GestureRecognizer.IsLongPress(down.Timestamp, current.Timestamp);
			#endregion
		}
	}
}
