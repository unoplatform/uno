#nullable enable

using DirectUI;
using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Core;
using Windows.System;

namespace Uno.UI.Xaml.Input;

internal class UnoFocusInputHandler
{
	private readonly UIElement _rootElement;

	public UnoFocusInputHandler(UIElement rootElement)
	{
		_rootElement = rootElement;
		_rootElement.KeyDown += OnKeyDown;
	}

	/// <summary>
	/// Replaces <see cref="TryHandleTabFocus"/> for a Tab that the app left unhandled, where a host has more tab stops than
	/// the XAML ones. Takes whether Shift is down, and returns whether it handled the key.
	/// </summary>
	internal Func<bool, bool>? TabFocusOverride { get; set; }

	private void OnKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Handled)
		{
			return;
		}

		bool isShiftDown = e.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Shift);

		// WinUI skips Tab focus navigation when Ctrl or Alt is pressed, so
		// Ctrl+Tab can reach a KeyboardAccelerator instead of moving focus.
		if (e.OriginalKey == VirtualKey.Tab
			&& !e.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Control)
			&& !e.KeyboardModifiers.HasFlag(VirtualKeyModifiers.Menu))
		{
			e.Handled = TabFocusOverride is { } moveFocus ? moveFocus(isShiftDown) : TryHandleTabFocus(isShiftDown);
		}

		if (e.OriginalKey is
			VirtualKey.Up or
			VirtualKey.GamepadDPadUp or
			VirtualKey.Down or
			VirtualKey.GamepadDPadDown or
			VirtualKey.Left or
			VirtualKey.GamepadDPadLeft or
			VirtualKey.Right or
			VirtualKey.GamepadDPadRight)
		{
			e.Handled = TryHandleDirectionalFocus(e.OriginalKey);
		}

		if (!e.Handled && !e.HandledShouldNotImpedeTextInput)
		{
			var modifiers = CoreImports.Input_GetKeyboardModifiers();
			if (!KeyboardAcceleratorUtility.IsKeyValidForAccelerators(e.Key, KeyboardAcceleratorUtility.MapVirtualKeyModifiersToIntegersModifiers(modifiers)))
			{
				return;
			}

			var contentRoot = VisualTree.GetContentRootForElement(_rootElement);
			if (contentRoot == null)
			{
				return;
			}

			var liveAccelerators = contentRoot.GetAllLiveKeyboardAccelerators();
			e.Handled = KeyboardAcceleratorUtility.ProcessGlobalAccelerators(
				e.OriginalKey,
				modifiers,
				liveAccelerators
			);
		}
	}

	internal bool TryHandleTabFocus(bool isShiftDown)
	{
		var direction = isShiftDown ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next;
		var contentRoot = VisualTree.GetContentRootForElement(_rootElement);
		if (contentRoot == null)
		{
			return false;
		}

		contentRoot.InputManager.LastInputDeviceType = InputDeviceType.Keyboard;

		bool focusDeparted = false;
		void OnFocusDeparting(object s, object e)
		{
			focusDeparted = true;
		}

		var focusManager = VisualTree.GetFocusManagerForElement(_rootElement);
		if (focusManager is null)
		{
			return false;
		}

		try
		{
			var focusMovement = new FocusMovement(XYFocusOptions.Default, direction, null);
			focusMovement.IsShiftPressed = isShiftDown;
			focusMovement.IsProcessingTab = true;
			focusMovement.ForceBringIntoView = true;
			focusMovement.FocusState = FocusState.Keyboard;

			focusManager.FocusObserver.FocusController.FocusDeparting += OnFocusDeparting;

			var result = focusManager?.FindAndSetNextFocus(focusMovement);
			return result?.WasMoved == true && !focusDeparted;
		}
		finally
		{
			focusManager.FocusObserver.FocusController.FocusDeparting -= OnFocusDeparting;
		}
	}

	internal bool TryHandleDirectionalFocus(VirtualKey originalKey, DependencyObject? stopAt = null)
	{
		var contentRoot = VisualTree.GetContentRootForElement(_rootElement);
		if (contentRoot == null)
		{
			return false;
		}
		// A gamepad or remote D-pad key is not keyboard input: keep GamepadOrRemote for it, as WinUI's
		// KeyboardInputProcessor does, so focus moves report FocusInputDeviceKind.GameController.
		contentRoot.InputManager.LastInputDeviceType = XboxUtility.IsGamepadNavigationInput(originalKey)
			? InputDeviceType.GamepadOrRemote
			: InputDeviceType.Keyboard;

		var focusManager = VisualTree.GetFocusManagerForElement(_rootElement);
		// Uno specific: We are handling Gamepad input along with keyboard here.
		var focusDirection = FocusSelection.GetNavigationDirection(originalKey);

		if (focusManager == null || focusDirection == FocusNavigationDirection.None)
		{
			return false;
		}

		// Uno specific: This should actually bubble up with the event from the source element to the root visual.
		var source = focusManager.FocusedElement;

		var directionalFocusEnabled = false;
		var focusCandidateFound = false;
		bool handled = false;
		while (source != null && source != stopAt && !focusCandidateFound)
		{
			var directionalFocusInfo = FocusSelection.TryDirectionalFocus(focusManager, focusDirection, source);
			handled |= directionalFocusInfo.Handled;

			focusCandidateFound |= directionalFocusInfo.FocusCandidateFound;
			directionalFocusEnabled |= directionalFocusInfo.DirectionalFocusEnabled;

			if (!directionalFocusInfo.ShouldBubble)
			{
				break;
			}

			if (!focusCandidateFound)
			{
				source = source.GetParent() as DependencyObject;
			}
		}

		// Only raise NoFocusCandidateFound if XYDirectionalFocus was ever set to enabled and a
		// focus candidate was never found.
		if (directionalFocusEnabled && !focusCandidateFound)
		{
			focusManager.RaiseNoFocusCandidateFoundEvent(focusDirection);
		}

		return handled;
	}
}
