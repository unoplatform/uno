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
	public async Task When_Brush_Opacity()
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

	// A visual surface draws its source in the source's own space: WinUI ignores the source visual's opacity and
	// transform (OpacityMaskView, in Windows Community Toolkit Labs, hides its content with Opacity = 0), but clips it.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Opacity0", true, true, true)]
	[DataRow("Opacity0.5", true, true, true)]
	[DataRow("Scale", true, true, true)]
	[DataRow("TransformMatrix", true, true, true)]
	[DataRow("Clip", true, false, false)]
	public async Task When_Source_Visual_Has_Own_Properties(string property, bool redLeft, bool redMiddle, bool redRight)
	{
		var source = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var copy = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
		var root = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 20,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { new Border { Width = 100, Height = 60, Child = source }, copy },
		};
		await UITestHelper.Load(root);

		var sourceVisual = ElementCompositionPreview.GetElementVisual(source);
		var compositor = sourceVisual.Compositor;
		var surface = compositor.CreateVisualSurface();
		surface.SourceVisual = sourceVisual;
		surface.SourceSize = new System.Numerics.Vector2(100, 60);
		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new System.Numerics.Vector2(100, 60);
		sprite.Brush = compositor.CreateSurfaceBrush(surface);
		ElementCompositionPreview.SetElementChildVisual(copy, sprite);

		switch (property)
		{
			case "Opacity0": sourceVisual.Opacity = 0; break;
			case "Opacity0.5": sourceVisual.Opacity = 0.5f; break;
			case "Scale": sourceVisual.Scale = new System.Numerics.Vector3(0.5f, 1, 1); break;
			case "TransformMatrix": sourceVisual.TransformMatrix = System.Numerics.Matrix4x4.CreateTranslation(50, 0, 0); break;
			case "Clip": sourceVisual.Clip = compositor.CreateInsetClip(0, 0, 50, 0); break;
		}
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(root);
		void Check(float x, bool red)
			=> ImageAssert.HasColorAt(screenshot, 120 + x, 30, red ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.LightGray, tolerance: 10);
		Check(8, redLeft);
		Check(70, redMiddle);
		Check(92, redRight);
	}
}
