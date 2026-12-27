using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Uno.Foundation.Logging;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Input;
using Uno.UI.Dispatching;

namespace Uno.UI.Runtime;

internal partial class BrowserKeyboardInputSource : IUnoKeyboardInputSource
{
	private static readonly Logger _log = typeof(BrowserPointerInputSource).Log();

	public event TypedEventHandler<object, KeyEventArgs>? KeyDown;
	public event TypedEventHandler<object, KeyEventArgs>? KeyUp;
	event TypedEventHandler<object, CharacterReceivedEventArgs>? IUnoKeyboardInputSource.CharacterReceived { add { } remove { } }

	internal static bool LastTabWasForward { get; private set; } = true;

	[JSImport("globalThis.Uno.UI.Runtime.BrowserKeyboardInputSource.initialize")]
	private static partial void Initialize([JSMarshalAs<JSType.Any>] object inputSource);

	[JSImport("globalThis.Uno.UI.Runtime.BrowserKeyboardInputSource.leaveApp")]
	private static partial void LeaveApp(bool forward);

	public BrowserKeyboardInputSource()
	{
		Initialize(this);
	}

	[JSExport]
	private static byte OnNativeKeyboardEvent(
		[JSMarshalAs<JSType.Any>] object inputSource,
		bool down,
		bool ctrl,
		bool shift,
		bool alt,
		bool meta,
		string code,
		string key,
		bool repeat,
		bool inNativeElement)
	{
		if (_log.IsEnabled(LogLevel.Debug))
		{
			_log.Debug($"Native Keyboard Event: down={down}, ctrl={ctrl}, shift={shift}, alt={alt}, meta={meta}, code={code}, key={key}, repeat={repeat}");
		}

		// Ensure that the async context is set properly, since we're raising
		// events from outside the dispatcher.
		using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

		var args = new KeyEventArgs(
			"keyboard",
			// Soft keyboards (Samsung Keyboard's arrows and Enter, say) send keys without a physical code. Only named keys
			// are mapped: FromKey maps a character such as '-' to its numpad key.
			string.IsNullOrEmpty(code) && key is { Length: > 1 } ? BrowserVirtualKeyHelper.FromKey(key) : BrowserVirtualKeyHelper.FromCode(code),
			(shift ? VirtualKeyModifiers.Shift : VirtualKeyModifiers.None) | (ctrl ? VirtualKeyModifiers.Control : VirtualKeyModifiers.None) | (meta ? VirtualKeyModifiers.Windows : VirtualKeyModifiers.None) | (alt ? VirtualKeyModifiers.Menu : VirtualKeyModifiers.None),
			new CorePhysicalKeyStatus
			{
				ScanCode = 0, // not implemented
				RepeatCount = 1,
				// Like WM_KEYDOWN/WM_KEYUP on Windows, an auto-repeat or a key-up reports the key as previously down.
				WasKeyDown = repeat || !down,
			},

			// A browser clears Ctrl and Alt when AltGr types a character. With both still set, the key is a shortcut and
			// its character is only the one the key types on its own.
			unicodeKey: ctrl && alt && key is { Length: 1 } ? null : GetUnicodeKey(key));

		var isTabDown = down && string.Equals(key, "Tab", StringComparison.Ordinal);
		if (isTabDown)
		{
			LastTabWasForward = !shift;
		}

		if (isTabDown && !WebAssemblyAccessibility.Instance.IsAccessibilityEnabled && GetFocusManager() is { } focusManager)
		{
			((BrowserKeyboardInputSource)inputSource).RaiseTabDown(focusManager, args, forward: !shift, inNativeElement);
		}
		else if (down)
		{
			((BrowserKeyboardInputSource)inputSource).KeyDown?.Invoke(inputSource, args);
		}
		else
		{
			((BrowserKeyboardInputSource)inputSource).KeyUp?.Invoke(inputSource, args);
		}

		return (byte)(args.Handled ? HtmlEventDispatchResult.PreventDefault : HtmlEventDispatchResult.Ok);
	}

	[JSExport]
	private static Task OnNativeKeyboardEventAsync(
		[JSMarshalAs<JSType.Any>] object inputSource,
		bool down,
		bool ctrl,
		bool shift,
		bool alt,
		bool meta,
		string code,
		string key,
		bool repeat,
		bool inNativeElement)
	{
		OnNativeKeyboardEvent(inputSource, down, ctrl, shift, alt, meta, code, key, repeat, inNativeElement);

		return Task.CompletedTask;
	}

	private static FocusManager? GetFocusManager()
		=> WebAssemblyWindowWrapper.Instance.Window?.RootElement is { } root ? VisualTree.GetFocusManagerForElement(root) : null;

