using System;
using System.Linq;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

internal static class RuntimeTestsPlatformHelper
{
	private static readonly Lazy<RuntimeTestPlatforms> _currentPlatform = new Lazy<RuntimeTestPlatforms>(GetCurrentPlatform);

	/// <summary>
	/// Returns the current runtime test platform.
	/// </summary>
	public static RuntimeTestPlatforms CurrentPlatform => _currentPlatform.Value;

	private static RuntimeTestPlatforms GetCurrentPlatform()
	{
		var values = Enum.GetValues<RuntimeTestPlatforms>();
		var currentPlatform = default(RuntimeTestPlatforms);
		var counter = 0;
		foreach (var value in values.Where(HasSingleFlag))
		{
			if (IsCurrentTarget(value))
			{
				currentPlatform |= value;
				counter++;
			}
		}

		if (counter == 0)
		{
			throw new InvalidOperationException("Unrecognized runtime platform.");
		}

		if (counter > 1)
		{
			throw new InvalidOperationException($"Multiple runtime platforms detected ({currentPlatform:g})");
		}

		return currentPlatform;
	}

	private static bool HasSingleFlag(RuntimeTestPlatforms value)
	{
		var numericValue = Convert.ToInt64(value);

		// Check if exactly one bit is set (i.e., power of two)
		return numericValue != 0 && (numericValue & (numericValue - 1)) == 0;
	}

	private static bool IsCurrentTarget(RuntimeTestPlatforms singlePlatform)
	{
		return singlePlatform switch
		{
			RuntimeTestPlatforms.WinAppSdk => IsWinAppSdk(),
			RuntimeTestPlatforms.Win32 => IsUnoPlatform() && IsWin32Host(),
			RuntimeTestPlatforms.X11 => IsUnoPlatform() && IsX11Host(),
			RuntimeTestPlatforms.MacOS => IsUnoPlatform() && IsMacOSHost(),
			RuntimeTestPlatforms.Islands => IsUnoPlatform() && IsIslandsHost(),
			RuntimeTestPlatforms.Wasm => IsUnoPlatform() && OperatingSystem.IsBrowser(),
			RuntimeTestPlatforms.Android => IsUnoPlatform() && OperatingSystem.IsAndroid(),
			RuntimeTestPlatforms.IOS => IsUnoPlatform() && OperatingSystem.IsIOS(),
			RuntimeTestPlatforms.TvOS => IsUnoPlatform() && OperatingSystem.IsTvOS(),
			RuntimeTestPlatforms.FrameBuffer => IsUnoPlatform() && IsFrameBufferHost(),
			RuntimeTestPlatforms.Wayland => IsUnoPlatform() && IsWaylandHost(),
			_ => throw new ArgumentException(nameof(singlePlatform)),
		};
	}

	private static bool IsHostAssembly(string name)
#if __SKIA__
		=> Microsoft.UI.Xaml.Application.Current.Host?.GetType().Assembly.GetName().Name == name;
#else
		=> false;
#endif

	private static bool IsUnoPlatform() =>
#if __SKIA__
		true;
#else
		false;
#endif

	private static bool IsWinAppSdk() =>
#if WINAPPSDK
		true;
#else
		false;
#endif

	private static bool IsWin32Host()
		=> IsHostAssembly("Uno.UI.Runtime.Win32");

	private static bool IsX11Host()
		=> IsHostAssembly("Uno.UI.Runtime.X11");

	private static bool IsFrameBufferHost()
		=> IsHostAssembly("Uno.UI.Runtime.Linux.FrameBuffer");

	private static bool IsWaylandHost()
		=> IsHostAssembly("Uno.UI.Runtime.Wayland");

	private static bool IsMacOSHost()
		=> IsHostAssembly("Uno.UI.Runtime.MacOS");

	private static bool IsBrowserHost()
		=> IsHostAssembly("Uno.UI.Runtime.WebAssembly.Browser");

	private static bool IsIslandsHost()
#if __SKIA__
		=> Microsoft.UI.Xaml.Application.Current.Host is null;
#else
		=> false;
#endif
}
