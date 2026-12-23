using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;

using Uno.Disposables;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno;
using Windows.Devices.Haptics;
using Uno.UI.Input;

#if IS_UNO_UI_PROJECT
namespace Microsoft.UI.Input
#else
namespace Windows.UI.Input
#endif
{
	public partial class GestureRecognizer
	{
		private const int _defaultGesturesSize = 2; // Number of pointers before we have to resize the gestures dictionary

		internal const int TapMaxXDelta = 10;
		internal const int TapMaxYDelta = 10;

		internal const ulong MultiTapMaxDelayMicroseconds = 500000;

		internal const long HoldMinDelayMicroseconds = 800000;
		internal const float HoldMinPressure = .75f;

		internal const long DragWithTouchMinDelayMicroseconds = 300000; // https://docs.microsoft.com/en-us/windows/uwp/design/input/drag-and-drop#open-a-context-menu-on-an-item-you-can-drag-with-touch

		private readonly Logger _log;
		private IDictionary<PointerIdentifier, Gesture> _gestures = new Dictionary<PointerIdentifier, Gesture>(_defaultGesturesSize);
		private Manipulation _manipulation;
		private GestureSettings _gestureSettings = GestureSettings.Tap; // On WinUI, Tap is always raised no matter the flag set on the recognizer
		private bool _isManipulationOrDragEnabled;

		public GestureSettings GestureSettings
		{
			get => _gestureSettings;
			set
			{
				_gestureSettings = value;
				_isManipulationOrDragEnabled = (value & (GestureSettingsHelper.Manipulations | GestureSettingsHelper.DragAndDrop)) != 0;
			}
		}

		public bool IsActive => _gestures.Count > 0 || _manipulation != null;

		/// <summary>
		/// Indicates that the pointer of the last processed down event landed while a manipulation was coasting,
		/// i.e. that press is what aborted the inertia.
		/// This is informative only: the gestures of that press are still recognized as usual, like on WinUI where
		/// gesture recognition is independent of the inertia of another element. Owners which want the OS-like
		/// "the first press only stops the momentum" behavior opt into it explicitly
		/// (cf. Uno.UI.Xaml.ManipulationExtensions.IsTapToStopInertiaEnabled).
		/// </summary>
		internal bool LastDownStoppedInertia { get; private set; }

		internal bool IsTracking(PointerIdentifier pointer)
			=> _gestures.ContainsKey(pointer) || _manipulation?.IsActive(pointer) is true;

		/// <summary>
		/// Defines which suspicious cases should be patched by the gesture recognizer.
		/// </summary>
		[UnoOnly]
		[EditorBrowsable(EditorBrowsableState.Advanced)]
		public GestureRecognizerSuspiciousCases PatchCases { get; set; } = WinRTFeatureConfiguration.GestureRecognizer._defaultPatchSuspiciousCases;

		/// <summary>
		/// Reports every pointer move as a manipulation delta, instead of accumulating until the
		/// per-device delta threshold is crossed.
		/// </summary>
		/// <remarks>
		/// Set for the direct-manipulation (scrolling) recognizer only. The threshold exists to bound the
		/// volume of public ManipulationDelta events, but on the scroll path it acts as a motion quantizer:
		/// content does not move until 2 logical px have accumulated, then jumps by the whole amount. A slow
		/// drag therefore advances every other frame. Inertia already bypasses the threshold for the same reason.
		/// </remarks>
		internal bool ReportsUnquantizedDeltas { get; init; }

		/// <summary>
		/// Never reports a touch or pen hold as a tap, even when <see cref="GestureSettings.RightTap"/> is not enabled.
		/// </summary>
		/// <remarks>
		/// Set for UIElement recognizers (unless opted out with <see cref="WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold"/>):
		/// on WinUI, Tapped and Holding are mutually exclusive and a touch or pen hold is followed by a RightTapped.
		/// It also makes a press for which Holding was raised a hold, for the right-tap too. Other recognizers keep detecting holds from the timestamps only.
		/// </remarks>
		internal bool SuppressesTapOnHold { get; init; }

		/// <summary>
		/// Measures the tap, double-tap, hold and drag-start ranges on the <see cref="PointerPoint.RawPosition"/>
		/// instead of the <see cref="PointerPoint.Position"/>.
		/// </summary>
		/// <remarks>
		/// Set for UIElement recognizers: they get positions relative to the element, which can move along with the pointer
		/// (e.g. content scrolled through manipulation events), while the raw position is relative to the window.
		/// On WinUI, the recognizer of an element gets positions relative to the root.
		/// </remarks>
		internal bool MeasuresTapRangeInWindow { get; init; }

		// The press (pointer and down timestamp) for which a UIElement recognizer last raised Holding.
		// A single slot: when two fingers hold at once, the first one's release falls back to its timestamps.
		private static (PointerIdentifier Pointer, ulong Timestamp) _lastHeldPress;

		// The gestures whose holding timer is running; per UI thread, like the timers themselves.
		[ThreadStatic]
		private static List<Gesture> _pendingHolds;

		private static List<Gesture> PendingHolds => _pendingHolds ??= new();

		/// <summary>
		/// Determines whether a press is a hold: it lasted longer than <see cref="HoldMinDelayMicroseconds"/>,
		/// or a UIElement recognizer already raised Holding for it (the holding timer can elapse before the pointer timestamps do).
		/// </summary>
		internal static bool IsHold(PointerIdentifier pointer, ulong pressedTimestamp, ulong currentTimestamp)
			=> IsLongPress(pressedTimestamp, currentTimestamp)
				|| _lastHeldPress == (pointer, pressedTimestamp);

		internal static bool IsLongPress(ulong pressedTimestamp, ulong currentTimestamp)
			=> currentTimestamp - pressedTimestamp > HoldMinDelayMicroseconds;

		internal bool IsDragging => _manipulation?.IsDragManipulation ?? false;

		/// <summary>
		/// This is the owner provided in the ctor. It might be `null` if none provided.
		/// It's purpose it to allow usage of static event handlers.
		/// </summary>
		internal object Owner { get; }

		public GestureRecognizer()
		{
			_log = this.Log();
		}

		internal GestureRecognizer(object owner)
			: this()
		{
			Owner = owner;
		}

		public void ProcessDownEvent(global::Microsoft.UI.Input.PointerPoint value)
			=> ProcessDownEvent(value, isDoubleTapEnabled: true, isPartOfDoubleTap: false, source: null);

		/// <param name="isDoubleTapEnabled">False when the element under the pointer doesn't allow this press to make a double-tap, whatever the <see cref="GestureSettings"/>.</param>
		/// <param name="isPartOfDoubleTap">Whether this press is the second press of a double-tap of two presses on the same element that another recognizer raises.</param>
		/// <param name="source">An identity of the element the press hit, compared by reference, which must not keep the element alive. Null (an app-owned recognizer) never makes a double-tap one of the same element.</param>
		internal void ProcessDownEvent(global::Microsoft.UI.Input.PointerPoint value, bool isDoubleTapEnabled, bool isPartOfDoubleTap, object source)
		{
			// Must be evaluated before the manipulation is updated below, as a press which lands while the
			// manipulation is coasting aborts it.
			LastDownStoppedInertia = _isManipulationOrDragEnabled && _manipulation?.IsCoasting is true;

			// Sanity validation. This is pretty important as the Gesture now has an internal state for the Holding state.
			if (_gestures.TryGetValue(value.Pointer, out var previousGesture))
			{
				if (_log.IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"{Owner} Inconsistent state, we already have a pending gesture for a pointer that is going down. Abort the previous gesture.");
				}
				previousGesture.ProcessComplete();
			}

			// Create a Gesture responsible to recognize single-pointer gestures
			var gesture = new Gesture(this, value, isDoubleTapEnabled, isPartOfDoubleTap, source);
#if IS_UNO_UI_PROJECT
			if (Owner is global::Microsoft.UI.Xaml.UIElement { IsActiveInVisualTree: false })
			{
				// A handler of the gesture (DoubleTapped) removed the owner from the live tree: it keeps nothing of the press, not even a ManipulationStarting.
				gesture.Drop();
				return;
			}
#endif

			if (gesture.IsDoubleTap && gesture.IsCompleted)
			{
				if (previousGesture != null)
				{
					_gestures.Remove(value.Pointer);
				}
			}
			else
			{
				_gestures[value.Pointer] = gesture;
			}

			// Create or update a Manipulation responsible to recognize multi-pointer and drag gestures.
			// Also for the second press of a double-tap: tap, then a quick press and drag still drags.
			if (_isManipulationOrDragEnabled)
			{
				Manipulation.AddPointer(this, value);
			}
		}

		public void ProcessMoveEvents(IList<global::Microsoft.UI.Input.PointerPoint> value)
		{
			// Even if the pointer was considered as irrelevant, we still buffer it as it is part of the user interaction
			// and we should considered it for the gesture recognition when processing the up.
			foreach (var point in value)
			{
				if (_gestures.TryGetValue(point.Pointer, out var gesture))
				{
					gesture.ProcessMove(point);
				}
				else if (_log.IsEnabled(LogLevel.Debug))
				{
					// debug: We might get some PointerMove for mouse even if not pressed,
					//		  or if gesture was completed by user / other gesture recognizers.
					_log.Debug($"{Owner} Received a 'Move' for a pointer which was not considered as down. Ignoring event.");
				}
			}

			_manipulation?.Update(value);
		}

		/// <summary>
		/// Processes a move for the tap, double-tap, right-tap and hold of the pointer only, when no manipulation is pending.
		/// </summary>
		internal void ProcessGestureMove(global::Microsoft.UI.Input.PointerPoint point)
		{
			if (_gestures.TryGetValue(point.Pointer, out var gesture))
			{
				gesture.ProcessMove(point);
			}
		}

		// Manipulation <Completed|InertiaStaring> has to be raised BEFORE the pointer up
		// The allows users to update the manipulation before anything else.
		internal void ProcessBeforeUpEvent(global::Microsoft.UI.Input.PointerPoint value, bool isRelevant)
		{
			_manipulation?.Remove(value);
		}

		public void ProcessUpEvent(global::Microsoft.UI.Input.PointerPoint value) => ProcessUpEvent(value, true);

		internal void ProcessUpEvent(global::Microsoft.UI.Input.PointerPoint value, bool isRelevant)
		{
			if (_gestures.Remove(value.Pointer, out var gesture))
			{
				// Note: At this point we MAY be IsActive == false, which is the expected behavior (same as UWP)
				//		 even if we will fire some events now.
				if (isRelevant)
				{
					gesture.ProcessUp(value);
				}
				else
				{
					gesture.ProcessComplete();
				}
			}
			else if (_log.IsEnabled(LogLevel.Debug))
			{
				// debug: We might get some PointerMove for mouse even if not pressed,
				//		  or if gesture was completed by user / other gesture recognizers.
				_log.Debug($"{Owner} Received a 'Up' for a pointer which was not considered as down. Ignoring event.");
			}

			_manipulation?.Remove(value);
		}

		/// <summary>
		/// For test purposes only!
		/// </summary>
		internal void RunInertiaSync()
			=> _manipulation?.RunInertiaSync();

		public void CompleteGesture()
		{
			// Capture the list in order to avoid alteration while enumerating
			var gestures = _gestures;
			_gestures = new Dictionary<PointerIdentifier, Gesture>(_defaultGesturesSize);

			// Note: At this point we are IsActive == false, which is the expected behavior (same as UWP)
			//		 even if we will fire some events now.

			// Complete all pointers
			foreach (var gesture in gestures.Values)
			{
				gesture.ProcessComplete();
			}

			_manipulation?.Complete();
		}

		/// <summary>
		/// Ends the gestures and the manipulation in progress without raising any event: no Holding, ManipulationCompleted or Tapped, and no inertia.
		/// </summary>
		/// <remarks>
		/// Like WinUI, which drops the tracker of an element that leaves the tree (CInputServices::CleanPointerElementObject):
		/// the tracker's GestureRecognizerAdapter::Reset removes its handlers before it completes the gesture.
		/// </remarks>
		internal void DropGesture()
		{
			var gestures = _gestures;
			_gestures = new Dictionary<PointerIdentifier, Gesture>(_defaultGesturesSize);

			foreach (var gesture in gestures.Values)
			{
				gesture.Drop();
			}

			_manipulation?.Drop();
		}

		/// <summary>
		/// Ends the press of the given pointer, whose release never came, as a cancel of only that pointer would:
		/// no tap, a hold or a manipulation that started is completed, one still starting is dropped.
		/// </summary>
		internal void EndLostPointer(PointerIdentifier pointer)
		{
			if (_gestures.Remove(pointer, out var gesture))
			{
				gesture.Abort();
			}

			_manipulation?.EndLostPointer(pointer);
		}

		/// <summary>
		/// Makes the given press part of a double-tap that another recognizer raised for two presses on the same element.
		/// </summary>
		internal void JoinDoubleTap(PointerIdentifier pointerId)
		{
			if (_gestures.TryGetValue(pointerId, out var gesture))
			{
				gesture.JoinDoubleTap();
			}
		}

		/// <returns>The set of events that can be raised by this recognizer for this pointer ID</returns>
		internal GestureSettings PreventEvents(PointerIdentifier pointerId, GestureSettings events)
		{
			if ((events & GestureSettings.Drag) != 0 && (_manipulation?.IsActive(pointerId) ?? false))
			{
				_manipulation?.DisableDragging();
			}

			var ret = GestureSettings.None;
			if (_gestures.TryGetValue(pointerId, out var gesture))
			{
				gesture.PreventGestures(events);
				ret |= gesture.Settings;
			}

			if (_manipulation is not null && _manipulation.IsActive(pointerId) && _manipulation.IsDraggingEnabled)
			{
				ret |= GestureSettings.Drag;
			}

			return ret;
		}

		#region Manipulations
		internal event TypedEventHandler<GestureRecognizer, ManipulationStartingEventArgs> ManipulationStarting; // This is not on the public API!
		internal event TypedEventHandler<GestureRecognizer, Manipulation> ManipulationConfigured; // Right after the ManipulationStarting, once application has configured settings ** ONLY if not cancelled in starting **
		internal event TypedEventHandler<GestureRecognizer, Manipulation> ManipulationAborted; // The manipulation has been aborted while in starting state ** ONLY if received a ManipulationConfigured **
		public event TypedEventHandler<GestureRecognizer, ManipulationCompletedEventArgs> ManipulationCompleted;
		public event TypedEventHandler<GestureRecognizer, ManipulationInertiaStartingEventArgs> ManipulationInertiaStarting;
		public event TypedEventHandler<GestureRecognizer, ManipulationStartedEventArgs> ManipulationStarted;
		public event TypedEventHandler<GestureRecognizer, ManipulationUpdatedEventArgs> ManipulationUpdated;

#nullable enable
		internal Manipulation? PendingManipulation => _manipulation;
#nullable restore
		#endregion

		#region Tap (includes DoubleTap and RightTap)
		private (ulong id, ulong ts, Point position) _lastSingleTap;
		private object _lastSingleTapSource;
		private ulong _lastSingleTapPressId;

		// Counts the presses dispatched to UIElements, any pointer, as a tap may pair only with the press right after it.
		// Not by timestamp: injected presses can share one.
		[ThreadStatic]
		private static ulong _currentPressId;

		/// <summary>
		/// Forgets the last tap, so that the next press can't pair with it into a double-tap.
		/// </summary>
		internal void ForgetLastTap()
		{
			_lastSingleTap = default;
			_lastSingleTapSource = null;
			_lastSingleTapPressId = 0;
		}

		/// <summary>
		/// Numbers a press dispatched to the UIElements, once per press.
		/// </summary>
		internal static ulong OnElementPress(ulong pressId)
			=> pressId is 0 ? ++_currentPressId : pressId;

		public event TypedEventHandler<GestureRecognizer, TappedEventArgs> Tapped;
		public event TypedEventHandler<GestureRecognizer, RightTappedEventArgs> RightTapped;
		public event TypedEventHandler<GestureRecognizer, HoldingEventArgs> Holding;

		public bool CanBeDoubleTap(global::Microsoft.UI.Input.PointerPoint value)
			=> _gestureSettings.HasFlag(GestureSettings.DoubleTap) && IsMultiTapGesture(value);

		/// <summary>
		/// Whether this recognizer would pair the given press on the given source with its last tap, for a source that allows double-taps.
		/// </summary>
		internal bool CanBeDoubleTap(global::Microsoft.UI.Input.PointerPoint value, object source)
			=> GetPressSettings(isDoubleTapEnabled: true, source).HasFlag(GestureSettings.DoubleTap) && IsMultiTapGesture(value);

		/// <summary>
		/// Whether this recognizer would pair the given press with its last tap as a double-tap of two presses on the given source.
		/// </summary>
		internal bool CanBeDoubleTapOfSameSource(global::Microsoft.UI.Input.PointerPoint value, object source)
			=> source is not null
				&& ReferenceEquals(source, _lastSingleTapSource)
				&& GetPressSettings(isDoubleTapEnabled: true, source).HasFlag(GestureSettings.DoubleTap)
				&& IsMultiTapGesture(value);

		/// <summary>
		/// The gestures a press on the given source can raise.
		/// </summary>
		/// <remarks>
		/// WinUI tracks gestures per element under the pointer, where double-tap is on unless its IsDoubleTapEnabled is false
		/// (CInputServices::IsInteractionSupported, CInteractionManager::GetInteractionEngine). So, whatever its settings, a recognizer
		/// of an element pairs two presses on the same element, and none on an element that disables double-taps.
		/// </remarks>
		private GestureSettings GetPressSettings(bool isDoubleTapEnabled, object source)
		{
			var settings = _gestureSettings & GestureSettingsHelper.SupportedGestures; // Keep only flags of supported gestures, so we can more quickly disable us if possible
			if (!isDoubleTapEnabled)
			{
				settings &= ~GestureSettings.DoubleTap;
			}
			else if (IsLastTapSource(source))
			{
				settings |= GestureSettings.DoubleTap;
			}

			return settings;
		}

		// The press of the last tap hit the given source, and no press of any pointer came since: one on another element ends the run of taps,
		// even though this recognizer didn't see it.
		private bool IsLastTapSource(object source)
			=> source is not null
				&& _lastSingleTapPressId is not 0
				&& ReferenceEquals(source, _lastSingleTapSource)
				&& _lastSingleTapPressId + 1 == _currentPressId;

		private bool IsMultiTapGesture(global::Microsoft.UI.Input.PointerPoint down)
		{
			if (_lastSingleTap.ts == 0) // i.e. no previous tap to compare with
			{
				return false;
			}

			return _lastSingleTap.id == GetPointerIdentifier(down)
				&& down.Timestamp - _lastSingleTap.ts <= MultiTapMaxDelayMicroseconds
				&& !IsOutOfTapRange(_lastSingleTap.position, GetTapRangePosition(down));
		}
		#endregion

		#region Dragging
		/// <summary>
		/// This is being raised for touch only, when the pointer remained long enough at the same location so the drag can start.
		/// </summary>
		internal event TypedEventHandler<GestureRecognizer, Manipulation> DragReady;
		public event TypedEventHandler<GestureRecognizer, DraggingEventArgs> Dragging;
		#endregion

		private delegate bool CheckButton(global::Microsoft.UI.Input.PointerPoint point);

		private static readonly CheckButton LeftButton = (global::Microsoft.UI.Input.PointerPoint point) => point.Properties.IsLeftButtonPressed;
		private static readonly CheckButton RightButton = (global::Microsoft.UI.Input.PointerPoint point) => point.Properties.IsRightButtonPressed;
		private static readonly CheckButton BarrelButton = (global::Microsoft.UI.Input.PointerPoint point) => point.Properties.IsBarrelButtonPressed;

		private Point GetTapRangePosition(global::Microsoft.UI.Input.PointerPoint point)
			=> MeasuresTapRangeInWindow ? point.RawPosition : point.Position;

		private static ulong GetPointerIdentifier(global::Microsoft.UI.Input.PointerPoint point)
		{
			// For mouse, the PointerId is the same, no matter the button pressed.
			// The only thing that changes are flags in the properties.
			// Here we build a "PointerIdentifier" that fully identifies the pointer used

			// Note: We don't take in consideration props.IsHorizontalMouseWheel as it would require to also check
			//		 the (non existing) props.IsVerticalMouseWheel, and it's actually not something that should
			//		 be considered as a pointer changed.

			var props = point.Properties;

			ulong identifier = point.PointerId;

			// Mouse
			if (props.IsLeftButtonPressed)
			{
				identifier |= 1L << 32;
			}
			if (props.IsMiddleButtonPressed)
			{
				identifier |= 1L << 33;
			}
			if (props.IsRightButtonPressed)
			{
				identifier |= 1L << 34;
			}
			if (props.IsXButton1Pressed)
			{
				identifier |= 1L << 35;
			}
			if (props.IsXButton2Pressed)
			{
				identifier |= 1L << 36;
			}

			// Pen
			if (props.IsBarrelButtonPressed)
			{
				identifier |= 1L << 37;
			}
			if (props.IsEraser)
			{
				identifier |= 1L << 38;
			}

			return identifier;
		}
	}
}
