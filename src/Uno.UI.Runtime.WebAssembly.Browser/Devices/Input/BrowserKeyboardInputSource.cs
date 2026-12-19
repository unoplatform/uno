using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
		bool repeat)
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

			unicodeKey: GetUnicodeKey(key));

		var isTabDown = down && string.Equals(key, "Tab", StringComparison.Ordinal);
		if (isTabDown)
		{
			LastTabWasForward = !shift;
		}

		if (isTabDown && !WebAssemblyAccessibility.Instance.IsAccessibilityEnabled && GetFocusManager() is { } focusManager)
		{
			MoveFocusOrLeaveApp(focusManager, forward: !shift, () => ((BrowserKeyboardInputSource)inputSource).KeyDown?.Invoke(inputSource, args), args);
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
		bool repeat)
	{
		OnNativeKeyboardEvent(inputSource, down, ctrl, shift, alt, meta, code, key, repeat);

		return Task.CompletedTask;
	}

	private static FocusManager? GetFocusManager()
		=> WebAssemblyWindowWrapper.Instance.Window?.RootElement is { } root ? VisualTree.GetFocusManagerForElement(root) : null;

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
		if (EnterTopmostPopupOverPage(focusManager, WebAssemblyWindowWrapper.Instance.Window?.RootElement?.XamlRoot, first))
		{
			return;
		}

		var reason = first ? XamlSourceFocusNavigationReason.First : XamlSourceFocusNavigationReason.Last;
		MoveFocusOrLeaveApp(focusManager, forward: first,
			() => focusManager.FocusObserver.ProcessNavigateFocusRequest(new XamlSourceFocusNavigationRequest(reason)));
	}

	/// <summary>
	/// Focuses the first or last control of the topmost open popup that Tab can't leave for the page: a light-dismiss popup,
	/// a flyout or a dialog. One with nothing to focus is passed over, except a dialog, which keeps focus from the page
	/// behind it. Returns whether such a popup took the entry.
	/// </summary>
	private static bool EnterTopmostPopupOverPage(FocusManager focusManager, XamlRoot? xamlRoot, bool first)
	{
		if (xamlRoot is null)
		{
			return false;
		}

		// Listed topmost first.
		foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
		{
			var isDialog = popup.Child is ContentDialog;
			if (!isDialog && !popup.IsLightDismissEnabled && popup.AssociatedFlyout is null)
			{
				continue;
			}

			var candidate = first
				? focusManager.GetFirstFocusableElement(popup.PopupPanel)
				: focusManager.GetLastFocusableElement(popup.PopupPanel);
			if (candidate is MenuFlyoutPresenter presenter)
			{
				// A menu's items, not the presenter around them, as when the menu opens.
				candidate = (first ? focusManager.GetFirstFocusableElement(presenter) : focusManager.GetLastFocusableElement(presenter)) ?? presenter;
			}

			if (candidate is null)
			{
				// A flyout with only text, or a TeachingTip's light-dismiss layer: the next popup down. A dialog with nothing
				// to focus keeps focus where it is, as when it opened.
				if (isDialog)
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
			return true;
		}

		return false;
	}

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
