// Also compiled into the runtime tests as the [Flags] RuntimeTestPlatforms, so both share one list of platforms.
#if IS_RUNTIME_UI_TESTS
using System;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

[Flags]
public enum RuntimeTestPlatforms
#else
namespace Uno.UI.Helpers;

/// <summary>
/// The platform the app is currently running on.
/// </summary>
public enum UnoRuntimePlatform
#endif
{
#if IS_RUNTIME_UI_TESTS
	None = 0,
#else
	/// <summary>
	/// The platform is not known yet (no Uno Platform host has started) or is not recognized.
	/// </summary>
	Unknown = 0,
#endif

	/// <summary>
	/// WinUI on Windows App SDK, rendered by WinUI rather than by Uno Platform.
	/// </summary>
	WinAppSDK = 1 << 0,

	/// <summary>
	/// Windows (Win32).
	/// </summary>
	Win32 = 1 << 1,

	/// <summary>
	/// Linux (X11).
	/// </summary>
	X11 = 1 << 2,

	/// <summary>
	/// macOS.
	/// </summary>
	MacOS = 1 << 3,

	/// <summary>
	/// An island hosted inside a non-Uno Platform application.
	/// </summary>
	Islands = 1 << 4,

	/// <summary>
	/// The browser (WebAssembly).
	/// </summary>
	Wasm = 1 << 5,

	/// <summary>
	/// Android.
	/// </summary>
	Android = 1 << 6,

	/// <summary>
	/// iOS.
	/// </summary>
	IOS = 1 << 7,

	/// <summary>
	/// tvOS.
	/// </summary>
	TvOS = 1 << 8,

	/// <summary>
	/// The Linux framebuffer.
	/// </summary>
	FrameBuffer = 1 << 9,

	/// <summary>
	/// Headless, without a display.
	/// </summary>
	Headless = 1 << 10,

	/// <summary>
	/// Linux (Wayland).
	/// </summary>
	Wayland = 1 << 11,

#if IS_RUNTIME_UI_TESTS
	UIKit = IOS | TvOS,
	Mobile = Android | UIKit,
	Desktop = Win32 | X11 | Wayland | MacOS | Islands | FrameBuffer,
	UnoPlatform = Desktop | Wasm | Mobile | Headless,
#endif
}
