#if HAS_UNO_WINUI
using System;
using System.Threading;
using System.Threading.Tasks;
using Private.Infrastructure;
using Microsoft.UI.Xaml.Controls;
using System.Linq;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Markup;
using System.Text;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Helpers;
using Uno.UI.NativeElementHosting;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[PlatformSensitive]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.FrameBuffer | RuntimeTestPlatforms.Wayland)]
[NativeAotCondition(RuntimeTestPlatforms.X11, "WebKitGtkSharp creates GLib wrappers such as WebKit.Settings through constructors NativeAOT trims, a follow-up to https://github.com/unoplatform/uno/issues/27230")]
public class Given_WebView2
{
	[TestMethod]
#if __SKIA__
	[Ignore("WebView2 is not yet supported on skia targets")]
#endif
	public async Task When_InvokeScriptAsync()
	{
		var border = new Border();
		var webView = new WebView2();
		webView.Width = 200;
		webView.Height = 200;
		border.Child = webView;
		TestServices.WindowHelper.WindowContent = border;
		bool navigated = false;
		await TestServices.WindowHelper.WaitForLoaded(border);
		webView.NavigationCompleted += (sender, e) => navigated = true;
		webView.NavigateToString("<html><body><div id='test' style='width: 100px; height: 100px; background-color: blue;' /></body></html>");
		await TestServices.WindowHelper.WaitFor(() => navigated, timeoutMS: 10000);

		var sw = Stopwatch.StartNew();
		string color = null;

		do
		{
			// We need to wait for the element to be available, navigated
			// may be set to true too early on wasm.
			color = await webView.ExecuteScriptAsync(
				"""
				(function () {
					let testElement = document.getElementById('test');
					if(testElement){
						return testElement.style.backgroundColor.toString();
					}
					return "";
				})()
				""");

		} while (sw.Elapsed < TimeSpan.FromSeconds(10) && string.IsNullOrEmpty(color.Replace("\"", "")));

		Assert.AreEqual("\"blue\"", color);

		// Change color to red
		await webView.ExecuteScriptAsync("document.getElementById('test').style.backgroundColor = 'red'");
		color = await webView.ExecuteScriptAsync("document.getElementById('test').style.backgroundColor.toString()");

		Assert.AreEqual("\"red\"", color);
	}

	[TestMethod]
	public void When_Mapping_Cleared_With_Different_Case_Before_Native_WebView_Then_It_Is_Removed()
	{
		var coreWebView2 = new WebView2().CoreWebView2;

		coreWebView2.SetVirtualHostNameToFolderMapping("app.local", "WebContent", CoreWebView2HostResourceAccessKind.Allow);
		coreWebView2.ClearVirtualHostNameToFolderMapping("App.Local");

		Assert.AreEqual(0, coreWebView2.HostToFolderMap.Count);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27665")]
	public async Task When_Template_Applied_Then_Layout_Does_Not_Wait_For_The_Browser()
	{
		// A cold browser start on CI has taken 20-55s; one deadline for both waits keeps the test under the runner's 60s limit.
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));

		var webView = new WebView2 { Width = 200, Height = 200 };
		var sibling = new Border { Width = 50, Height = 50 };
		var panel = new StackPanel { Children = { webView, sibling } };

		try
		{
			TestServices.WindowHelper.WindowContent = panel;

			// Applies the WebView2 template, which creates the native WebView.
			panel.UpdateLayout();

			var ensureTask = webView.EnsureCoreWebView2Async().AsTask();
			Assert.IsFalse(ensureTask.IsCompleted, "Layout should not have waited for the browser to start.");
			Assert.AreEqual(50, sibling.ActualWidth, "The sibling should be measured while the browser starts.");

			// A navigation requested before the browser is ready runs once it is.
			var navigationTask = new TaskCompletionSource<bool>();
			webView.NavigationCompleted += (_, args) => navigationTask.TrySetResult(args.IsSuccess);
			webView.NavigateToString("<p>ready</p>");

			await ensureTask.WaitAsync(deadline.Token);
			Assert.IsTrue(await navigationTask.Task.WaitAsync(deadline.Token), "The navigation should succeed.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	[NativeAotCondition(RuntimeTestPlatforms.Win32, "the test reads private fields through reflection")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27780")]
	public async Task When_Collected_Then_Browser_Is_Not_Released_Before_Its_Window()
	{
		var (hwnd, controller) = await LoadAndUnloadWin32WebView2();

		for (var i = 0; i < 50 && controller.IsAlive; i++)
		{
			// The UI thread is blocked here, so it can't destroy the window while the finalizers run.
			var finalized = Task.Run(() =>
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}).Wait(TimeSpan.FromSeconds(20));

			Assert.IsTrue(finalized, "The finalizers should not wait for the UI thread.");
			Assert.IsTrue(
				controller.IsAlive || !IsWindow(hwnd),
				"The browser should stay alive until the UI thread closes it, or it can crash while it starts.");

			await Task.Delay(50);
		}

