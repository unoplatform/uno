#if __SKIA__ && HAS_UNO
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RemoteControl.Messaging.IdeChannel;
using Microsoft.UI;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using Uno.UI.NativeElementHosting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_BrowserHtmlElement
{
	[TestMethod]
	public async Task Given_SetAttribute()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		var owner = new ContentControl() { Width = 100, Height = 100 };
		var root = new Border()
		{
			Child = owner,
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Colors.Red),
			Padding = new Microsoft.UI.Xaml.Thickness(10)
		};
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		owner.Content = SUT;

		WindowHelper.WindowContent = root;

		SUT.SetHtmlAttribute("myProperty", "myValue");
		Assert.AreEqual("myValue", SUT.GetHtmlAttribute("myProperty"));

		await WindowHelper.WaitForLoaded(owner);

		Assert.AreEqual("myValue", SUT.ExecuteJavascript($"return element.getAttribute(\"myproperty\")"));

		SUT.ClearHtmlAttribute("myproperty");

		await Task.Delay(100);

		Assert.AreEqual("", SUT.ExecuteJavascript($"return element.getAttribute(\"myproperty\")"));
	}

	[TestMethod]
	public async Task Given_SetHtmlContent()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		var owner = new ContentControl() { Width = 100, Height = 100 };
		var root = new Border()
		{
			Child = owner,
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Colors.Red),
			Padding = new Microsoft.UI.Xaml.Thickness(10)
		};
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		owner.Content = SUT;

		WindowHelper.WindowContent = root;

		SUT.SetHtmlContent("My Inner Content");

		await WindowHelper.WaitForLoaded(owner);

		Assert.AreEqual("My Inner Content", SUT.ExecuteJavascript($"return element.innerHTML"));
	}

	[TestMethod]
	public async Task Given_SetStyle()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		var owner = new ContentControl() { Width = 100, Height = 100 };
		var root = new Border()
		{
			Child = owner,
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Colors.Red),
			Padding = new Microsoft.UI.Xaml.Thickness(10)
		};
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		owner.Content = SUT;

		WindowHelper.WindowContent = root;

		SUT.SetCssStyle("pointer-events", "all");

		await WindowHelper.WaitForLoaded(owner);

		Assert.AreEqual("all", SUT.ExecuteJavascript($"return element.style.pointerEvents"));

		SUT.ClearCssStyle("pointer-events");

		Assert.AreEqual("", SUT.ExecuteJavascript($"return element.style.pointerEvents"));
	}

	[TestMethod]
	public async Task Given_SetStyles()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		var owner = new ContentControl() { Width = 100, Height = 100 };
		var root = new Border()
		{
			Child = owner,
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Colors.Red),
			Padding = new Microsoft.UI.Xaml.Thickness(10)
		};
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		owner.Content = SUT;

		WindowHelper.WindowContent = root;

		SUT.SetCssStyle(
			("pointer-events", "all"),
			("border-style", "none")
		);

		await WindowHelper.WaitForLoaded(owner);

		Assert.AreEqual("all", SUT.ExecuteJavascript($"return element.style.pointerEvents"));
		Assert.AreEqual("none", SUT.ExecuteJavascript($"return element.style.borderStyle"));
	}

#if __SKIA__
	[TestMethod]
	public async Task When_New_Host_Attaches_Before_Old_Host_Detaches()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		// When an element is recycled, the new host can attach before the old one detaches. The old
		// host's detach must then leave the element alone: hiding it would blank the new host.
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		var oldHost = new ContentControl { Width = 100, Height = 100, Content = SUT };
		var newHost = new ContentControl { Width = 100, Height = 100, Content = "placeholder" };
		var root = new StackPanel();
		root.Children.Add(oldHost);
		root.Children.Add(newHost);

		try
		{
			WindowHelper.WindowContent = root;
			await WindowHelper.WaitForLoaded(oldHost);
			await WindowHelper.WaitForLoaded(newHost);
			Assert.AreEqual("false", SUT.ExecuteJavascript("return element.hidden.toString()"));

			newHost.Content = SUT;
			await WindowHelper.WaitForIdle();
			oldHost.Content = null;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(
				"false",
				SUT.ExecuteJavascript("return element.hidden.toString()"),
				"The old host's detach must not hide an element the new host already attached.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

	[TestMethod]
	public async Task Given_HtmlEvent()
	{
		if (!OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test is only supported on the browser.");
		}

		var owner = new ContentControl() { Width = 100, Height = 100 };
		var root = new Border()
		{
			Child = owner,
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Colors.Red),
			Padding = new Microsoft.UI.Xaml.Thickness(10)
		};

		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		owner.Content = SUT;

		WindowHelper.WindowContent = root;

		JSObject result = null;

		void MyHandler(object s, JSObject e)
		{
			result = e;
		}

		SUT.RegisterHtmlEventHandler("simpleEvent", MyHandler);

		await WindowHelper.WaitForLoaded(owner);

		SUT.ExecuteJavascript($"element.dispatchEvent(new CustomEvent(\"simpleEvent\", {{ detail: 42 }}));");

		await Task.Delay(100);

		Assert.IsNotNull(result);
		Assert.AreEqual(42, result.GetPropertyAsInt32("detail"));

		result = null;

		// Validate unregistration to the event
		SUT.UnregisterHtmlEventHandler("simpleEvent", MyHandler);

		SUT.ExecuteJavascript($"element.dispatchEvent(new CustomEvent(\"simpleEvent\", {{ detail: 42 }}));");

		await Task.Delay(100);

		Assert.IsNull(result);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24304")]
	[DataRow("WheelEvent.DOM_DELTA_LINE", "globalThis.Uno.UI.Runtime.BrowserPointerInputSource.wheelLineSize", DisplayName = "Line")]
	[DataRow("WheelEvent.DOM_DELTA_PAGE", "document.documentElement.clientHeight", DisplayName = "Page")]
	public async Task When_Negotiated_Wheel_Is_Not_In_Pixels_Then_Delta_Is_Converted(string deltaMode, string expectedPixels)
	{
		var owner = new ContentControl() { Width = 200, Height = 200 };
		var SUT = BrowserHtmlElement.CreateHtmlElement("div");
		SUT.InputPolicy = BrowserHtmlElementInputPolicy.Negotiated;
		SUT.SetHtmlContent("<div id='scroller' style='height: 150px; overflow-y: auto;'><div style='height: 20000px;'></div></div>");
		owner.Content = SUT;

		try
		{
			WindowHelper.WindowContent = owner;
			await WindowHelper.WaitForLoaded(owner);

			// Firefox reports wheel notches in lines.
			var result = SUT.ExecuteJavascript(
				"const scroller = element.querySelector('#scroller');" +
				"const rect = scroller.getBoundingClientRect();" +
				"scroller.dispatchEvent(new WheelEvent('wheel', { bubbles: true, cancelable: true, clientX: rect.left + 10, clientY: rect.top + 10, deltaY: 1, deltaMode: " + deltaMode + " }));" +
				"return scroller.scrollTop + ';' + " + expectedPixels + ";");

			var values = Array.ConvertAll(result.Split(';'), value => double.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
			Assert.IsTrue(values[1] > 1, $"Unexpected conversion factor {values[1]}.");
			Assert.AreEqual(values[1], values[0], 1, "The native element must scroll by the converted delta.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}

#endif
