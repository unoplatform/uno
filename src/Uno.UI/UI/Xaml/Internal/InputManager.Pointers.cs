#nullable enable
using System;
using System.Linq;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.Foundation.Logging;
using Uno.UI.Extensions;
using PointerIdentifierPool = Windows.Devices.Input.PointerIdentifierPool; // internal type (should be in Uno namespace)
using static Microsoft.UI.Xaml.UIElement;

using PointerUpdateKind = Microsoft.UI.Input.PointerUpdateKind;
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;

namespace Uno.UI.Xaml.Core;

partial class InputManager
{
	internal PointerManager Pointers { get; private set; } = default!;

	partial void ConstructPointerManager()
	{
		Pointers = new PointerManager(this);

		ConstructPointerManager_Managed();
	}

	private void InitializePointers(object host)
	{
		InitializePointers_Managed(host);
	}

	partial void ConstructPointerManager_Managed();
	partial void InitializePointers_Managed(object host);

	#region IInputInjectorTarget
	void IInputInjectorTarget.InjectPointerAdded(PointerEventArgs args) => InjectPointerAdded(args);
	partial void InjectPointerAdded(PointerEventArgs args);

	void IInputInjectorTarget.InjectPointerUpdated(PointerEventArgs args) => InjectPointerUpdated(args);
	partial void InjectPointerUpdated(PointerEventArgs args);

	void IInputInjectorTarget.InjectPointerRemoved(PointerEventArgs args) => InjectPointerRemoved(args);
	partial void InjectPointerRemoved(PointerEventArgs args);

	Size IInputInjectorTarget.GetInjectionBounds(object? relativeRoot)
		=> relativeRoot is UIElement root ? root.RenderSize : ContentRoot.XamlRoot?.Size ?? default;

	#endregion

	internal bool GetWasUIAFocusSetSinceLastInput() => false; // TODO Uno: Not implemented yet.

	internal partial class PointerManager
	{
		private static readonly Logger _log = LogExtensionPoint.Log(typeof(PointerManager));
		private static readonly bool _trace = _log.IsEnabled(LogLevel.Trace);

		private readonly InputManager _inputManager;

		public PointerManager(InputManager inputManager)
		{
			_inputManager = inputManager;

			var rootElement = inputManager.ContentRoot.VisualTree.RootElement;
			rootElement.AddHandler(
				UIElement.PointerPressedEvent,
				new PointerEventHandler((snd, args) => ProcessPointerDown(args)),
				handledEventsToo: true);
			rootElement.AddHandler(
				UIElement.PointerReleasedEvent,
				new PointerEventHandler((snd, args) => ProcessPointerUp(args, false)),
				handledEventsToo: true);
		}

		#region Re-routing (Flyout.OverlayInputPassThroughElement)
		private ReRouted? _reRouted; // Note: On non managed pointers, only the pointer down can be re-routed.
		private readonly record struct ReRouted(PointerRoutedEventArgs Args, UIElement From, UIElement To);

		/// <summary>
		/// Re-route the given event args (cf. <see cref="FlyoutBase.OverlayInputPassThroughElement"/>).
		/// </summary>
		public void ReRoute(PointerRoutedEventArgs routedArgs, UIElement from, UIElement to)
		{
#if UNO_HAS_MANAGED_POINTERS
			if (Current != routedArgs)
			{
				throw new InvalidOperationException("Cannot reroute a pointer event args that is not currently being dispatched.");
			}
#endif

			if (_reRouted is not null)
			{
				throw new InvalidOperationException("Pointer event args can be re-routed only once per bubbling.");
			}

			_reRouted = new ReRouted(routedArgs, from, to);
		}
		#endregion

		#region Uno specific root element pointer handling
		// Code below is listening to some pointer events at the root level of the app
		// to be able to complete the support of pointers events sequences.
		// This class is expected to be initialized on all platforms and on all visual tree.

		[ThreadStatic]
		private static bool _canUnFocusOnNextLeftPointerRelease = true;