		Assert.IsFalse(controller.IsAlive, "The browser should be released once its window is destroyed.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26299")]
	[DataRow(@"'hello ""world""'", @"""hello \""world\""""")]
	[DataRow(@"'line 1\nline 2'", @"""line 1\nline 2""")]
	[DataRow(@"'C:\\temp'", @"""C:\\temp""")]
	[DataRow("1 + 1", "2")]
	[DataRow("true", "true")]
	[DataRow("({ color: 'blue' })", @"{""color"":""blue""}")]
	[DataRow("null", "null")]
	[DataRow("undefined", "null")]
	public async Task When_ExecuteScriptAsync_Then_Result_Is_Json(string script, string expectedJson)
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await NavigateToMarker(webView, "script");

			Assert.AreEqual(expectedJson, await webView.ExecuteScriptAsync(script));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25739")]
	public async Task When_Showing_Cross_Origin_Content_Then_It_Can_Use_Browser_Tab_Features()
	{
		var frame = await ShowCrossOriginContent();

		Assert.AreEqual("autoplay *; encrypted-media *; clipboard-write *; publickey-credentials-get *; publickey-credentials-create *", frame.Allow);
		Assert.IsTrue(frame.HasAllowFullscreen, "The frame should allow fullscreen for every origin through the allowfullscreen attribute.");

		if (frame.AllowedFeatures is not null)
		{
			// Chrome allows picture-in-picture for every origin by default.
			Assert.AreEqual(
				"autoplay fullscreen encrypted-media picture-in-picture clipboard-write publickey-credentials-get publickey-credentials-create",
				frame.AllowedFeatures);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25739")]
	public async Task When_Permissions_Policy_Changed_Then_New_Web_View_Uses_It()
	{
		var policy = FeatureConfiguration.WebView2.PermissionsPolicy;
		var defaultPolicy = policy.ToArray();

		try
		{
			policy.Remove("fullscreen");
			policy.Add("camera https://example.com");
			policy.Add("microphone https://example.com");

			// The browser splits a directive on any ASCII whitespace, not only spaces.
			policy.Add("geolocation\nhttps://example.com");

			var frame = await ShowCrossOriginContent();

			Assert.AreEqual(
				"autoplay *; encrypted-media *; clipboard-write *; publickey-credentials-get *; publickey-credentials-create *; " +
				"camera https://example.com; microphone https://example.com; geolocation https://example.com",
				frame.Allow);
			Assert.IsFalse(frame.HasAllowFullscreen, "The frame should not allow fullscreen through the allowfullscreen attribute.");

			if (frame.AllowedFeatures is not null)
			{
				// The camera, the microphone and the location are delegated to another origin only.
				Assert.AreEqual(
					"autoplay encrypted-media picture-in-picture clipboard-write publickey-credentials-get publickey-credentials-create",
					frame.AllowedFeatures);
			}
		}
		finally
		{
			RestorePermissionsPolicy(defaultPolicy);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25739")]
	public async Task When_Default_Feature_Added_Again_Then_Added_Entry_Wins()
	{
		var policy = FeatureConfiguration.WebView2.PermissionsPolicy;
		var defaultPolicy = policy.ToArray();

		try
		{
			// The browser would keep the first directive for a feature, so the default entries must be replaced, not repeated.
			policy.Add("autoplay 'none'");
			policy.Add("fullscreen 'none'");

			var frame = await ShowCrossOriginContent();

			Assert.AreEqual(
				"autoplay 'none'; fullscreen 'none'; encrypted-media *; clipboard-write *; publickey-credentials-get *; publickey-credentials-create *",
				frame.Allow);
			Assert.IsFalse(frame.HasAllowFullscreen, "The frame should not allow fullscreen through the allowfullscreen attribute.");

			if (frame.AllowedFeatures is not null)
			{
				Assert.AreEqual(
					"encrypted-media picture-in-picture clipboard-write publickey-credentials-get publickey-credentials-create",
					frame.AllowedFeatures);
			}
		}
		finally
		{
			RestorePermissionsPolicy(defaultPolicy);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Collected_Then_Native_Iframe_Is_Removed()
	{
		var (webViewReference, elementId) = await LoadNavigateAndUnloadWebView2();

		await AssertCollected(webViewReference, "The WebView2 should be collectable once it left the tree.");

		await TestServices.WindowHelper.WaitFor(
			() => !IsInDom(elementId),
			timeoutMS: 5000,
			message: "The iframe should be removed from the DOM once its WebView2 is collected.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_Then_Native_Iframe_Is_Removed()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await NavigateToMarker(webView, "closed");
			var elementId = GetIframeElementId(webView);

			webView.Close();

			Assert.IsFalse(IsInDom(elementId), "Close should remove the iframe from the DOM right away.");

			// Unloading and loading the closed WebView2 again must neither touch the removed iframe nor create a new one.
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			await UITestHelper.Load(webView);

			var root = VisualTreeHelper.GetChild(webView, 0) as ContentPresenter;
			Assert.IsNull(root?.Content, "A closed WebView2 should not present an iframe.");
			Assert.IsNull(webView.CoreWebView2, "Loading a closed WebView2 again should not create a CoreWebView2.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_Then_Collectable()
	{
		var (webViewReference, elementId) = await LoadNavigateAndUnloadWebView2(close: true);

		Assert.IsFalse(IsInDom(elementId), "Close should remove the iframe from the DOM.");
		await AssertCollected(webViewReference, "A closed WebView2 should be collectable once it left the tree.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_Before_Loaded_Then_Pending_EnsureCoreWebView2Async_Fails()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		// The WebView2 isn't loaded, so the operation waits for its native WebView.
		var ensureTask = webView.EnsureCoreWebView2Async().AsTask();
		Assert.IsFalse(ensureTask.IsCompleted, "EnsureCoreWebView2Async should wait for the WebView2 to load.");

		webView.Close();

		// Unlike WinUI, which doesn't wait for a template, the pending call fails as a call made after Close does.
		await TestServices.WindowHelper.WaitFor(() => ensureTask.IsCompleted, timeoutMS: 5000, message: "Close should end a pending EnsureCoreWebView2Async.");
		var exception = await Assert.ThrowsExactlyAsync<ObjectDisposedException>(async () => await ensureTask);
		Assert.AreEqual("Cannot create CoreWebView2 for Closed WebView2 element.", exception.Message, "The message should be WinUI's.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_With_Script_Pending_Then_ExecuteScriptAsync_Returns_Empty_String()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await NavigateToMarker(webView, "script");

			// The script runs asynchronously, so it's still pending when the WebView2 closes.
			var script = webView.ExecuteScriptAsync("document.body.dataset.marker").AsTask();
			webView.Close();

			// As in WinUI, which swallows the error of the closed browser and returns its default value.
			Assert.AreEqual("", await script, "A script still pending when the WebView2 closes should complete with an empty string.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_With_Navigation_Pending_Then_NavigationStarting_Is_Not_Raised()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };
		var navigationStartingCount = 0;

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);

			var coreWebView2 = webView.CoreWebView2;
			coreWebView2.NavigationStarting += (sender, args) => navigationStartingCount++;
			webView.NavigationStarting += (sender, args) => navigationStartingCount++;

			// NavigationStarting is raised from the dispatcher, so the navigation is still pending when the WebView2 closes.
			coreWebView2.Navigate("data:text/html,pending");
			webView.Close();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(0, navigationStartingCount, "A navigation requested before Close should be dropped.");
			Assert.IsFalse(IsInDom(elementId), "Close should remove the iframe from the DOM.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_From_NavigationStarting_Then_Navigation_Is_Dropped()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };
		var navigationStartingCount = 0;
		void OnNavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
		{
			navigationStartingCount++;
			sender.Close();
		}

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);
			webView.NavigationStarting += OnNavigationStarting;

			// The dropped load itself can't be observed: without the iframe it would only fail inside the dispatcher.
			webView.NavigateToString("<html><body data-marker='dropped'></body></html>");
			await TestServices.WindowHelper.WaitFor(
				() => navigationStartingCount > 0,
				timeoutMS: 5000,
				message: "NavigationStarting should be raised for the navigation.");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, navigationStartingCount, "NavigationStarting should be raised once.");
			Assert.IsNull(webView.CoreWebView2, "The NavigationStarting handler should have closed the WebView2.");
			Assert.IsFalse(IsInDom(elementId), "Close should remove the iframe from the DOM.");
		}
		finally
		{
			webView.NavigationStarting -= OnNavigationStarting;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Closed_During_Navigation_Completion_Then_CoreWebView2_Raises_No_More_Events(bool fromSourceChanged)
	{
		var webView = new WebView2 { Width = 200, Height = 200 };
		var closed = false;
		var eventsAfterClose = "";
		void Record(string name)
		{
			if (closed)
			{
				eventsAfterClose += name + " ";
			}
		}

		void CloseOnce(string name)
		{
			if (closed)
			{
				Record(name);
				return;
			}

			webView.Close();
			closed = true;
		}

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var coreWebView2 = webView.CoreWebView2;

			// A same-origin page without scripts, whose load changes Source.
			coreWebView2.SetVirtualHostNameToFolderMapping("UnoNativeAssets", "WebContent", CoreWebView2HostResourceAccessKind.Allow);

			coreWebView2.NavigationStarting += (sender, args) => Record(nameof(coreWebView2.NavigationStarting));
			coreWebView2.NavigationCompleted += (sender, args) => Record(nameof(coreWebView2.NavigationCompleted));
			coreWebView2.HistoryChanged += (sender, args) => Record(nameof(coreWebView2.HistoryChanged));
			coreWebView2.WebMessageReceived += (sender, args) => Record(nameof(coreWebView2.WebMessageReceived));
			coreWebView2.SourceChanged += (sender, args) =>
			{
				if (fromSourceChanged)
				{
					CloseOnce(nameof(coreWebView2.SourceChanged));
				}
				else
				{
					Record(nameof(coreWebView2.SourceChanged));
				}
			};
			coreWebView2.DocumentTitleChanged += (sender, args) =>
			{
				if (fromSourceChanged)
				{
					Record(nameof(coreWebView2.DocumentTitleChanged));
				}
				else
				{
					CloseOnce(nameof(coreWebView2.DocumentTitleChanged));
				}
			};

			coreWebView2.Navigate("http://UnoNativeAssets/css/site.css");
			await TestServices.WindowHelper.WaitFor(
				() => closed,
				timeoutMS: 10000,
				message: $"The {(fromSourceChanged ? "SourceChanged" : "DocumentTitleChanged")} handler should have closed the WebView2.");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsNull(webView.CoreWebView2, "The handler should have closed the WebView2.");
			Assert.AreEqual("", eventsAfterClose.Trim(), "As in WinUI, a closed CoreWebView2 should raise no more events.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Releasing_Browser_Fails_Then_WebView2_Is_Still_Closed()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);

			MakeBrowserReleaseFail(elementId);

			// As in WinUI, Close doesn't throw; the failure is logged.
			webView.Close();

			Assert.IsNull(webView.CoreWebView2, "The WebView2 should be closed even though releasing its browser failed.");
			Assert.IsFalse(IsInDom(elementId), "The iframe should be removed even though releasing its browser failed.");
			await Assert.ThrowsExactlyAsync<ObjectDisposedException>(async () => await webView.EnsureCoreWebView2Async());
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Releasing_Browser_Fails_On_Retemplate_Then_New_Template_Gets_A_Browser()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var replacedElementId = GetIframeElementId(webView);
			MakeBrowserReleaseFail(replacedElementId);

			await Retemplate(webView);

			// A failure while the template is applied doesn't reach Application.UnhandledException, so the iframe checks catch it.
			Assert.IsFalse(IsInDom(replacedElementId), "The iframe of the replaced template should still be removed.");
			Assert.AreNotEqual(replacedElementId, GetIframeElementId(webView), "The new template should present a new iframe.");
			await NavigateToMarker(webView, "retemplated");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_From_CoreWebView2Initialized_On_Load_Then_No_Iframe_Is_Presented()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };
		webView.CoreWebView2Initialized += (sender, args) => sender.Close();

		// Loaded handlers' exceptions are caught and reported here.
		Exception unhandledException = null;
		void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
		{
			unhandledException ??= args.Exception;
			args.Handled = true;
		}

		Microsoft.UI.Xaml.Application.Current.UnhandledException += OnUnhandledException;

		try
		{
			await UITestHelper.Load(webView);

			Assert.IsNull(unhandledException, $"Closing the WebView2 from CoreWebView2Initialized should not throw: {unhandledException}");
			Assert.IsNull(webView.CoreWebView2, "The CoreWebView2Initialized handler should have closed the WebView2.");

			var root = VisualTreeHelper.GetChild(webView, 0) as ContentPresenter;
			Assert.IsNull(root?.Content, "A closed WebView2 should not present an iframe.");
		}
		finally
		{
			Microsoft.UI.Xaml.Application.Current.UnhandledException -= OnUnhandledException;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Closed_From_CoreWebView2Initialized_After_Template_Then_EnsureCoreWebView2Async_Completes()
	{
		var border = new Border { Width = 200, Height = 200 };
		var webView = new WebView2 { Width = 200, Height = 200 };
		webView.CoreWebView2Initialized += (sender, args) => sender.Close();

		try
		{
			await UITestHelper.Load(border);

			// Lay the WebView2 out so it creates its iframe, then call before its Loaded raises CoreWebView2Initialized.
			// This relies on Uno raising Loaded after UpdateLayout returns rather than during it.
			border.Child = webView;
			webView.UpdateLayout();
			_ = GetIframeElementId(webView); // The template is applied now.

			var ensureTask = webView.EnsureCoreWebView2Async().AsTask();
			await TestServices.WindowHelper.WaitFor(
				() => ensureTask.IsCompleted,
				timeoutMS: 5000,
				message: "EnsureCoreWebView2Async should complete when a CoreWebView2Initialized handler closes the WebView2.");

			// As in WinUI, closing the WebView2 from CoreWebView2Initialized doesn't fail the call.
			await ensureTask;
			Assert.IsNull(webView.CoreWebView2, "The CoreWebView2Initialized handler should have closed the WebView2.");

			var root = VisualTreeHelper.GetChild(webView, 0) as ContentPresenter;
			Assert.IsNull(root?.Content, "A closed WebView2 should not present an iframe.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Retemplated_Then_Replaced_Iframe_Is_Removed()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await NavigateToMarker(webView, "replaced");
			var replacedElementId = GetIframeElementId(webView);

			await Retemplate(webView);

			Assert.AreNotEqual(replacedElementId, GetIframeElementId(webView), "The new template should present a new iframe.");
			Assert.IsFalse(IsInDom(replacedElementId), "The iframe of the replaced template should be removed.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Retemplated_Then_Navigation_Completes()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			await Retemplate(webView);

			await NavigateToStringAndWaitForLoad(webView, "<html><body data-marker='retemplated'></body></html>");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25736")]
	public async Task When_Shown_After_Collapsed_Load_Then_Navigation_Completes()
	{
		var webView = new WebView2 { Width = 200, Height = 200, Visibility = Microsoft.UI.Xaml.Visibility.Collapsed };

		try
		{
			// A collapsed element isn't measured, so the WebView2 is loaded before its template is applied.
			await UITestHelper.Load(webView, x => x.IsLoaded);
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(webView), "A collapsed WebView2 should not have applied its template yet.");

			webView.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
			await TestServices.WindowHelper.WaitForIdle();
			_ = GetIframeElementId(webView); // The template is applied now.

			await NavigateToStringAndWaitForLoad(webView, "<html><body data-marker='shown'></body></html>");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Unloaded_While_Referenced_Then_Native_Iframe_Is_Kept()
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await NavigateToMarker(webView, "kept");
			var elementId = GetIframeElementId(webView);

			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();

			for (var i = 0; i < 3; i++)
			{
				GC.Collect(2);
				GC.WaitForPendingFinalizers();
				await TestServices.WindowHelper.WaitForIdle();
			}

			// WinUI keeps the browser across unloads and only closes it when the WebView2 is closed or destroyed.
			Assert.AreEqual("kept", ReadMarker(elementId), "Unloading a WebView2 that is still referenced must keep its document.");

			await UITestHelper.Load(webView);

			Assert.AreEqual(elementId, GetIframeElementId(webView), "The reloaded WebView2 should present its original iframe.");
			Assert.AreEqual("kept", ReadMarker(elementId), "The reloaded WebView2 should still show the document it navigated to.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25735")]
	public async Task When_Navigated_To_Cross_Origin_Content_Then_Navigation_Completes()
	{
		// A data: URL gets an opaque origin, so the browser hides the iframe's location and document from the app.
		const string DataUrl = "data:text/html;base64,PHRpdGxlPkNyb3NzLW9yaWdpbjwvdGl0bGU+PHA+Q3Jvc3Mtb3JpZ2luPC9wPg==";

		var webView = new WebView2 { Width = 200, Height = 200 };
		CoreWebView2NavigationCompletedEventArgs completedArgs = null;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
		{
			if (sender.CoreWebView2.Source == DataUrl)
			{
				completedArgs = args;
			}
		}

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			webView.NavigationCompleted += OnNavigationCompleted;

			StartCapturingSecurityErrors();
			webView.CoreWebView2.Navigate(DataUrl);
			await TestServices.WindowHelper.WaitFor(
				() => completedArgs is not null,
				timeoutMS: 10000,
				message: "NavigationCompleted should be raised for the cross-origin document, with Source set to its URL.");

			Assert.IsTrue(completedArgs.IsSuccess);
			Assert.AreEqual(new Uri(DataUrl), webView.Source);
			Assert.AreEqual("", webView.CoreWebView2.DocumentTitle, "The title of a cross-origin document can't be read, so it should be empty.");
			Assert.AreEqual("", StopCapturingSecurityErrors(), "The browser should not report a SecurityError for the cross-origin load.");
		}
		finally
		{
			StopCapturingSecurityErrors();
			webView.NavigationCompleted -= OnNavigationCompleted;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25735")]
	public async Task When_Navigated_To_Sandboxed_Mapped_Content_Then_Navigation_Completes()
	{
		const string MappedUrl = "http://UnoNativeAssets/index.html";
		const string MappedPath = "/WebContent/index.html";

		var webView = new WebView2 { Width = 200, Height = 200 };
		string completedSource = null;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
		{
			if (sender.CoreWebView2.Source is { } source && source.EndsWith(MappedPath, StringComparison.Ordinal))
			{
				completedSource = source;
			}
		}

		async Task<string> NavigateToMappedContent(string elementId, string sandbox)
		{
			// The frame's sandbox applies to the documents it loads from then on.
			WasmSemanticDomHelper.InvokeBrowserJs(
				$"(function(){{document.getElementById('{elementId}').setAttribute('sandbox', '{sandbox}');return '';}})()");

			completedSource = null;
			webView.CoreWebView2.Navigate(MappedUrl);
			await TestServices.WindowHelper.WaitFor(
				() => completedSource is not null,
				timeoutMS: 10000,
				message: $"NavigationCompleted should be raised for the mapped content (sandbox='{sandbox}'), with Source set to its URL.");

			return completedSource;
		}

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			webView.CoreWebView2.SetVirtualHostNameToFolderMapping("UnoNativeAssets", "WebContent", CoreWebView2HostResourceAccessKind.Allow);
			webView.NavigationCompleted += OnNavigationCompleted;
			var elementId = GetIframeElementId(webView);
			StartCapturingSecurityErrors();

			// Keeping the origin leaves the document readable (its scripts are off, which this test doesn't need).
			var readableSource = await NavigateToMappedContent(elementId, "allow-same-origin");

			if (WasmSemanticDomHelper.InvokeBrowserJs("(function(){return globalThis.crossOriginIsolated ? '1' : '0';})()") == "1")
			{
				// Chromium then delivers the frame's load event only intermittently once a loaded frame is sandboxed to an
				// opaque origin, which also holds for a plain page: the readable half above is what this lane can verify.
				Assert.Inconclusive("The sandboxed opaque-origin load is not observable in a cross-origin isolated page.");
			}

			// Without allow-same-origin the document gets an opaque origin, as with a Content-Security-Policy: sandbox header,
			// so the browser hides its location and the URL known from the navigation has to be reported.
			var hiddenSource = await NavigateToMappedContent(elementId, "");

			Assert.AreEqual(readableSource, hiddenSource, "A hidden document should be reported with the same URL as a readable one.");
			Assert.AreEqual(new Uri(readableSource), webView.Source);
			Assert.AreEqual("", StopCapturingSecurityErrors(), "The browser should not report a SecurityError for the sandboxed load.");
		}
		finally
		{
			StopCapturingSecurityErrors();
			webView.NavigationCompleted -= OnNavigationCompleted;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25735")]
	public async Task When_Showing_String_Then_Source_Is_Blank()
	{
		const string EarlierUrl = "data:text/html,earlier";

		var webView = new WebView2 { Width = 200, Height = 200 };
		string lastSource = null;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args) => lastSource = sender.CoreWebView2.Source;

		// Waits for the NavigationCompleted of the navigation that NavigateToString starts, skipping the early one (#25806).
		async Task<string> ShowString(string html)
		{
			ulong? startedId = null;
			string loadedSource = null;
			void OnStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args) => startedId = args.NavigationId;
			void OnCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
			{
				if (args.NavigationId == startedId)
				{
					loadedSource = sender.CoreWebView2.Source;
				}
			}

			webView.NavigationStarting += OnStarting;
			webView.NavigationCompleted += OnCompleted;
			try
			{
				webView.NavigateToString(html);
				await TestServices.WindowHelper.WaitFor(
					() => loadedSource is not null,
					timeoutMS: 10000,
					message: "NavigationCompleted should be raised when the frame loads the string.");

				return loadedSource;
			}
			finally
			{
				webView.NavigationStarting -= OnStarting;
				webView.NavigationCompleted -= OnCompleted;
			}
		}

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);

			// As in WinUI, a string is reported as about:blank, not as the iframe's about:srcdoc.
			Assert.AreEqual("about:blank", await ShowString("<p>Readable</p>"), "A string should be reported as about:blank.");

			// Without allow-same-origin, the frame's documents get an opaque origin, so the browser hides their location.
			WasmSemanticDomHelper.InvokeBrowserJs(
				$"(function(){{document.getElementById('{elementId}').setAttribute('sandbox', '');return '';}})()");

			webView.NavigationCompleted += OnNavigationCompleted;
			webView.CoreWebView2.Navigate(EarlierUrl);
			await TestServices.WindowHelper.WaitFor(
				() => lastSource == EarlierUrl,
				timeoutMS: 10000,
				message: "NavigationCompleted should be raised for the earlier document, with Source set to its URL.");

			Assert.AreEqual(
				"about:blank",
				await ShowString("<p>Hidden</p>"),
				"A string shown in a sandboxed frame should be reported as about:blank, not with the earlier URL.");
		}
		finally
		{
			webView.NavigationCompleted -= OnNavigationCompleted;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25735")]
	public async Task When_Url_Read_Before_Cross_Origin_Content_Arrives_Then_Its_Url_Is_Reported()
	{
		const string DataUrl = "data:text/html,arriving";

		var webView = new WebView2 { Width = 200, Height = 200 };
		string loadedSource = null;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args) => loadedSource ??= sender.CoreWebView2.Source;

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);
			webView.NavigationCompleted += OnNavigationCompleted;

			// Start a navigation to a cross-origin document and, in the same task, read the frame's URL as Loaded does when the
			// WebView2 is added to the tree again before that document arrives.
			WasmSemanticDomHelper.InvokeBrowserJs(
				$"(function(){{var w=Microsoft.UI.Xaml.Controls.WebView;w.navigate('{elementId}','{DataUrl}');w.getCurrentUrl('{elementId}');return '';}})()");

			await TestServices.WindowHelper.WaitFor(
				() => loadedSource is not null,
				timeoutMS: 10000,
				message: "NavigationCompleted should be raised when the cross-origin document loads.");

			Assert.AreEqual(DataUrl, loadedSource, "The cross-origin document should be reported with its own URL, not the previous page's.");
		}
		finally
		{
			webView.NavigationCompleted -= OnNavigationCompleted;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25735")]
	public async Task When_Loaded_Again_Then_Source_Is_Kept()
	{
		// A cross-origin document, whose location the browser hides.
		const string DataUrl = "data:text/html,kept";

		var webView = new WebView2 { Width = 200, Height = 200 };
		var documentLoaded = false;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
			=> documentLoaded |= sender.CoreWebView2.Source == DataUrl;

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			webView.NavigationCompleted += OnNavigationCompleted;

			webView.CoreWebView2.Navigate(DataUrl);
			await TestServices.WindowHelper.WaitFor(
				() => documentLoaded,
				timeoutMS: 10000,
				message: "NavigationCompleted should be raised for the document, with Source set to its URL.");

			// Unloading and loading the WebView2 again keeps its frame and the document it shows.
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			await UITestHelper.Load(webView);

			Assert.AreEqual(new Uri(DataUrl), webView.Source, "Loading the WebView2 again should keep the Source of the document it shows.");
		}
		finally
		{
			webView.NavigationCompleted -= OnNavigationCompleted;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<(WeakReference, string)> LoadNavigateAndUnloadWebView2(bool close = false)
	{
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);

			// A navigated WebView2 registers load and message listeners, which must not keep it alive.
			await NavigateToMarker(webView, "collected");
			var elementId = GetIframeElementId(webView);

			if (close)
			{
				webView.Close();
			}

			return (new WeakReference(webView), elementId);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<(nint Hwnd, WeakReference Controller)> LoadAndUnloadWin32WebView2()
	{
		// A cold browser start on CI has taken 20-55s.
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));
		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async().AsTask().WaitAsync(deadline.Token);

			var root = (ContentPresenter)VisualTreeHelper.GetChild(webView, 0);
			var nativeWebView = GetPrivateField(webView.CoreWebView2, "_nativeWebView");
			return (((Win32NativeWindow)root.Content).Hwnd, new WeakReference(GetPrivateField(nativeWebView, "_controller")));
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	private static object GetPrivateField(object instance, string name)
	{
		var value = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance);
		Assert.IsNotNull(value, $"{instance.GetType().Name}.{name} should be set.");
		return value;
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsWindow(nint hwnd);

	private static async Task AssertCollected(WeakReference reference, string message)
	{
		if (await TestHelper.TryWaitUntilCollected(reference))
		{
			return;
		}

		// The Mono interpreter scans stack slots conservatively without zeroing a frame's temporaries (see Given_BindingStaleHandlers).
		// With threads, the test resumes from both the event loop and the deputy thread's sync context, so a stale slot can land on it.
		if (WebAssemblyThreadingHelper.IsThreadingEnabled)
		{
			Assert.Inconclusive($"{message} A stale stack slot of the threaded runtime may still reference it.");
		}

		Assert.Fail(message);
	}

	private static async Task NavigateToMarker(WebView2 webView, string marker)
	{
		var navigated = false;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args) => navigated = true;

		webView.NavigationCompleted += OnNavigationCompleted;
		try
		{
			webView.NavigateToString($"<html><body data-marker='{marker}'></body></html>");
			await TestServices.WindowHelper.WaitFor(() => navigated, timeoutMS: 10000, message: "The WebView2 should complete its NavigateToString.");
		}
		finally
		{
			webView.NavigationCompleted -= OnNavigationCompleted;
		}

		// On WebAssembly, NavigationCompleted is raised before the queued navigation loads the document.
		var elementId = GetIframeElementId(webView);
		await TestServices.WindowHelper.WaitFor(() => ReadMarker(elementId) == marker, timeoutMS: 10000, message: "The iframe should load the marker.");
	}

	private static async Task Retemplate(WebView2 webView)
	{
		webView.Template = (ControlTemplate)XamlReader.Load(
			"""
			<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentPresenter x:Name="WebViewTemplateRoot" />
			</ControlTemplate>
			""");
		await TestServices.WindowHelper.WaitForIdle();
	}

	// Makes the first step of releasing the browser, removing the iframe's listeners, fail.
	private static void MakeBrowserReleaseFail(string elementId)
		=> WasmSemanticDomHelper.InvokeBrowserJs(
			$"(function(){{document.getElementById('{elementId}').removeEventListener=function(){{throw new Error('Simulated failure');}};return '';}})()");

	// Waits for the NavigationCompleted of the navigation that NavigateToString starts, skipping the early one (#25806).
	private static async Task<string> NavigateToStringAndWaitForLoad(WebView2 webView, string html)
	{
		ulong? startedId = null;
		string loadedSource = null;
		var loaded = false;
		void OnNavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args) => startedId = args.NavigationId;
		void OnNavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
		{
			if (args.NavigationId == startedId)
			{
				(loaded, loadedSource) = (true, sender.CoreWebView2.Source);
			}
		}

		webView.NavigationStarting += OnNavigationStarting;
		webView.NavigationCompleted += OnNavigationCompleted;
		try
		{
			webView.NavigateToString(html);
			await TestServices.WindowHelper.WaitFor(
				() => loaded,
				timeoutMS: 10000,
				message: "NavigationCompleted should be raised when the frame loads the string.");

			return loadedSource;
		}
		finally
		{
			webView.NavigationStarting -= OnNavigationStarting;
			webView.NavigationCompleted -= OnNavigationCompleted;
		}
	}

	private static string GetIframeElementId(WebView2 webView)
	{
		var root = VisualTreeHelper.GetChild(webView, 0) as ContentPresenter;
		Assert.AreEqual("WebViewTemplateRoot", root?.Name, "The WebView2 template root should be its ContentPresenter.");

		var element = root.Content as BrowserHtmlElement;
		Assert.IsNotNull(element, "The WebView2 template root should present its iframe as a BrowserHtmlElement.");

		return element.ElementId;
	}

	private static void StartCapturingSecurityErrors()
		=> WasmSemanticDomHelper.InvokeBrowserJs(
			"(function(){var errors=window.__unoTestErrors=[];window.__unoTestOnError=function(e){" +
			"if((e.error&&e.error.name==='SecurityError')||String(e.message).indexOf('SecurityError')>=0){errors.push(String(e.message));}};" +
			"window.addEventListener('error',window.__unoTestOnError);return '';})()");

	private static string StopCapturingSecurityErrors()
		=> WasmSemanticDomHelper.InvokeBrowserJs(
			"(function(){var handler=window.__unoTestOnError;if(!handler){return '';}window.removeEventListener('error',handler);" +
			"var errors=window.__unoTestErrors.join('\\n');delete window.__unoTestOnError;delete window.__unoTestErrors;return errors;})()");

	private static bool IsInDom(string elementId)
		=> WasmSemanticDomHelper.InvokeBrowserJs($"(function(){{return document.getElementById('{elementId}') ? '1' : '0';}})()") == "1";

	private static string ReadMarker(string elementId)
		=> WasmSemanticDomHelper.InvokeBrowserJs(
			$"(function(){{var body = document.getElementById('{elementId}')?.contentDocument?.body; return body ? (body.dataset.marker || '') : '';}})()");

	// Shows a document with an opaque origin, so cross-origin to the app, and returns its frame's attributes and the features
	// the document reports it may use. Only Chromium tells the latter, so it's null in other browsers.
	private static async Task<(string Allow, bool HasAllowFullscreen, string AllowedFeatures)> ShowCrossOriginContent()
	{
		const string Probe = """
			<script>
			var policy = document.featurePolicy;
			var features = ['autoplay', 'fullscreen', 'encrypted-media', 'picture-in-picture', 'clipboard-write', 'clipboard-read',
				'publickey-credentials-get', 'publickey-credentials-create', 'camera', 'microphone', 'geolocation'];
			var allowed = policy ? features.filter(f => policy.allowsFeature(f)).join(' ') : '?';
			parent.postMessage({ unoAllowedFeatures: allowed }, '*');
			</script>
			""";

		var webView = new WebView2 { Width = 200, Height = 200 };

		try
		{
			await UITestHelper.Load(webView);
			await webView.EnsureCoreWebView2Async();
			var elementId = GetIframeElementId(webView);

			WasmSemanticDomHelper.InvokeBrowserJs($$"""
				(function () {
					window.__unoAllowedFeatures = null;
					window.__unoAllowedFeaturesListener = function (e) {
						if (e.source === document.getElementById('{{elementId}}').contentWindow && e.data && e.data.unoAllowedFeatures !== undefined) {
							window.__unoAllowedFeatures = e.data.unoAllowedFeatures;
						}
					};
					window.addEventListener('message', window.__unoAllowedFeaturesListener);
					return '';
				})()
				""");

			webView.CoreWebView2.Navigate("data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Probe)));

			static string ReadReport()
				=> WasmSemanticDomHelper.InvokeBrowserJs("(function(){var f=window.__unoAllowedFeatures;return f===null?'':'allowed:'+f;})()");

			await TestServices.WindowHelper.WaitFor(
				() => ReadReport().Length > 0,
				timeoutMS: 10000,
				message: "The cross-origin document should report the features it may use.");

			var allowedFeatures = ReadReport()["allowed:".Length..];
			var allow = WasmSemanticDomHelper.InvokeBrowserJs($"(function(){{return document.getElementById('{elementId}').getAttribute('allow') ?? '';}})()");
			var hasAllowFullscreen = WasmSemanticDomHelper.InvokeBrowserJs(
				$"(function(){{return document.getElementById('{elementId}').hasAttribute('allowfullscreen') ? '1' : '0';}})()") == "1";

			return (allow, hasAllowFullscreen, allowedFeatures == "?" ? null : allowedFeatures);
		}
		finally
		{
			WasmSemanticDomHelper.InvokeBrowserJs("""
				(function () {
					window.removeEventListener('message', window.__unoAllowedFeaturesListener);
					delete window.__unoAllowedFeaturesListener;
					delete window.__unoAllowedFeatures;
					return '';
				})()
				""");
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private static void RestorePermissionsPolicy(string[] directives)
	{
		var policy = FeatureConfiguration.WebView2.PermissionsPolicy;
		policy.Clear();
		foreach (var directive in directives)
		{
			policy.Add(directive);
		}
	}
}
#endif
