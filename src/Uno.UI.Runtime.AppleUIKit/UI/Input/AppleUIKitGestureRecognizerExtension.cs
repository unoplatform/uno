#nullable enable

using Microsoft.UI.Input;

namespace Uno.UI.Runtime.AppleUIKit;

internal sealed class AppleUIKitGestureRecognizerExtension : IGestureRecognizerExtension
{
	public static AppleUIKitGestureRecognizerExtension Instance { get; } = new();

	// UIKit has no public API for this. 350 ms is what UITapGestureRecognizer uses between successive taps.
	public ulong? MultiTapMaxDelayMicroseconds => 350_000;
}
