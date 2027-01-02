#if HAS_UNO
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Uno.Foundation.Extensibility;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Input;

[TestClass]
public class Given_GestureRecognizer
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	public void When_Win32_Then_MultiTap_Window_Is_System_DoubleClickTime()
	{
		// The system default equals the fallback value, so also check that the value is provided.
		Assert.IsTrue(ApiExtensibility.IsRegistered<IGestureRecognizerExtension>());
		Assert.AreEqual(GetDoubleClickTime() * 1000UL, GestureRecognizer.ResolvedMultiTapMaxDelayMicroseconds);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	public void When_MacOS_Then_MultiTap_Window_Is_System_DoubleClickInterval()
	{
		var seconds = objc_msgSend_double(objc_getClass("NSEvent"), sel_registerName("doubleClickInterval"));

		// The system default equals the fallback value, so also check that the value is provided.
		Assert.IsTrue(ApiExtensibility.IsRegistered<IGestureRecognizerExtension>());
		Assert.AreEqual(seconds * 1_000_000, GestureRecognizer.ResolvedMultiTapMaxDelayMicroseconds, delta: 1);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	[DynamicDependency("get_DoubleTapTimeout", "Android.Views.ViewConfiguration", "Mono.Android")]
	[UnconditionalSuppressMessage("Trimming", "IL2035", Justification = "The assembly only exists on Android, the only platform this test runs on.")]
	public void When_Android_Then_MultiTap_Window_Is_System_DoubleTapTimeout()
	{
		var viewConfiguration = Type.GetType("Android.Views.ViewConfiguration, Mono.Android", throwOnError: true)!;
		var milliseconds = (int)viewConfiguration.GetMethod("get_DoubleTapTimeout")!.Invoke(null, null)!;

		Assert.AreEqual((ulong)milliseconds * 1000UL, GestureRecognizer.ResolvedMultiTapMaxDelayMicroseconds);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UIKit)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	public void When_UIKit_Then_MultiTap_Window_Matches_UITapGestureRecognizer()
		=> Assert.AreEqual(350_000UL, GestureRecognizer.ResolvedMultiTapMaxDelayMicroseconds);

	// The value depends on the desktop environment, so only the registration can be checked.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19162")]
	public void When_Linux_Desktop_Then_MultiTap_Window_Is_Provided()
	{
		Assert.IsTrue(ApiExtensibility.CreateInstance<IGestureRecognizerExtension>(null, out var extension));
		Assert.IsNotNull(extension.MultiTapMaxDelayMicroseconds);
	}

	[DllImport("user32.dll")]
	private static extern uint GetDoubleClickTime();

	[DllImport("/usr/lib/libobjc.dylib")]
	private static extern nint objc_getClass(string name);

	[DllImport("/usr/lib/libobjc.dylib")]
	private static extern nint sel_registerName(string name);

	[DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
	private static extern double objc_msgSend_double(nint receiver, nint selector);
}
#endif
