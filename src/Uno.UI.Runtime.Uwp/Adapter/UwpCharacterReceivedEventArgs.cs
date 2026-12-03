#nullable enable

namespace Uno.UI.Runtime.Uwp;

/// <summary>A <c>CoreWindow.CharacterReceived</c>, flattened.</summary>
public sealed class UwpCharacterReceivedEventArgs : UwpHandledEventArgs
{
	/// <summary>The UTF-16 code unit (<c>CharacterReceivedEventArgs.KeyCode</c>).</summary>
	public required uint KeyCode { get; init; }

	public uint ScanCode { get; init; }

	public uint RepeatCount { get; init; }

	public bool IsExtendedKey { get; init; }

	public bool IsMenuKeyDown { get; init; }

	public bool WasKeyDown { get; init; }

	public bool IsKeyReleased { get; init; }
}
