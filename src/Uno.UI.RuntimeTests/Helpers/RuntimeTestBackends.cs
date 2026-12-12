using System;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The renderer that draws the UI. Orthogonal to <see cref="RuntimeTestPlatforms"/>: every Uno Platform target
/// runs under Skia or WebGPU, chosen at startup, so a test that depends on one conditions on this instead.
/// </summary>
[Flags]
public enum RuntimeTestBackends
{
	/// <summary>No renderer negotiated yet.</summary>
	None = 0,

	Skia = 1 << 0,
	WebGpu = 1 << 1,

	/// <summary>WinUI's own compositor, on the WinAppSDK head.</summary>
	WinAppSDK = 1 << 2,

	UnoPlatform = Skia | WebGpu,
	All = UnoPlatform | WinAppSDK,
}