	/// <summary>
	/// Sends Tab to the app while accessibility is off. What the app leaves unhandled moves focus, through the native
	/// elements it hosts too, except from inside one: there the browser's own Tab does.
	/// </summary>
	private void RaiseTabDown(FocusManager focusManager, KeyEventArgs args, bool forward, bool inNativeElement)
	{
		var focusInputHandler = GetFocusInputHandler();
		var isPlainTab = (args.KeyboardModifiers & ~VirtualKeyModifiers.Shift) == VirtualKeyModifiers.None;
		if (focusInputHandler is not null)
		{
			focusInputHandler.TabFocusOverride = inNativeElement ? _ => false
				: isPlainTab ? _ => TryMoveFocus(focusManager, focusInputHandler, forward)
				: null;
		}

		try
		{
			MoveFocusOrLeaveApp(focusManager, forward, () =>
			{
				KeyDown?.Invoke(this, args);

				// A flyout with no XAML tab stop has the focus itself, and its popup isn't in the tree: the key never got to the root.
				if (!args.Handled && isPlainTab && !inNativeElement && focusManager.FocusedElement is Popup)
				{
					args.Handled = TryFocusNativeElementInPopup(focusManager, forward);
				}
			}, args);
		}
		finally
		{
			if (focusInputHandler is not null)
			{
				focusInputHandler.TabFocusOverride = null;
			}
		}
	}

	private static UnoFocusInputHandler? GetFocusInputHandler()
		=> WebAssemblyWindowWrapper.Instance.Window?.RootElement is { } root ? VisualTree.GetForElement(root)?.UnoFocusInputHandler : null;

	private static bool TryMoveFocus(FocusManager focusManager, UnoFocusInputHandler focusInputHandler, bool forward)
	{
		var focused = focusManager.FocusedElement;
		if ((focused is null && TryFocusNativeElementInPopup(focusManager, forward))
			|| BrowserNativeElementHostingExtension.TryFocusNativeElementNextTo(focusManager, focused, forward))
		{
			return true;
		}

		if (!focusInputHandler.TryHandleTabFocus(isShiftDown: !forward))
		{
			return false;
		}

		// A focus change that the app cancelled leaves focus where it was: ahead of that control's content, not in it.
		if (!forward && !ReferenceEquals(focusManager.FocusedElement, focused))
		{
			BrowserNativeElementHostingExtension.TryFocusNativeElement(focusManager.FocusedElement, last: true);
		}

		return true;
	}

	/// <summary>
	/// Goes into an open dialog or flyout whose only tab stops are native elements, where no control has the focus.
	/// </summary>
	private static bool TryFocusNativeElementInPopup(FocusManager focusManager, bool forward)
		=> GetPopupsOverPage().Any(popup => BrowserNativeElementHostingExtension.TryFocusNativeElementAtEdge(focusManager, popup.PopupPanel, edge: null, forward));

	/// <summary>
	/// Runs a Tab, and moves browser focus out of the app if its tab order ended. A Tab that moves nothing for another
	/// reason, such as a cancelled focus change, stays in the app.
	/// </summary>
	private static void MoveFocusOrLeaveApp(FocusManager focusManager, bool forward, Action tab, KeyEventArgs? args = null)
	{
		var departed = false;
		void OnFocusDeparting(object sender, object e) => departed = true;

		var focusController = focusManager.FocusObserver.FocusController;
		focusController.FocusDeparting += OnFocusDeparting;
		try
		{
			tab();
		}
		finally
		{
			focusController.FocusDeparting -= OnFocusDeparting;
		}

		// A shortcut on Tab runs after the focus move found nothing: that Tab was the app's.
		if (departed && args?.Handled != true)
		{
			LeaveApp(forward);
		}
	}

	/// <summary>
	/// Continues the tab order after the browser's Tab left a hosted native element.
	/// </summary>
	internal static void LeaveNativeElement(ContentPresenter presenter, bool forward)
	{
		if (GetFocusManager() is not { } focusManager)
		{
			return;
		}

		// A dialog that opened while the element had browser focus took XAML focus: Tab goes on there, not behind it.
		if ((focusManager.FocusedElement as UIElement)?.GetRootOfPopupSubTree() is UIElement popup && !popup.IsAncestorOf(presenter))
		{
			EnterApp(first: forward);
			return;
		}

		if (BrowserNativeElementHostingExtension.TryFocusNextNativeElement(focusManager, presenter, forward, out var target))
		{
			return;
		}

		if (target is null)
		{
			LeaveApp(forward);
			return;
		}

		focusManager.SetFocusedElement(new FocusMovement(target, forward ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous, FocusState.Keyboard));
		if (ReferenceEquals(target, presenter.FindNativeElementFocusTarget()))
		{
			if (forward)
			{
				MoveFocusOrLeaveApp(focusManager, forward, () => GetFocusInputHandler()?.TryHandleTabFocus(isShiftDown: false));
			}
		}
		else if (!forward && ReferenceEquals(focusManager.FocusedElement, target))
		{
			BrowserNativeElementHostingExtension.TryFocusNativeElement(target, last: true);
		}
	}

