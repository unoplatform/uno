#nullable enable

#if HAS_UNO

using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Uno_UI_Hosting;

/// <summary>
/// When start-up throws before the first frame, the browser's loading screen must say so instead of staying up
/// forever with the exception only in the console. The test app is long started, so each test puts a stand-in
/// loading screen in the page and runs the host's launch with an app that fails to construct.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_WebAssemblyBrowserHost_StartupFailure
{
	private const string HostTypeName = "Uno.UI.Runtime.WebAssembly.Browser.WebAssemblyBrowserHost, Uno.UI.Runtime.WebAssembly.Browser";
	private const string LoaderId = "startup-failure-test-loader";
	private const string Bootstrapper = "globalThis.Uno.WebAssembly.Bootstrap.Bootstrapper";

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Launch_Throws_Before_First_Frame()
	{
		using var _ = new SplashScreenState(isRemoved: false);
		var host = CreateFailingHost();

		await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => RunLoop(host));

		Assert.AreEqual("This application failed to start.", InvokeBrowserJs($"document.querySelector('#{LoaderId} .uno-startup-failure p')?.textContent ?? 'no notice'"));
		Assert.AreEqual("error", InvokeBrowserJs($"document.getElementById('{LoaderId}').getAttribute('loading-alert') ?? 'none'"));
		// The exception's text is for a Debug build only: a Release app's users don't get stack traces.
		var details = InvokeBrowserJs($"document.querySelector('#{LoaderId} .uno-startup-failure pre')?.textContent ?? 'no details'");
		if (IsDebugBuild)
		{
			StringAssert.Contains(details, "Start-up failure for a test");
		}
		else
		{
			Assert.AreEqual("no details", details);
		}

		// An app that still draws its first frame takes the notice away with the loading screen.
		GetHostType().GetMethod("RemoveSplashScreen", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(host, null);
		Assert.AreEqual("0", InvokeBrowserJs("String(document.getElementsByClassName('uno-startup-failure').length)"));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Launch_Throws_After_First_Frame()
	{
		using var _ = new SplashScreenState(isRemoved: true);

		await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => RunLoop(CreateFailingHost()));

		Assert.AreEqual("0", InvokeBrowserJs("String(document.getElementsByClassName('uno-startup-failure').length)"));
		Assert.AreEqual("none", InvokeBrowserJs($"document.getElementById('{LoaderId}').getAttribute('loading-alert') ?? 'none'"));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Bootstrapper_Has_Its_Own_Failure_Screen()
	{
		using var _ = new SplashScreenState(isRemoved: false);
		InvokeBrowserJs($"(() => {{ globalThis.__unoTestFailures = []; {Bootstrapper}.showFailure = d => globalThis.__unoTestFailures.push(String(d)); return 'ok'; }})()");

		await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => RunLoop(CreateFailingHost()));

		// The bootstrapper's screen is the only one: no second message, no second announcement.
		Assert.AreEqual("1", InvokeBrowserJs("String(globalThis.__unoTestFailures.length)"));
		Assert.AreEqual("0", InvokeBrowserJs("String(document.getElementsByClassName('uno-startup-failure').length)"));
		var details = InvokeBrowserJs("globalThis.__unoTestFailures[0]");
		if (IsDebugBuild)
		{
			StringAssert.Contains(details, "Start-up failure for a test");
		}
		else
		{
			Assert.AreEqual("undefined", details);
		}
	}

	private static bool IsDebugBuild
		=> string.Equals(Environment.GetEnvironmentVariable("UNO_BOOTSTRAP_DEBUGGER_ENABLED"), "True", StringComparison.OrdinalIgnoreCase);

	private static Type GetHostType() => Type.GetType(HostTypeName, throwOnError: true)!;

	private static object CreateFailingHost()
		=> Activator.CreateInstance(
			GetHostType(),
			new object[] { new Func<Application>(() => throw new InvalidOperationException("Start-up failure for a test")), false })!;

	private static Task RunLoop(object host)
		=> (Task)GetHostType().GetMethod("RunLoop", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(host, null)!;

	/// <summary>
	/// Puts a stand-in loading screen in the page, sets whether the host thinks it has removed it, and hides the
	/// bootstrapper's own loader entry points, which act on its real (long gone) loader; undoes all of it.
	/// </summary>
	private sealed class SplashScreenState : IDisposable
	{
		private readonly FieldInfo? _isRemovedField;
		private readonly object? _wasRemoved;

		public SplashScreenState(bool isRemoved)
		{
			InvokeBrowserJs(
				$"(() => {{ const l = document.createElement('div'); l.id = '{LoaderId}'; l.className = 'uno-loader uno-persistent-loader';" +
				$" l.appendChild(document.createElement('progress')); document.body.appendChild(l);" +
				$" const b = {Bootstrapper}; globalThis.__unoTestSaved = {{ dismissLoader: Object.getOwnPropertyDescriptor(b, 'dismissLoader'), showFailure: Object.getOwnPropertyDescriptor(b, 'showFailure') }};" +
				$" b.dismissLoader = undefined; b.showFailure = undefined; return 'ok'; }})()");

			// Missing on a build without the start-up failure notice, where the launch must still be run.
			_isRemovedField = GetHostType().GetField("_isSplashScreenRemoved", BindingFlags.NonPublic | BindingFlags.Static);
			_wasRemoved = _isRemovedField?.GetValue(null);
			_isRemovedField?.SetValue(null, isRemoved);
		}

		public void Dispose()
		{
			_isRemovedField?.SetValue(null, _wasRemoved);
			InvokeBrowserJs(
				$"(() => {{ document.getElementById('{LoaderId}')?.remove();" +
				" for (const n of [...document.getElementsByClassName('uno-startup-failure')]) n.remove();" +
				$" const b = {Bootstrapper}, s = globalThis.__unoTestSaved;" +
				" for (const name of ['dismissLoader', 'showFailure']) { delete b[name]; if (s[name]) Object.defineProperty(b, name, s[name]); }" +
				" delete globalThis.__unoTestSaved; delete globalThis.__unoTestFailures; return 'ok'; })()");
		}
	}
}

#endif
