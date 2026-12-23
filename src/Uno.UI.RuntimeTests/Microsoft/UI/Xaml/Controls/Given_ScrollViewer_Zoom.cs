using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Microsoft.UI;
using Windows.UI;
#if HAS_UNO
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ScrollViewer_Zoom
{
	[TestMethod]
	public async Task When_ChangeView_With_ZoomFactor()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Blue)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Initial zoom should be 1.0
		Assert.AreEqual(1.0f, sut.ZoomFactor, 0.01f, "Initial zoom factor should be 1.0");

		// Change to zoom factor 2.0
		var result = sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		// WinUI applies the zoom asynchronously, so WaitForIdle alone can observe the old factor.
		await WaitForZoomFactor(sut, 2.0f);

		Assert.IsTrue(result, "ChangeView should return true");
		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "Zoom factor should be 2.0 after ChangeView");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24988")]
	public async Task When_ZoomMode_Disabled_ChangeView_Still_Zooms()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Green)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Disabled,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// ZoomMode only blocks user zoom; programmatic ChangeView still applies the zoom factor.
		// WinUI applies the zoom asynchronously, so WaitForIdle alone can return before ZoomFactor changes.
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await WaitForZoomFactor(sut, 2.0f);

		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "ChangeView should zoom even when ZoomMode is Disabled");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24988")]
	public async Task When_ZoomMode_Disabled_ChangeView_Offset_Uses_Target_Zoom()
	{
		// 500x500 content in a 200x200 viewport: scrollable is 300 at zoom 1.0 and 800 at zoom 2.0, so an offset
		// of 600 is only reachable at the target zoom. WinUI validates the offset against the target zoom whatever
		// the ZoomMode.
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Green)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Disabled,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		sut.ChangeView(null, 600, 2.0f, disableAnimation: true);
		await WaitForZoomFactor(sut, 2.0f);
		await TestServices.WindowHelper.WaitFor(() => Math.Abs(sut.VerticalOffset - 600) < 1, timeoutMS: 2000, message: "VerticalOffset did not reach 600");

		// Another layout pass must not pull the offset back to the range at zoom 1.0 (300).
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "ChangeView should zoom even when ZoomMode is Disabled");
		Assert.AreEqual(600, sut.VerticalOffset, 1, "VerticalOffset should be validated against the target zoom, not zoom 1.0");
	}

	[TestMethod]
	public async Task When_Zoom_Respects_MinZoomFactor()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Red)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Try to zoom below minimum
		sut.ChangeView(null, null, 0.1f, disableAnimation: true);
		// WinUI applies the zoom asynchronously, so WaitForIdle alone can observe the old factor.
		await WaitForZoomFactor(sut, 0.5f);

		// Zoom should be clamped to minimum
		Assert.AreEqual(0.5f, sut.ZoomFactor, 0.01f, "Zoom factor should be clamped to MinZoomFactor");
	}

	[TestMethod]
	public async Task When_Zoom_Respects_MaxZoomFactor()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Yellow)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Try to zoom above maximum
		sut.ChangeView(null, null, 10.0f, disableAnimation: true);
		// WinUI applies the zoom asynchronously, so WaitForIdle alone can observe the old factor.
		await WaitForZoomFactor(sut, 4.0f);

		// Zoom should be clamped to maximum
		Assert.AreEqual(4.0f, sut.ZoomFactor, 0.01f, "Zoom factor should be clamped to MaxZoomFactor");
	}

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Zoom_ScrollableExtent_Increases()
	{
		var content = new Border
		{
			Width = 300,
			Height = 300,
			Background = new SolidColorBrush(Colors.Purple)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		var initialScrollableWidth = sut.ScrollableWidth;
		var initialScrollableHeight = sut.ScrollableHeight;

		// Zoom to 2x
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		// Scrollable extent should increase with zoom
		// At 2x zoom, a 300px content in a 200px viewport should have more scrollable area
		Assert.IsTrue(sut.ScrollableWidth > initialScrollableWidth,
			$"ScrollableWidth should increase after zoom. Was {initialScrollableWidth}, now {sut.ScrollableWidth}");
		Assert.IsTrue(sut.ScrollableHeight > initialScrollableHeight,
			$"ScrollableHeight should increase after zoom. Was {initialScrollableHeight}, now {sut.ScrollableHeight}");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24988")]
	public async Task When_ZoomMode_Changed_At_Runtime()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Orange)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Zoom to 2x while enabled
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await WaitForZoomFactor(sut, 2.0f);
		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "Zoom should be 2.0 when enabled");

		// Disabling ZoomMode only blocks user zoom; the current zoom is kept
		sut.ZoomMode = ZoomMode.Disabled;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "Zoom should stay 2.0 when ZoomMode becomes Disabled");
	}

