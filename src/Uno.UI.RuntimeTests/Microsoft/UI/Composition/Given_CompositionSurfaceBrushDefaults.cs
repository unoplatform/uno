using System;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_CompositionSurfaceBrushDefaults
{
	// WinUI doesn't expose Compositor.GetSharedCompositor; load a throwaway Border and pull the
	// compositor off its visual so these tests also compile and run against native WinUI.
	private static async Task<Compositor> GetCompositorAsync()
	{
		var anchor = new Border { Width = 1, Height = 1 };
		await UITestHelper.Load(anchor);
		return ElementCompositionPreview.GetElementVisual(anchor).Compositor;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25422")]
	public async Task When_Default_Stretch()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		Assert.AreEqual(CompositionStretch.Uniform, compositor.CreateSurfaceBrush().Stretch);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26409")]
	public async Task When_Default_AlignmentRatios()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		var brush = compositor.CreateSurfaceBrush();
		Assert.AreEqual(0.5f, brush.HorizontalAlignmentRatio);
		Assert.AreEqual(0.5f, brush.VerticalAlignmentRatio);
	}

	[TestMethod]
	public async Task When_Default_BitmapInterpolationMode()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		Assert.AreEqual(CompositionBitmapInterpolationMode.Linear, compositor.CreateSurfaceBrush().BitmapInterpolationMode);
	}

	[TestMethod]
	// Nothing decodes in the background when there is a single thread.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	public async Task When_Image_Decoded_Before_Subscribing_Then_LoadCompleted_Is_Raised()
	{
		using var stream = new MemoryStream(TestPngEncoder.CreateSolidPng(8, 8, Microsoft.UI.Colors.Red)).AsRandomAccessStream();
		var loaded = new TaskCompletionSource<LoadedImageSourceLoadStatus>();
		var surface = LoadedImageSurface.StartLoadFromStream(stream);

		// Decoding happens in the background: block the UI thread until it's done.
		Thread.Sleep(500);
		surface.LoadCompleted += (_, e) => loaded.TrySetResult(e.Status);

		Assert.AreEqual(LoadedImageSourceLoadStatus.Success, await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5)));
	}

	// A 80x40 red image in a 40x40 sprite: Uniform scales it down to 40x20 and the 0.5 ratio centers it vertically,
	// leaving the host's white above and below. With None it would fill the whole sprite (clipped), whatever the ratios.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25422")]
	[RequiresScaling(1f)]
	[PlatformSensitive]
	// WinUI's RenderTargetBitmap doesn't capture the SetElementChildVisual content.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Default_Stretch_Renders_Uniform_Centered()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		using var stream = new MemoryStream(TestPngEncoder.CreateSolidPng(80, 40, Microsoft.UI.Colors.Red)).AsRandomAccessStream();
		var loaded = new TaskCompletionSource<LoadedImageSourceLoadStatus>();
		var surface = LoadedImageSurface.StartLoadFromStream(stream);
		surface.LoadCompleted += (_, e) => loaded.TrySetResult(e.Status);
		Assert.AreEqual(LoadedImageSourceLoadStatus.Success, await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10)));

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(40, 40);
		sprite.Brush = compositor.CreateSurfaceBrush(surface);

		var host = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
		ElementCompositionPreview.SetElementChildVisual(host, sprite);

		await UITestHelper.Load(host);
		var screenshot = await UITestHelper.ScreenShot(host);

		ImageAssert.HasColorAt(screenshot, 20, 5, Microsoft.UI.Colors.White, tolerance: 2);
		ImageAssert.HasColorAt(screenshot, 20, 15, Microsoft.UI.Colors.Red, tolerance: 2);
		ImageAssert.HasColorAt(screenshot, 20, 25, Microsoft.UI.Colors.Red, tolerance: 2);
		ImageAssert.HasColorAt(screenshot, 20, 35, Microsoft.UI.Colors.White, tolerance: 2);
	}
}
