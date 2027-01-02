#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_BrowserRenderer
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26040")]
	public async Task When_Resize_Undone_Within_A_Frame_Then_Canvas_Repainted()
	{
		const string Red = "255,0,0,255";

		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		try
		{
			await UITestHelper.Load(border);
			await TestServices.WindowHelper.WaitFor(() => ReadCanvasPixel(border) == Red, message: "The element was never drawn.");

			// Both assignments clear the canvas, yet the next frame finds it at its original size.
			InvokeBrowserJs("""
				(() => {
					const root = document.documentElement;
					const height = root.getBoundingClientRect().height;
					root.style.height = (height + 10) + 'px';
					window.dispatchEvent(new Event('resize'));
					root.style.height = '';
					window.dispatchEvent(new Event('resize'));
					return '';
				})()
				""");

			await TestServices.WindowHelper.WaitFor(() => ReadCanvasPixel(border) == Red, message: "The cleared canvas was not repainted.");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private static string ReadCanvasPixel(FrameworkElement element)
	{
		var scale = element.XamlRoot!.RasterizationScale;
		var center = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

		return InvokeBrowserJs($$"""
			(() => {
				const probe = document.createElement('canvas');
				probe.width = probe.height = 1;
				const context = probe.getContext('2d');
				context.drawImage(document.getElementById('uno-canvas'), {{(int)(center.X * scale)}}, {{(int)(center.Y * scale)}}, 1, 1, 0, 0, 1, 1);
				return Array.from(context.getImageData(0, 0, 1, 1).data).join(',');
			})()
			""");
	}

	private static string InvokeBrowserJs(string javascript)
	{
#if HAS_UNO
		return Windows_UI_Xaml_Automation.WasmSemanticDomHelper.InvokeBrowserJs(javascript);
#else
		throw new NotSupportedException("JavaScript is only available in the browser.");
#endif
	}
}