	/// <summary>
	/// Moves focus into the app as when Tab enters a XAML island from its host: to the first control, or the last one for
	/// Shift+Tab. Used while accessibility is off, for Tab on one of the enable buttons at the app's edges; the
	/// accessibility layer's focus sentinels do the same when it is on.
	/// </summary>
	[JSExport]
	private static void EnterApp(bool first)
	{
		using var syncContextScope = NativeDispatcher.Main.SynchronizationContext.Apply();

		if (GetFocusManager() is not { } focusManager)
		{
			return;
		}

		// Focus in an open popup, such as a dialog, stays there, and shows as keyboard focus: Tab cycles inside it.
		if (focusManager.FocusedElement is UIElement focused && focused.GetRootOfPopupSubTree() is not null)
		{
			focused.Focus(FocusState.Keyboard);
			return;
		}

		// The island entry searches the page before the popups, so with nothing focused it would pick a control behind
		// an open dialog or flyout. Like CFocusManager::GetFirstFocusableElement in WinUI, which gives the topmost
		// light-dismiss popup or flyout the focus first, enter that popup instead; a ContentDialog shuts out the page too.
		if (EnterTopmostPopupOverPage(focusManager, first))
		{
			return;
		}

		if (BrowserNativeElementHostingExtension.TryFocusNativeElementNextTo(focusManager, null, forward: first))
		{
			return;
		}

		var reason = first ? XamlSourceFocusNavigationReason.First : XamlSourceFocusNavigationReason.Last;
		MoveFocusOrLeaveApp(focusManager, forward: first,
			() => focusManager.FocusObserver.ProcessNavigateFocusRequest(new XamlSourceFocusNavigationRequest(reason)));
		if (!first)
		{
			BrowserNativeElementHostingExtension.TryFocusNativeElement(focusManager.FocusedElement, last: true);
		}
	}

	/// <summary>
	/// Focuses the first or last control of the topmost open popup that Tab can't leave for the page: a light-dismiss popup,
	/// a flyout or a dialog. One with nothing to focus is passed over, except a dialog, which keeps focus from the page
	/// behind it. Returns whether such a popup took the entry.
	/// </summary>
	private static bool EnterTopmostPopupOverPage(FocusManager focusManager, bool first)
	{
		foreach (var popup in GetPopupsOverPage())
		{
			var candidate = first
				? focusManager.GetFirstFocusableElement(popup.PopupPanel)
				: focusManager.GetLastFocusableElement(popup.PopupPanel);
			if (candidate is MenuFlyoutPresenter presenter)
			{
				// A menu's items, not the presenter around them, as when the menu opens.
				candidate = (first ? focusManager.GetFirstFocusableElement(presenter) : focusManager.GetLastFocusableElement(presenter)) ?? presenter;
			}

			if (BrowserNativeElementHostingExtension.TryFocusNativeElementAtEdge(focusManager, popup.PopupPanel, candidate, first))
			{
				return true;
			}

			if (candidate is null)
			{
				// A flyout with only text, or a TeachingTip's light-dismiss layer: the next popup down. A dialog with nothing
				// to focus keeps focus where it is, as when it opened.
				if (popup.Child is ContentDialog)
				{
					return true;
				}

				continue;
			}

			focusManager.ClearFocus();
			focusManager.SetFocusedElement(new FocusMovement(candidate, first ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous, FocusState.Keyboard)
			{
				CanCancel = false,
			});
			if (!first)
			{
				BrowserNativeElementHostingExtension.TryFocusNativeElement(candidate, last: true);
			}

			return true;
		}

		return false;
	}

	/// <summary>
	/// Lists the open dialogs, flyouts and light-dismiss popups, topmost first.
	/// </summary>
	private static IEnumerable<Popup> GetPopupsOverPage()
		=> WebAssemblyWindowWrapper.Instance.Window?.RootElement?.XamlRoot is { } xamlRoot
			? VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Where(popup => popup.Child is ContentDialog || popup.IsLightDismissEnabled || popup.AssociatedFlyout is not null)
			: Array.Empty<Popup>();

	[JSExport]
	private static Task EnterAppAsync(bool first)
	{
		EnterApp(first);

		return Task.CompletedTask;
	}

	private static char? GetUnicodeKey(string key)
	{
		// From https://developer.mozilla.org/en-US/docs/Web/API/KeyboardEvent/key
		// We heuristically decide that if we're given a length-1 key, that it's an actual unicode character and not a
		// description of the key.
		if (key.Length == 1)
		{
			return key[0];
		}

		// If the key is not a single character, we can try to convert
		switch (key.ToLowerInvariant())
		{
			case "enter":
				return '\r';
			default:
				return null;
		}
	}
}
