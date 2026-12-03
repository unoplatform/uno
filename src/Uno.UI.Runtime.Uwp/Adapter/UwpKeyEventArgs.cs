#nullable enable

namespace Uno.UI.Runtime.Uwp;

/// <summary>A <c>CoreWindow.KeyDown</c>/<c>KeyUp</c>, flattened.</summary>
public sealed class UwpKeyEventArgs : UwpHandledEventArgs
{
	/// <summary>The <c>VirtualKey</c> value, gamepad keys included (e.g. <c>GamepadDPadLeft</c> = 205).</summary>
	public required int VirtualKey { get; init; }

	/// <summary>The modifier keys held when the event was raised (from <c>CoreWindow.GetKeyState</c>).</summary>
	public UwpKeyModifiers Modifiers { get; init; }

	public uint ScanCode { get; init; }

	public uint RepeatCount { get; init; }

	public bool IsExtendedKey { get; init; }

	public bool IsMenuKeyDown { get; init; }

	public bool WasKeyDown { get; init; }

	public bool IsKeyReleased { get; init; }

	/// <summary><c>KeyEventArgs.DeviceId</c>, which tells a keyboard from a gamepad or remote.</summary>
	public string? DeviceId { get; init; }
}
