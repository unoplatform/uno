#nullable enable

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_Helpers;

[TestClass]
[RunsOnUIThread]
public class Given_RuntimePlatformHelper
{
	[TestMethod]
	public void When_Current_Then_Matches_Host()
	{
		// Detected here from the host itself, not through RuntimePlatformHelper, so a host that forgets to register shows up.
		Assert.AreEqual(DetectPlatform(), RuntimePlatformHelper.Current);
	}

	[TestMethod]
	public void When_Current_Then_Matches_Test_Platform()
	{
		Assert.AreEqual(RuntimePlatformHelper.Current.ToString(), RuntimeTestsPlatformHelper.CurrentPlatform.ToString());
	}

	private static UnoRuntimePlatform DetectPlatform()
	{
#if HAS_UNO
		if (OperatingSystem.IsBrowser())
		{
			return UnoRuntimePlatform.Wasm;
		}

		if (OperatingSystem.IsAndroid())
		{
			return UnoRuntimePlatform.Android;
		}

		if (OperatingSystem.IsTvOS())
		{
			return UnoRuntimePlatform.TvOS;
		}

		if (OperatingSystem.IsIOS())
		{
			return UnoRuntimePlatform.IOS;
		}

		if (Microsoft.UI.Xaml.Application.Current.Host is not { } host)
		{
			return UnoRuntimePlatform.Islands;
		}

		return host.GetType().Assembly.GetName().Name switch
		{
			"Uno.UI.Runtime.Win32" => UnoRuntimePlatform.Win32,
			"Uno.UI.Runtime.X11" => UnoRuntimePlatform.X11,
			"Uno.UI.Runtime.Wayland" => UnoRuntimePlatform.Wayland,
			"Uno.UI.Runtime.MacOS" => UnoRuntimePlatform.MacOS,
			"Uno.UI.Runtime.Linux.FrameBuffer" => UnoRuntimePlatform.FrameBuffer,
			"Uno.UI.Runtime.Headless" => UnoRuntimePlatform.Headless,
			var name => throw new AssertFailedException($"Unmapped host assembly {name}"),
		};
#else
		return UnoRuntimePlatform.WinAppSDK;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop | RuntimeTestPlatforms.WinAppSDK)]
	public void When_Desktop_Then_IsDesktop()
	{
		Assert.IsTrue(RuntimePlatformHelper.Current.IsDesktop());
		Assert.IsFalse(RuntimePlatformHelper.Current.IsMobile());
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Mobile)]
	public void When_Mobile_Then_IsMobile()
	{
		Assert.IsTrue(RuntimePlatformHelper.Current.IsMobile());
		Assert.IsFalse(RuntimePlatformHelper.Current.IsDesktop());
	}

	[TestMethod]
	public void When_Renderer_Then_Matches_Test_Backend()
	{
		var xamlRoot = TestServices.WindowHelper.XamlRoot;

		// RuntimeTestsBackendHelper reads the negotiated backend on its own, so it also covers a WebGPU fallback.
		var backend = RuntimeTestsBackendHelper.CurrentBackend;

		Assert.AreEqual(backend == RuntimeTestBackends.Skia, RuntimePlatformHelper.IsSkia(xamlRoot));
		Assert.AreEqual(backend == RuntimeTestBackends.WebGpu, RuntimePlatformHelper.IsWebGpu(xamlRoot));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public void When_Uno_Renders_Then_Exactly_One_Renderer()
	{
		var xamlRoot = TestServices.WindowHelper.XamlRoot;

		Assert.AreNotEqual(RuntimePlatformHelper.IsSkia(xamlRoot), RuntimePlatformHelper.IsWebGpu(xamlRoot));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.WinAppSDK)]
	public void When_WinAppSDK_Then_No_Uno_Renderer()
	{
		var xamlRoot = TestServices.WindowHelper.XamlRoot;

		Assert.IsFalse(RuntimePlatformHelper.IsSkia(xamlRoot));
		Assert.IsFalse(RuntimePlatformHelper.IsWebGpu(xamlRoot));
	}
}
