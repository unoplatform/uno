#if UNO_HAS_MANAGED_POINTERS
#nullable enable

using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Devices.Input;
using PointerEventArgs = Windows.UI.Core.PointerEventArgs;

namespace Uno.UI.Xaml.Core;

partial class InputManager
{
	partial class PointerManager
	{
		// Like WinUI's pointer to interaction element map (CInputServices::m_mapInteraction): each pressed pointer has its own record,
		// and every message of that pointer reaches the recognizers that track its press, whatever the other pointers do.
		private readonly Dictionary<PointerIdentifier, Press> _presses = new();
		private readonly Stack<Press> _pressPool = new();
		private const int MaxPooledPresses = 4;

		private sealed class Press
		{
			/// <summary>
			/// The element the press hit (after any light-dismiss re-route): the source of the gestures recognized for it.
			/// Null before the press, and once that element left the tree or was recycled.
			/// </summary>
			public UIElement? Source;

			/// <summary>
			/// The element hit by the last move, or by the release: the source of the gestures once <see cref="Source"/> is forgotten.
			/// Forgotten the same way.
			/// </summary>
			public UIElement? LastHit;

			/// <summary>
			/// The direct manipulations (<see cref="IGestureRecognizer"/>) and the <see cref="GestureRecognizer"/> of the elements
			/// that processed the down, in the order they did: the pressed element comes after its ancestors.
			/// </summary>
			public readonly List<object> Recognizers = new(4);
		}

		private void StartPress(PointerIdentifier pointer, UIElement source)
		{
			// If the release of a hold never came, what it requested stays too.
			_inputManager.ContextMenuProcessor.EndContextMenuOnHolding(pointer);

			// A record can already exist: a redirection requested before the press (e.g. from PointerEntered), or a previous press whose release
			// never came (e.g. only one of the cancelled touches is reported on Android).
			var press = GetOrAddPress(pointer);
			press.Source = source;
			press.LastHit = null;

			// The elements of a previous press don't track this one. But a direct manipulation still tracking the pointer must get its messages:
			// the handlers of this press join that one (cf. RegisterDirectManipulationHandlerCore).
			var recognizers = press.Recognizers;
			for (var i = recognizers.Count - 1; i >= 0; i--)
			{
				if (recognizers[i] is not IGestureRecognizer recognizer || !recognizer.IsTracking(pointer))
				{
					recognizers.RemoveAt(i);
				}
			}
		}

		/// <summary>
		/// Ends the previous press of the pointer of the given press if its release never came (e.g. only one of the cancelled touches
		/// is reported on Android), as a cancel would: its elements complete what they started and no longer hold the pointer.
		/// </summary>
		/// <remarks>By analogy with WinUI, which releases the capture then completes a started manipulation when a direct manipulation takes the pointer (PointerInputProcessor::ReleasePointerCaptureById).</remarks>
		private UIElement.PointerEventDispatchResult EndLostPress(PointerRoutedEventArgs routedArgs)
		{
			var pointer = routedArgs.Pointer.UniqueId;
			var result = default(UIElement.PointerEventDispatchResult);
			UIElement.BeginPointerEventDispatch();
			try
			{
				if (_presses.TryGetValue(pointer, out var press))
				{
					foreach (var recognizer in press.Recognizers.ToList())
					{
						if (recognizer is GestureRecognizer gestures)
						{
							gestures.EndLostPointer(pointer);
						}
					}
				}

				if (PointerCapture.TryGet(pointer, out var capture))
				{
					foreach (var target in capture.GetTargets(PointerCaptureKind.Implicit).ToList())
					{
						target.Element.ReleasePointerCapture(pointer, muteEvent: true, PointerCaptureKind.Implicit);
					}
				}

				// As a cancel does: the element that captured the pointer loses it (cf. WinUI's PointerInputProcessor::ReleasePointerCaptureById).
				if (PointerCapture.TryGet(pointer, out var remaining) && remaining.ExplicitTarget is { } explicitTarget)
				{
					explicitTarget.ReleasePointerCapture(pointer, muteEvent: false, PointerCaptureKind.Explicit);
				}
			}
			finally
			{
				result += UIElement.EndPointerEventDispatch();
			}

			return result + CleanPressedState(routedArgs);
		}

		private Press GetOrAddPress(PointerIdentifier pointer)
		{
			if (!_presses.TryGetValue(pointer, out var press))
			{
				press = _pressPool.TryPop(out var pooled) ? pooled : new Press();
				_presses[pointer] = press;
			}

			return press;
		}

		private void SetPressSource(PointerIdentifier pointer, UIElement source)
		{
			if (_presses.TryGetValue(pointer, out var press))
			{
				press.Source = source;
			}
		}

		private void SetPressLastHit(PointerIdentifier pointer, UIElement element)
		{
			if (_presses.TryGetValue(pointer, out var press))
			{
				press.LastHit = element;
			}
		}

		/// <summary>
		/// Ends, as a cancel would, the gestures of the elements that didn't get the release or the cancel of the given pointer.
		/// </summary>
		private void EndUnreachedGestures(PointerIdentifier pointer)
		{
			if (_presses.TryGetValue(pointer, out var press))
			{
				for (var i = 0; i < press.Recognizers.Count; i++)
				{
					(press.Recognizers[i] as GestureRecognizer)?.EndLostPointer(pointer);
				}
			}
		}

