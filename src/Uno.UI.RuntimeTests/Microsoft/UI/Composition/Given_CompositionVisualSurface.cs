using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
public class Given_CompositionVisualSurface
{
	[TestMethod]
	[RunsOnUIThread]
	// WinUI's RenderTargetBitmap doesn't capture the SetElementChildVisual content, so the screenshots differ.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_SourceVisual_Changes()
	{
		var expected = new Image
		{
			Width = 200,
			Height = 200,
			Stretch = Stretch.UniformToFill
		};

		var opened = false;
		expected.ImageOpened += (s, e) => opened = true;
		expected.Source = new BitmapImage(new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Transitive-ingredient01.png"));

		var sut = new ContentControl
		{
			Width = 200,
			Height = 200
		};

		var compositor = ElementCompositionPreview.GetElementVisual(sut).Compositor;
		var visualSurface = compositor.CreateVisualSurface();
		visualSurface.SourceVisual = ElementCompositionPreview.GetElementVisual(expected);
		visualSurface.SourceSize = new(200, 200);

		var spriteVisual = compositor.CreateSpriteVisual();
		spriteVisual.Size = new(200, 200);
		spriteVisual.Brush = compositor.CreateSurfaceBrush(visualSurface);

		ElementCompositionPreview.SetElementChildVisual(sut, spriteVisual);

		var result = await Render(expected, sut, () => opened);
		await ImageAssert.AreEqualAsync(result.actual, result.expected);
	}

	[TestMethod]
	[RunsOnUIThread]
	// WinUI's RenderTargetBitmap doesn't capture the SetElementChildVisual content.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27337")]
	[PlatformSensitive]
	public async Task When_Sprite_Opacity()
	{
		var source = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Black) };
		var sut = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.White) };
		await UITestHelper.Load(new StackPanel { Children = { source, sut } });

		var compositor = ElementCompositionPreview.GetElementVisual(sut).Compositor;
		var visualSurface = compositor.CreateVisualSurface();
		visualSurface.SourceVisual = ElementCompositionPreview.GetElementVisual(source);
		visualSurface.SourceSize = new(100, 100);

		var spriteVisual = compositor.CreateSpriteVisual();
		spriteVisual.Size = new(100, 100);
		spriteVisual.Opacity = 0.5f;
		spriteVisual.Brush = compositor.CreateSurfaceBrush(visualSurface);
		ElementCompositionPreview.SetElementChildVisual(sut, spriteVisual);

		await TestServices.WindowHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(sut);
		ImageAssert.HasColorAt(screenshot, screenshot.Width / 2, screenshot.Height / 2, Colors.Gray, tolerance: 10);
	}

	private async Task<(RawBitmap expected, RawBitmap actual)> Render(FrameworkElement expected, FrameworkElement sut, Func<bool> isReady)
	{
		await UITestHelper.Load(new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(),
				new ColumnDefinition()
			},
			Children =
			{
				expected.Apply(e => Grid.SetColumn(e, 0)),
				sut.Apply(e => Grid.SetColumn(e, 1))
			}
		});
		await TestServices.WindowHelper.WaitFor(isReady);
		await TestServices.WindowHelper.WaitForIdle();

		return (await UITestHelper.ScreenShot(expected), await UITestHelper.ScreenShot(sut));
	}
}
