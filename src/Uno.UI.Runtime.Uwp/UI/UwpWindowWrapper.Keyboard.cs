#nullable enable

using System;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Uno.UI.Runtime.Uwp.UI;

internal sealed partial class UwpWindowWrapper : IUnoKeyboardInputSource
{
	public event TypedEventHandler<object, KeyEventArgs>? KeyDown;

	public event TypedEventHandler<object, KeyEventArgs>? KeyUp;

	public event TypedEventHandler<object, CharacterReceivedEventArgs>? CharacterReceived;

	// A character-producing KeyDown waits here for the CharacterReceived that CoreWindow sends right after it.
	private UwpKeyEventArgs? _pendingKeyDown;

	private UwpInputTrace? _inputTrace;

	private void InitializeKeyboard()
	{
		_inputTrace = UwpInputTrace.TryCreate(_adapter.ApplicationDataRootPath, () => XamlRoot);
		if (_inputTrace is { } trace)
		{
			_renderer.FrameRequested = trace.OnFrameRequested;
			_renderer.FrameRendered = trace.OnFrameRendered;
		}

		_adapter.KeyDown += OnAdapterKeyDown;
		_adapter.KeyUp += OnAdapterKeyUp;
		_adapter.CharacterReceived += OnAdapterCharacterReceived;
	}

	private void OnAdapterKeyDown(object? sender, UwpKeyEventArgs e)
	{
		_inputTrace?.Key("in", e);
		FlushPendingKeyDown(null);

		// Ctrl/Alt combos and non-typing keys (gamepad included) never get a character: raise them right away so
		// that Handled reaches CoreWindow.
		if (!MayProduceCharacter(e))
		{
			RaiseKeyDown(e, null);
			return;
		}

		_pendingKeyDown = e;
		_adapter.Post(() =>
		{
			if (ReferenceEquals(_pendingKeyDown, e))
			{
				FlushPendingKeyDown(null);
			}
		});
	}

	private void OnAdapterKeyUp(object? sender, UwpKeyEventArgs e)
	{
		FlushPendingKeyDown(null);

		var focusBefore = _inputTrace?.FocusedElement();
		var args = new KeyEventArgs(e.DeviceId ?? "keyboard", (VirtualKey)e.VirtualKey, (VirtualKeyModifiers)e.Modifiers, ToStatus(e));
		KeyUp?.Invoke(this, args);
		e.Handled = args.Handled;
		TraceRaised("up", e, focusBefore);
	}

	private void OnAdapterCharacterReceived(object? sender, UwpCharacterReceivedEventArgs e)
	{
		var c = (char)e.KeyCode;
		_inputTrace?.Write($"char   0x{e.KeyCode:X2} pending={_pendingKeyDown is not null}");

		if (_pendingKeyDown is { } pending)
		{
			// Tab and control characters (Ctrl+letter) are not text; Enter's CR is kept for the Enter key.
			var isText = pending.VirtualKey != (int)VirtualKey.Tab && (!char.IsControl(c) || c is '\r' or '\n');
			FlushPendingKeyDown(isText ? c : null);
			return;
		}

		// No key behind it: a touch keyboard or IME committed text.
		if (!char.IsControl(c))
		{
			var status = new CorePhysicalKeyStatus
			{
				ScanCode = e.ScanCode,
				RepeatCount = e.RepeatCount,
				IsExtendedKey = e.IsExtendedKey,
				IsMenuKeyDown = e.IsMenuKeyDown,
				WasKeyDown = e.WasKeyDown,
				IsKeyReleased = e.IsKeyReleased,
			};
			var args = new CharacterReceivedEventArgs(e.KeyCode, status);
			CharacterReceived?.Invoke(this, args);
			e.Handled = args.Handled;
		}
	}

	private void FlushPendingKeyDown(char? unicodeKey)
	{
		if (_pendingKeyDown is { } pending)
		{
			_pendingKeyDown = null;
			RaiseKeyDown(pending, unicodeKey);
		}
	}

	private void RaiseKeyDown(UwpKeyEventArgs e, char? unicodeKey)
	{
		var args = new KeyEventArgs(
			e.DeviceId ?? "keyboard",
			(VirtualKey)e.VirtualKey,
			(VirtualKeyModifiers)e.Modifiers,
			ToStatus(e),
			unicodeKey);
		var focusBefore = _inputTrace?.FocusedElement();
		KeyDown?.Invoke(this, args);
		e.Handled = args.Handled;
		TraceRaised(unicodeKey is { } c ? $"down'{(char.IsControl(c) ? '?' : c)}'" : "down", e, focusBefore);
	}

	private void TraceRaised(string phase, UwpKeyEventArgs e, string? focusBefore)
	{
		if (_inputTrace is { } trace)
		{
			trace.Key(phase, e, e.Handled);
			trace.Arm(phase);
			var focusAfter = trace.FocusedElement();
			trace.Write(focusAfter == focusBefore ? $"         focus= {focusAfter}" : $"         focus: {focusBefore}{Environment.NewLine}             => {focusAfter}");
		}
	}

	/// <summary>A key press from <see cref="UwpDemoScript"/>, raised as if <c>CoreWindow</c> sent it. View thread.</summary>
	internal void InjectKeyDown(VirtualKey key, char? character)
	{
		UwpKeyEventArgs args = new() { VirtualKey = (int)key, DeviceId = IsGamepad(key) ? "gamepad" : null };
		OnAdapterKeyDown(_adapter, args);
		if (character is { } c)
		{
			OnAdapterCharacterReceived(_adapter, new UwpCharacterReceivedEventArgs { KeyCode = c });
		}

		// The system turns an unhandled B press into a back request.
		if (key == VirtualKey.GamepadB && !args.Handled)
		{
			SystemNavigationManager.GetForCurrentView().RequestBack();
		}
	}

	internal void InjectKeyUp(VirtualKey key)
		=> OnAdapterKeyUp(_adapter, new UwpKeyEventArgs { VirtualKey = (int)key, WasKeyDown = true, IsKeyReleased = true, DeviceId = IsGamepad(key) ? "gamepad" : null });

	private static bool IsGamepad(VirtualKey key) => key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft;

	private static CorePhysicalKeyStatus ToStatus(UwpKeyEventArgs e) => new()
	{
		ScanCode = e.ScanCode,
		RepeatCount = e.RepeatCount,
		IsExtendedKey = e.IsExtendedKey,
		IsMenuKeyDown = e.IsMenuKeyDown,
		WasKeyDown = e.WasKeyDown,
		IsKeyReleased = e.IsKeyReleased,
	};

	private static bool MayProduceCharacter(UwpKeyEventArgs e)
	{
		if ((e.Modifiers & (UwpKeyModifiers.Control | UwpKeyModifiers.Menu | UwpKeyModifiers.Windows)) != 0)
		{
			return false;
		}

		return e.VirtualKey is
			(>= 0x30 and <= 0x39) // 0-9
			or (>= 0x41 and <= 0x5A) // A-Z
			or (>= 0x60 and <= 0x6F) // numpad digits and operators
			or 0x0D // Enter
			or 0x20 // Space
			or (>= 0xBA and <= 0xC0) // OEM punctuation
			or (>= 0xDB and <= 0xDF)
			or 0xE2;
	}
}
