#nullable enable

using System;
using System.Reflection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Input;

[TestClass]
public class Given_AndroidPointerHelpers
{
	// The touchscreen of a Pixel 6; real devices report small, non-negative ids
	private const int TouchscreenDeviceId = 4;

	// Events injected through the InputManager (UI test drivers, adb, scrcpy) report a DeviceId of -1
	private const int InjectedDeviceId = -1;

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27234")]
	public void When_Injected_Touches_Then_Each_Touch_Is_A_Distinct_Pointer()
	{
		var first = GetPointerId(nativePointerId: 0, InjectedDeviceId);
		var second = GetPointerId(nativePointerId: 1, InjectedDeviceId);

		Assert.AreNotEqual(first, second, "Both injected touches were reported as the same pointer.");
		Assert.AreEqual(0x007F_FFFFu, first);
		Assert.AreEqual(0x00FF_FFFFu, second);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
	public void When_Device_Touches_Then_PointerId_Combines_Native_Id_And_DeviceId()
	{
		// The native id goes in bits 23 to 30, the DeviceId below it
		Assert.AreEqual(0x0000_0004u, GetPointerId(nativePointerId: 0, TouchscreenDeviceId));
		Assert.AreEqual(0x0080_0004u, GetPointerId(nativePointerId: 1, TouchscreenDeviceId));
	}

	private static uint GetPointerId(int nativePointerId, int deviceId)
	{
		// This assembly is compiled for Skia in general, so it can't reference the Android-only PointerHelpers directly.
		// Both names are string constants so that the NativeAOT trimmer keeps the method.
		var method = Type.GetType("Uno.UI.Xaml.Extensions.PointerHelpers, Uno.WinRT")
			?.GetMethod("GetPointerId", BindingFlags.NonPublic | BindingFlags.Static, [typeof(int), typeof(int)]);
		Assert.IsNotNull(method, "PointerHelpers.GetPointerId(int, int) was not found in Uno.WinRT.");

		return (uint)method.Invoke(null, [nativePointerId, deviceId])!;
	}
}