		internal void ProcessPointerDown(PointerRoutedEventArgs args)
		{
#if !UNO_HAS_MANAGED_POINTERS
			if (_reRouted is { } reRouted)
			{
				_reRouted = null;
				if (reRouted.Args == args)
				{
					if (this.Log().IsEnabled(LogLevel.Debug))
						this.Log().Debug($"Re-routing pointer event from {reRouted.From.GetDebugName()} to {reRouted.To.GetDebugName()}");

					// Make sure to change the OriginalSource to reflect the updated target.
					args.OriginalSource = reRouted.To;

					// First make sure to have a logical state regarding current over check use to determine if events are relevant or not.
					args.Reset(canBubbleNatively: false);
					reRouted.To.OnPointerEnter(args);

					// Raise the event to the target
					args.Reset(canBubbleNatively: false);
					reRouted.To.OnPointerDown(args);

					args.Handled = true; // Make sure the event is flagged as handled so it won't be bubbled by native code to us again from the FlyoutPopupPanel.
					return; // The event already came back to us (due to reRouted.To.OnPointerDown(args)).
				}
			}
#endif

			// A handled press is not outside the content, even if its release is left unhandled (e.g. a hold on a Button).
			if (args.GetCurrentPoint(null).Properties.PointerUpdateKind is PointerUpdateKind.LeftButtonPressed)
			{
				_canUnFocusOnNextLeftPointerRelease = !args.Handled;
			}
		}

		internal void ProcessPointerUp(PointerRoutedEventArgs args, bool isAfterHandledUp)
		{
			// We don't want handled events raised on RootVisual,
			// instead we wait for the element that handled it to directly forward it to us,
			// but only ** AFTER ** the up has been fully processed (with isAfterHandledUp = true).
			// This is required to be sure that element process gestures and manipulations before we raise the exit
			// (e.g. the 'tapped' event on a Button would be fired after the 'exit').
			var isHandled = args.Handled; // Capture here as args might be reset before checked for focus
			var isUpFullyDispatched = isAfterHandledUp || !isHandled;
			if (!isUpFullyDispatched)
			{
				return;
			}

#if UNO_HAS_MANAGED_POINTERS
			if (_pendingRelease is { } pendingRelease)
			{
				// The gestures that follow the release (e.g. Tapped) are not raised yet, the PointerManager completes the up once they are.
				pendingRelease.UnhandledUp ??= args;
				return;
			}
#endif

			CompletePointerUp(args, isHandled, isAfterHandledUp);
		}

		private PointerEventDispatchResult CompletePointerUp(PointerRoutedEventArgs args, bool isHandled, bool isAfterHandledUp)
		{
			// Uno specific: To ensure focus is properly lost when clicking "outside" the app's content,
			// we set focus here. In the case of UWP, the focus is set to the root ScrollViewer instead,
			// but Uno does not have it on all targets yet.
			var focusedElement = _inputManager.ContentRoot.XamlRoot is { } xamlRoot
				? FocusManager.GetFocusedElement(xamlRoot)
				: null;
			if (!isHandled // so isAfterHandledUp is false!
				&& _canUnFocusOnNextLeftPointerRelease
				&& args.GetCurrentPoint(null).Properties.PointerUpdateKind is PointerUpdateKind.LeftButtonReleased
				&& !PointerCapture.TryGet(args.Pointer, out _)
				&& focusedElement is UIElement uiElement)
			{
				uiElement.Unfocus();
			}

			var result = ReleaseCaptures(args.Reset(canBubbleNatively: false));

			// At the end of our "up" processing, we reset the flag to make sure that the native handler (iOS, Android and WASM)
			// won't try to sent it to us again (if not already the case ^^).
			// (This could be the case if the args was flagged as handled in the ReleaseCaptures call above, like in RatingControl).
			args.Handled = isAfterHandledUp;

			return result;
		}

		// As focus event are either async or cancellable,
		// the FocusManager will explicitly notify us instead of listing to its events
		internal void NotifyFocusChanged()
			=> _canUnFocusOnNextLeftPointerRelease = false;
		#endregion

		#region Misc helpers
		private PointerEventDispatchResult ReleaseCaptures(PointerRoutedEventArgs routedArgs)
		{
			var result = default(PointerEventDispatchResult);
			UIElement.BeginPointerEventDispatch();
			try
			{
				if (PointerCapture.TryGet(routedArgs.Pointer, out var capture))
				{
					foreach (var target in capture.Targets.ToList())
					{
						target.Element.ReleasePointerCapture(capture.Pointer.UniqueId, kinds: PointerCaptureKind.Any);

					}
				}
			}
			finally
			{
				result += UIElement.EndPointerEventDispatch();
			}

			return result;
		}
		#endregion
	}
}
