#if HAS_UNO
#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Helpers;
using Uno.UI.Helpers;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Uno_Web;

/// <summary>
/// Browser interop that an app reaches without calling a script API of its own. None of it may evaluate
/// script strings, so it works on a page whose Content-Security-Policy doesn't allow 'unsafe-eval'
/// (run this class with such a policy to check it). The cookie test fails on such a page if the cookie
/// interop evaluates script; an eval in the host probes stops the app at startup instead, before any test.
/// The image test makes the decoding worker fail to start, as such a policy does when it blocks blob: workers.
/// </summary>
[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public partial class Given_ContentSecurityPolicy
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24429")]
	public void When_Browser_Host_Probed()
	{
		var host = DeviceTargetHelper.BrowserHost;
		var appleKeyboard = DeviceTargetHelper.UsesAppleKeyboardLayout;

		Assert.IsTrue(Enum.IsDefined(host), $"Unexpected host {host}");
		// An iOS host always reports an Apple platform: the touch check only ever turns a Mac into one.
		Assert.IsTrue(host != BrowserHostPlatform.iOS || appleKeyboard, "An iOS host must use the Apple keyboard layout.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24429")]
	public void When_Cookie_Set_Then_Read_Back()
	{
		var name = "uno-csp-" + Guid.NewGuid().ToString("N");
		// Not valid unescaped in a single-quoted script literal: guards against a string-built setter.
		const string value = "it's-fine";

		var manager = CookieApi.GetDefault();
		try
		{
			CookieApi.Set(manager, name, value);

			Assert.AreEqual(value, CookieApi.Find(manager, name));
		}
		finally
		{
			CookieApi.Delete(manager, name);
		}

		Assert.IsNull(CookieApi.Find(manager, name));
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24429")]
	public async Task When_Image_Decode_Worker_Cannot_Start()
	{
		// A policy that blocks blob: workers makes the worker fail the same way as a script URL that doesn't
		// exist: an error event, and no answer.
		using var loader = JSHost.GlobalThis.GetPropertyAsJSObject("Uno")!.GetPropertyAsJSObject("UI")!
			.GetPropertyAsJSObject("Runtime")!.GetPropertyAsJSObject("ImageLoader")!;
		var scriptUrl = loader.GetPropertyAsString("workerScriptUrl")!;
		var workerCount = loader.GetPropertyAsInt32("workerCount");
		var workersUnavailable = loader.GetPropertyAsBoolean("workersUnavailable");
		var decodeWorkersUnavailable = ImageSourceHelpers.BrowserDecodeWorkersUnavailable;
		using var availableWorkers = loader.GetPropertyAsJSObject("availableWorkers")!;
		using var noWorkers = NativeMethods.NewArray();
		using var location = JSHost.GlobalThis.GetPropertyAsJSObject("location")!;

		loader.SetProperty("workerScriptUrl", "blob:" + location.GetPropertyAsString("origin") + "/" + Guid.NewGuid());
		loader.SetProperty("availableWorkers", noWorkers);
		loader.SetProperty("workerCount", 0);
		// Earlier image tests may have found the workers blocked already (under a policy that blocks them).
		loader.SetProperty("workersUnavailable", false);
		ImageSourceHelpers.BrowserDecodeWorkersUnavailable = false;
		try
		{
			await AssertOpens(TestPngEncoder.CreateSolidPng(4, 4, Colors.Red), Colors.Red);
			Assert.IsTrue(ImageSourceHelpers.BrowserDecodeWorkersUnavailable, "The failed worker wasn't reported.");

			var loads = loader.GetPropertyAsInt32("sequenceNumber");
			await AssertOpens(TestPngEncoder.CreateSolidPng(4, 4, Colors.Blue), Colors.Blue);
			Assert.AreEqual(loads, loader.GetPropertyAsInt32("sequenceNumber"), "The second image was sent to the worker again.");
		}
		finally
		{
			loader.SetProperty("workerScriptUrl", scriptUrl);
			loader.SetProperty("availableWorkers", availableWorkers);
			loader.SetProperty("workerCount", workerCount);
			loader.SetProperty("workersUnavailable", workersUnavailable);
			ImageSourceHelpers.BrowserDecodeWorkersUnavailable = decodeWorkersUnavailable;
		}

		static async Task AssertOpens(byte[] png, Windows.UI.Color color)
		{
			var bitmap = new BitmapImage();
			var opened = new TaskCompletionSource<string?>();
			bitmap.ImageOpened += (_, _) => opened.TrySetResult(null);
			bitmap.ImageFailed += (_, e) => opened.TrySetResult(e.ErrorMessage);
			var image = new Image { Width = 20, Height = 20, Source = bitmap };
			await UITestHelper.Load(image);

			// Without an answer from the worker the load never completes: fail rather than hang the run.
			await bitmap.SetSourceAsync(new MemoryStream(png)).WaitAsync(TimeSpan.FromSeconds(10));
			var error = await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.IsNull(error, $"The image failed to open: {error}");
			var screenshot = await UITestHelper.ScreenShot(image);
			ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height / 2, color);
		}
	}

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Array.of")]
		public static partial JSObject NewArray();
	}

	// The browser runtime assembly isn't referenced by the runtime tests project.
	private static class CookieApi
	{
		private const string Assembly = ", Uno.UI.Runtime.WebAssembly.Browser";

		private static readonly Type _manager = Type.GetType("Uno.Web.Http.CookieManager" + Assembly, throwOnError: true)!;
		private static readonly Type _cookie = Type.GetType("Uno.Web.Http.Cookie" + Assembly, throwOnError: true)!;
		private static readonly Type _request = Type.GetType("Uno.Web.Http.SetCookieRequest" + Assembly, throwOnError: true)!;

		public static object GetDefault() => _manager.GetMethod("GetDefault")!.Invoke(null, null)!;

		public static void Set(object manager, string name, string value)
		{
			var request = Activator.CreateInstance(_request, Activator.CreateInstance(_cookie, name, value));
			_manager.GetMethod("SetCookie")!.Invoke(manager, new[] { request });
		}

		public static string? Find(object manager, string name)
		{
			var cookie = _manager.GetMethod("FindCookie")!.Invoke(manager, new object[] { name });
			return cookie is null ? null : (string?)_cookie.GetProperty("Value")!.GetValue(cookie);
		}

		public static void Delete(object manager, string name)
			=> _manager.GetMethod("DeleteCookie")!.Invoke(manager, new object?[] { name, null, null });
	}
}
#endif
