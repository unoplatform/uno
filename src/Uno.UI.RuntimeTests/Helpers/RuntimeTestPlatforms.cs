using System;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

[Flags]
public enum RuntimeTestPlatforms
{
	None = 0,

	// Rendered by WinUI itself rather than by Uno Platform
	WinAppSdk = 1 << 0,

	// Uno Platform targets; each runs under any drawing backend, see RuntimeTestBackends
	Win32 = 1 << 7,
	X11 = 1 << 8,
	MacOS = 1 << 9,
	Islands = 1 << 10,
	Wasm = 1 << 11,
	Android = 1 << 12,
	IOS = 1 << 13,
	TvOS = 1 << 15,
	FrameBuffer = 1 << 16,
	Wayland = 1 << 17,

	// Combined platforms
	UIKit = IOS | TvOS,
	Mobile = Android | UIKit,
	Desktop = Win32 | X11 | MacOS | Islands | FrameBuffer | Wayland,
	UnoPlatform = Desktop | Wasm | Mobile,
}
