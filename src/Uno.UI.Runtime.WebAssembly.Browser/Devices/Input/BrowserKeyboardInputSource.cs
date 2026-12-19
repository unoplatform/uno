using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Uno.Foundation.Logging;
using Uno.UI.Xaml;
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

	[JSImport("globalThis.Uno.UI.Runtime.BrowserKeyboardInputSource.onTabProcessed")]
	private static partial void OnTabProcessed(bool handled, bool shift);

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

		if (down && string.Equals(key, "Tab", StringComparison.Ordinal))
		{
			LastTabWasForward = !shift;
		}

		if (down)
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
		var result = OnNativeKeyboardEvent(inputSource, down, ctrl, shift, alt, meta, code, key, repeat);

		// The script cancelled the browser's own Tab without waiting for this answer: it needs to know whether focus moved.
		if (down && string.Equals(key, "Tab", StringComparison.Ordinal))
		{
			OnTabProcessed(result == (byte)HtmlEventDispatchResult.PreventDefault, shift);
		}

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