#if HAS_UNO
	// With ZoomMode Disabled, Min/MaxZoomFactor are no longer pinned to 1, so the ZoomMode checks in the
	// Ctrl+wheel and Ctrl+Plus handlers are what keep the user from zooming. The Enabled rows show that the
	// injected input does zoom, so the Disabled rows cannot pass just because the input was lost.
	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24988")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow(ZoomMode.Enabled)]
	[DataRow(ZoomMode.Disabled)]
	public async Task When_Ctrl_Wheel_Zooms_Only_When_ZoomMode_Enabled(ZoomMode zoomMode)
	{
		var sut = await CreateLoadedZoomableScrollViewer(zoomMode);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(sut.GetAbsoluteBounds().GetCenter());
		mouse.Wheel(120, VirtualKeyModifiers.Control);

		await AssertUserZoom(sut, zoomMode, "Ctrl+wheel");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24988")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow(ZoomMode.Enabled)]
	[DataRow(ZoomMode.Disabled)]
	public async Task When_Ctrl_Plus_Zooms_Only_When_ZoomMode_Enabled(ZoomMode zoomMode)
	{
		var sut = await CreateLoadedZoomableScrollViewer(zoomMode);

		await TestServices.KeyboardHelper.PressKeySequence("$d$_ctrl#$d$_+#$u$_+#$u$_ctrl", sut);

		await AssertUserZoom(sut, zoomMode, "Ctrl+Plus");
	}

	private static async Task<ScrollViewer> CreateLoadedZoomableScrollViewer(ZoomMode zoomMode)
	{
		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = zoomMode,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = new Border
			{
				Width = 500,
				Height = 500,
				Background = new SolidColorBrush(Colors.Teal)
			}
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(1.0f, sut.ZoomFactor, 0.001f, "Initial zoom factor should be 1.0");

		return sut;
	}

	private static async Task AssertUserZoom(ScrollViewer sut, ZoomMode zoomMode, string input)
	{
		if (zoomMode == ZoomMode.Enabled)
		{
			await TestServices.WindowHelper.WaitFor(
				() => sut.ZoomFactor > 1.05f,
				timeoutMS: 2000,
				message: $"{input} should zoom in when ZoomMode is Enabled");
		}
		else
		{
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			Assert.AreEqual(1.0f, sut.ZoomFactor, 0.001f, $"{input} should not zoom when ZoomMode is Disabled");
		}
	}
#endif

	private static async Task WaitForZoomFactor(ScrollViewer sut, float expected)
		=> await TestServices.WindowHelper.WaitFor(
			() => Math.Abs(sut.ZoomFactor - expected) < 0.01f,
			timeoutMS: 2000,
			message: $"ZoomFactor did not reach {expected}");

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ChangeView_With_Scroll_And_Zoom()
	{
		var content = new Border
		{
			Width = 1000,
			Height = 1000,
			Background = new SolidColorBrush(Colors.Cyan)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Change view with both scroll and zoom
		sut.ChangeView(100, 150, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(100, sut.HorizontalOffset, 1, "HorizontalOffset should be 100");
		Assert.AreEqual(150, sut.VerticalOffset, 1, "VerticalOffset should be 150");
		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "ZoomFactor should be 2.0");
	}

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ChangeView_Offset_Only_Reachable_At_Target_Zoom()
	{
		// 1000x1000 content in a 200x200 viewport: scrollable is 800 at zoom 1.0 and 1800 at zoom 2.0.
		// An offset of 1500 is only reachable at the target zoom, so it must be clamped against the
		// target zoom factor rather than the current one.
		var content = new Border
		{
			Width = 1000,
			Height = 1000,
			Background = new SolidColorBrush(Colors.Teal)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		var result = sut.ChangeView(1500, 1500, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(result, "ChangeView should succeed, the offset is valid at the target zoom factor");
		Assert.AreEqual(2.0f, sut.ZoomFactor, 0.01f, "ZoomFactor should be 2.0");
		Assert.AreEqual(1500, sut.HorizontalOffset, 5, "HorizontalOffset should not be clamped against the previous zoom factor");
		Assert.AreEqual(1500, sut.VerticalOffset, 5, "VerticalOffset should not be clamped against the previous zoom factor");
	}

	[TestMethod]
	public async Task When_Zoom_Visual_Scale_Applied()
	{
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Magenta)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// Zoom to 2x
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

#if HAS_UNO
		// Verify the visual scale was applied to the content
		var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(content);
		Assert.AreEqual(2.0f, visual.Scale.X, 0.01f, "Visual Scale.X should be 2.0");
		Assert.AreEqual(2.0f, visual.Scale.Y, 0.01f, "Visual Scale.Y should be 2.0");
#endif
	}

	[TestMethod]
	public async Task When_ZoomedOut_ScrollableExtent_Is_Zero()
	{
		// Content is 400x400, viewport is 400x400
		// At zoom 0.5, scaled content is 200x200 which is smaller than viewport
		// So ScrollableWidth/Height should be 0
		var content = new Border
		{
			Width = 400,
			Height = 400,
			Background = new SolidColorBrush(Colors.Blue)
		};

		var sut = new ScrollViewer
		{
			Width = 400,
			Height = 400,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.25f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// At zoom 1.0, content exactly fills viewport, so scrollable should be 0
		Assert.AreEqual(0, sut.ScrollableWidth, 1, "ScrollableWidth should be 0 at zoom 1.0 when content equals viewport");
		Assert.AreEqual(0, sut.ScrollableHeight, 1, "ScrollableHeight should be 0 at zoom 1.0 when content equals viewport");

		// Zoom out to 0.5 - scaled content is now 200x200, smaller than 400x400 viewport
		sut.ChangeView(null, null, 0.5f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, sut.ScrollableWidth, 1, "ScrollableWidth should be 0 when zoomed out content is smaller than viewport");
		Assert.AreEqual(0, sut.ScrollableHeight, 1, "ScrollableHeight should be 0 when zoomed out content is smaller than viewport");
	}

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ZoomedIn_ScrollableExtent_Scales_With_Zoom()
	{
		// Content is 400x400, viewport is 200x200
		// At zoom 1.0: scrollable = 400 - 200 = 200
		// At zoom 2.0: scrollable = 800 - 200 = 600
		var content = new Border
		{
			Width = 400,
			Height = 400,
			Background = new SolidColorBrush(Colors.Green)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// At zoom 1.0: scrollable = 400 - 200 = 200
		Assert.AreEqual(200, sut.ScrollableWidth, 5, "ScrollableWidth should be ~200 at zoom 1.0");
		Assert.AreEqual(200, sut.ScrollableHeight, 5, "ScrollableHeight should be ~200 at zoom 1.0");

		// Zoom to 2.0: scrollable = 800 - 200 = 600
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(600, sut.ScrollableWidth, 5, "ScrollableWidth should be ~600 at zoom 2.0");
		Assert.AreEqual(600, sut.ScrollableHeight, 5, "ScrollableHeight should be ~600 at zoom 2.0");
	}

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ZoomedOut_ScrollOffset_Is_Clamped()
	{
		// Start with scrollable content, scroll to an offset, then zoom out
		// The offset should be clamped when content becomes smaller than viewport
		var content = new Border
		{
			Width = 600,
			Height = 600,
			Background = new SolidColorBrush(Colors.Red)
		};

		var sut = new ScrollViewer
		{
			Width = 400,
			Height = 400,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.25f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// At zoom 1.0, content is 600x600 in 400x400 viewport, scrollable = 200
		// Scroll to offset 100
		sut.ChangeView(100, 100, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(100, sut.HorizontalOffset, 5, "HorizontalOffset should be ~100");
		Assert.AreEqual(100, sut.VerticalOffset, 5, "VerticalOffset should be ~100");

		// Zoom out to 0.5 - scaled content is 300x300, smaller than 400x400 viewport
		// Scrollable becomes 0, offset should be clamped to 0
		sut.ChangeView(null, null, 0.5f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, sut.ScrollableWidth, 1, "ScrollableWidth should be 0 when zoomed out");
		Assert.AreEqual(0, sut.ScrollableHeight, 1, "ScrollableHeight should be 0 when zoomed out");
		Assert.AreEqual(0, sut.HorizontalOffset, 1, "HorizontalOffset should be clamped to 0 when zoomed out");
		Assert.AreEqual(0, sut.VerticalOffset, 1, "VerticalOffset should be clamped to 0 when zoomed out");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26426")]
	[DataRow(2f)]
	[DataRow(4f)]
	[DataRow(0.5f)]
	public async Task When_Zoomed_Extent_Scales_With_ZoomFactor(float zoomFactor)
	{
		var sut = new ScrollViewer
		{
			Width = 300,
			Height = 300,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = new Border
			{
				Width = 400,
				Height = 400,
				Background = new SolidColorBrush(Colors.Purple)
			}
		};

		try
		{
			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForLoaded(sut);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(400, sut.ExtentWidth, 1, "ExtentWidth at zoom 1");
			Assert.AreEqual(400, sut.ExtentHeight, 1, "ExtentHeight at zoom 1");

			sut.ChangeView(null, null, zoomFactor, disableAnimation: true);
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(sut.ZoomFactor - zoomFactor) < 0.01f);

			// WinUI only invalidates the presenter's measure when ZoomFactor changes; the extent follows on the
			// next layout pass, which the idle queue can beat.
			var expectedExtent = 400 * zoomFactor;
			await TestServices.WindowHelper.WaitFor(
				() => Math.Abs(sut.ExtentWidth - expectedExtent) <= 1 && Math.Abs(sut.ExtentHeight - expectedExtent) <= 1,
				timeoutMS: 3000,
				message: $"Extent did not scale to {expectedExtent} for ZoomFactor {zoomFactor}");

			Assert.AreEqual(400 * zoomFactor, sut.ExtentWidth, 1, "ExtentWidth should be the zoomed content width");
			Assert.AreEqual(400 * zoomFactor, sut.ExtentHeight, 1, "ExtentHeight should be the zoomed content height");
			Assert.AreEqual(Math.Max(0, sut.ExtentWidth - sut.ViewportWidth), sut.ScrollableWidth, 1, "ScrollableWidth should be ExtentWidth - ViewportWidth");
			Assert.AreEqual(Math.Max(0, sut.ExtentHeight - sut.ViewportHeight), sut.ScrollableHeight, 1, "ScrollableHeight should be ExtentHeight - ViewportHeight");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26426")]
	// Covers Uno's snapping of ChangeView requests; not checked against WinUI.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Zoomed_ChangeView_Snaps_To_Zoomed_SnapPoints(bool zoomInSameChangeView)
	{
		// Ten 100px items: at zoom 2 the snap points are 0, 200, ..., 1800 and the scrollable width is 1800.
		var panel = new StackPanel { Orientation = Orientation.Horizontal };
		for (var i = 0; i < 10; i++)
		{
			panel.Children.Add(new Border
			{
				Width = 100,
				Height = 100,
				Background = new SolidColorBrush(i % 2 == 0 ? Colors.Teal : Colors.Orange)
			});
		}

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollMode = ScrollMode.Enabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalSnapPointsType = SnapPointsType.Mandatory,
			HorizontalSnapPointsAlignment = SnapPointsAlignment.Near,
			Content = panel
		};

		try
		{
			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForLoaded(sut);
			await TestServices.WindowHelper.WaitForIdle();

			if (!zoomInSameChangeView)
			{
				sut.ChangeView(null, null, 2.0f, disableAnimation: true);
				await TestServices.WindowHelper.WaitFor(() => Math.Abs(sut.ZoomFactor - 2.0f) < 0.01f);
				await TestServices.WindowHelper.WaitForIdle();
			}

#if HAS_UNO
			// The snap ChangeView applies right away, before any layout pass or delayed snap can correct it.
			double? horizontalOffset = 1530;
			double? verticalOffset = null;
			sut.AdjustOffsetsForSnapPoints(ref horizontalOffset, ref verticalOffset, zoomInSameChangeView ? 2.0f : null);
			Assert.AreEqual(1600, horizontalOffset!.Value, 1, "The request should snap against the snap points and extent at zoom 2");
#endif

			var reportedOffsets = new List<double>();
			sut.ViewChanged += (_, _) => reportedOffsets.Add(sut.HorizontalOffset);

			sut.ChangeView(1530, null, zoomInSameChangeView ? 2.0f : null, disableAnimation: true);
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(sut.ZoomFactor - 2.0f) < 0.01f);
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(sut.HorizontalOffset - 1600) < 1, timeoutMS: 3000, message: "HorizontalOffset should settle on the snap point 1600");
			Assert.IsFalse(reportedOffsets.Exists(o => Math.Abs(o - 800) < 1), $"ViewChanged should never report the wrong snap point 800 (reported: {string.Join(", ", reportedOffsets)})");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Zoomed_ViewportSize_Does_Not_Change()
	{
		// ViewportWidth/ViewportHeight represent the visible area size
		// They should NOT change when zoom changes
		var content = new Border
		{
			Width = 500,
			Height = 500,
			Background = new SolidColorBrush(Colors.Orange)
		};

		var sut = new ScrollViewer
		{
			Width = 200,
			Height = 200,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.25f,
			MaxZoomFactor = 4.0f,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		var initialViewportWidth = sut.ViewportWidth;
		var initialViewportHeight = sut.ViewportHeight;

		// Zoom to 2.0
		sut.ChangeView(null, null, 2.0f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(initialViewportWidth, sut.ViewportWidth, 1, "ViewportWidth should not change with zoom");
		Assert.AreEqual(initialViewportHeight, sut.ViewportHeight, 1, "ViewportHeight should not change with zoom");

		// Zoom to 0.5
		sut.ChangeView(null, null, 0.5f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(initialViewportWidth, sut.ViewportWidth, 1, "ViewportWidth should not change with zoom");
		Assert.AreEqual(initialViewportHeight, sut.ViewportHeight, 1, "ViewportHeight should not change with zoom");
	}

	[TestMethod]
	// WinUI: the zoomed extent/offsets are not reflected yet after ChangeView and WaitForIdle (reads the pre-zoom values).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrollOffset_Exceeds_NewScrollable_After_ZoomOut()
	{
		// Start scrolled to max, then zoom out - offset should be reduced
		var content = new Border
		{
			Width = 800,
			Height = 800,
			Background = new SolidColorBrush(Colors.Cyan)
		};

		var sut = new ScrollViewer
		{
			Width = 400,
			Height = 400,
			ZoomMode = ZoomMode.Enabled,
			MinZoomFactor = 0.5f,
			MaxZoomFactor = 4.0f,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = content
		};

		TestServices.WindowHelper.WindowContent = sut;
		await TestServices.WindowHelper.WaitForLoaded(sut);
		await TestServices.WindowHelper.WaitForIdle();

		// At zoom 1.0, scrollable = 800 - 400 = 400
		// Scroll to max offset (400)
		sut.ChangeView(400, 400, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(400, sut.HorizontalOffset, 5, "Should be scrolled to max");
		Assert.AreEqual(400, sut.VerticalOffset, 5, "Should be scrolled to max");

		// Zoom out to 0.5 - scaled content is 400x400, same as viewport
		// Scrollable becomes 0, offset should be clamped to 0
		sut.ChangeView(null, null, 0.5f, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, sut.ScrollableWidth, 1, "ScrollableWidth should be 0");
		Assert.AreEqual(0, sut.ScrollableHeight, 1, "ScrollableHeight should be 0");
		Assert.AreEqual(0, sut.HorizontalOffset, 1, "HorizontalOffset should be clamped to 0");
		Assert.AreEqual(0, sut.VerticalOffset, 1, "VerticalOffset should be clamped to 0");
	}
}
