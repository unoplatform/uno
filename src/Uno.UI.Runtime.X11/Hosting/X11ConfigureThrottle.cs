#nullable enable

using System;

namespace Uno.UI.Runtime.X11;

// Kept standalone so the throttle calculation can be unit-tested without an X11 display.
internal static class X11ConfigureThrottle
{
	// DispatcherTimer intervals must be positive, so clamp the remainder to at least 1 ms.
	internal static TimeSpan GetRemainingFrameInterval(double frameIntervalMs, double elapsedMs)
		=> TimeSpan.FromMilliseconds(Math.Max(1, frameIntervalMs - elapsedMs));
}