		private void EndPress(PointerIdentifier pointer)
		{
			// The menu a hold opened stays open once the finger is lifted.
			_inputManager.ContextMenuProcessor.EndContextMenuOnHolding(pointer);

			if (_presses.TryGetValue(pointer, out var press))
			{
				// An element that didn't get the release (e.g. its container collapsed during the press) would still raise its hold later.
				EndUnreachedGestures(pointer);

				_presses.Remove(pointer);

				foreach (var recognizer in press.Recognizers)
				{
					// A redirection requested too late in the press (e.g. from PointerMoved) never got its down, so it doesn't complete by itself.
					// Kept, it would take the handlers of the next presses of this pointer without ever starting.
					if (recognizer is DirectManipulation manipulation && manipulation.IsTracking(pointer))
					{
						_directManipulations.Remove(manipulation);
					}
				}

				press.Source = null;
				press.LastHit = null;
				press.Recognizers.Clear();
				if (_pressPool.Count < MaxPooledPresses)
				{
					_pressPool.Push(press);
				}
			}
		}

		/// <summary>
		/// Gets the element the given pointer pressed, or the one it last hit if the pressed one left the tree since.
		/// </summary>
		internal UIElement? GetPressSource(PointerIdentifier pointer)
			=> _presses.TryGetValue(pointer, out var press) ? press.Source ?? press.LastHit : null;

		/// <summary>
		/// Gets the element that is now at the position of the given event.
		/// </summary>
		internal UIElement? GetElementUnder(PointerEventArgs args)
			=> HitTest(args, out var element) ? element : null;

		/// <remarks>Like WinUI's CInputServices::CleanPointerElementObject, which drops the element from m_mapInteraction.</remarks>
		internal void OnElementLeavingTree(UIElement element)
		{
			if (_presses.Count == 0)
			{
				return;
			}

			foreach (var press in _presses.Values)
			{
				if (press.Source == element)
				{
					press.Source = null;
				}

				if (press.LastHit == element)
				{
					press.LastHit = null;
				}
			}
		}

		internal void OnElementRecycled(UIElement element)
		{
			if (_presses.Count == 0)
			{
				return;
			}

			foreach (var press in _presses.Values)
			{
				if (press.Source is { } source && (source == element || element.IsAncestorOf(source)))
				{
					press.Source = null;
				}

				if (press.LastHit is { } lastHit && (lastHit == element || element.IsAncestorOf(lastHit)))
				{
					press.LastHit = null;
				}
			}
		}

		/// <summary>
		/// Registers the recognizer of an element that processed the down of the given pointer, so it gets every move of that press.
		/// </summary>
		internal void RegisterElementRecognizer(PointerIdentifier pointer, GestureRecognizer recognizer)
			=> AddToPress(pointer, recognizer);

		private void AddToPress(PointerIdentifier pointer, object recognizer)
		{
			var press = GetOrAddPress(pointer);

			// A press re-routed by a light-dismiss popup is dispatched twice.
			if (!press.Recognizers.Contains(recognizer))
			{
				press.Recognizers.Add(recognizer);
			}

			if (_trace)
			{
				Trace($"[GestureRecognition] [{pointer}] Recognizer registered {(recognizer as GestureRecognizer)?.Owner ?? recognizer}");
			}
		}

		private void ProcessDownForPress(PointerEventArgs args)
		{
			if (!_presses.TryGetValue(args.CurrentPoint.Pointer, out var press))
			{
				return;
			}

			// By index: a handler raised from a recognizer may register another one for the same press.
			var recognizers = press.Recognizers;
			for (var i = 0; i < recognizers.Count; i++)
			{
				if (recognizers[i] is IGestureRecognizer recognizer)
				{
					recognizer.ProcessDown(args);
				}
			}
		}

		private void ProcessMoveForPress(PointerRoutedEventArgs args)
		{
			if (!_presses.TryGetValue(args.CoreArgs.CurrentPoint.Pointer, out var press))
			{
				return;
			}

			var recognizers = press.Recognizers;
			for (var i = 0; i < recognizers.Count; i++)
			{
				switch (recognizers[i])
				{
					case IGestureRecognizer recognizer:
						recognizer.ProcessMove(args);
						break;

					case GestureRecognizer { Owner: UIElement element } recognizer:
						ProcessElementMove(element, recognizer, args);
						break;
				}
			}
		}

		private static void ProcessElementMove(UIElement element, GestureRecognizer recognizer, PointerRoutedEventArgs args)
		{
			if (recognizer is { PendingManipulation: null, MeasuresTapRangeInWindow: true })
			{
				// Taps and holds measure their range in the window (MeasuresTapRangeInWindow), so the window point does, without a transform.
				recognizer.ProcessGestureMove(args.GetCurrentPoint(null));
				return;
			}

			// Manipulation positions are relative to the element.
			recognizer.ProcessMoveEvents([args.GetCurrentPoint(element)]);
			if (recognizer.IsDragging)
			{
				XamlRoot.GetCoreDragDropManager(element.XamlRoot).ProcessMoved(new PointerRoutedEventArgs(args, element));
			}
		}

		private void ProcessUpForPress(PointerEventArgs args)
		{
			if (!_presses.TryGetValue(args.CurrentPoint.Pointer, out var press))
			{
				return;
			}

			var recognizers = press.Recognizers;
			for (var i = 0; i < recognizers.Count; i++)
			{
				if (recognizers[i] is IGestureRecognizer recognizer)
				{
					recognizer.ProcessUp(args);
				}
			}
		}

		private void ProcessCancelForPress(PointerEventArgs args)
		{
			if (!_presses.TryGetValue(args.CurrentPoint.Pointer, out var press))
			{
				return;
			}

			var recognizers = press.Recognizers;
			for (var i = 0; i < recognizers.Count; i++)
			{
				if (recognizers[i] is IGestureRecognizer recognizer)
				{
					recognizer.ProcessCancel(args);
				}
			}
		}
	}
}
#endif
