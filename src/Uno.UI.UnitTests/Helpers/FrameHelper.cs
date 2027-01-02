using Microsoft.UI.Composition;

namespace Uno.UI.Tests.Helpers;

internal static class FrameHelper
{
	/// <summary>
	/// Ticks the storyboards. The unit test host has no window that produces frames, so nothing else does.
	/// </summary>
	internal static void RaiseFrame()
	{
		var compositor = Compositor.GetSharedCompositor();
		compositor.FrameTicks.RaiseFrameStarting(compositor.TimestampInTicks, 0);
	}
}
