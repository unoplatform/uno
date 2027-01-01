using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_CompositionMaskBrush
{
	// OpacityMaskView, in Windows Community Toolkit Labs, clears the Mask when its OpacityMask is null.
	[TestMethod]
	[DataRow(false, true)]
	[DataRow(true, false)]
	public async Task When_Mask_Is_Null_Then_Source_Is_Drawn(bool transparentMask, bool expectRed)
	{
		var host = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		await UITestHelper.Load(root);

		var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
		var maskBrush = compositor.CreateMaskBrush();
		maskBrush.Source = compositor.CreateColorBrush(Microsoft.UI.Colors.Red);
		if (transparentMask)
		{
			// Not a color brush, WinUI throws for one as a Mask.
			var mask = compositor.CreateLinearGradientBrush();
			mask.ColorStops.Add(compositor.CreateColorGradientStop(0, Microsoft.UI.Colors.Transparent));
			mask.ColorStops.Add(compositor.CreateColorGradientStop(1, Microsoft.UI.Colors.Transparent));
			maskBrush.Mask = mask;
		}
		else
		{
			maskBrush.Mask = null;
		}

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = maskBrush;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorAt(screenshot, 50, 30, expectRed ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.LightGray, tolerance: 10);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Translucent_Then_Opacity_Is_Applied_Once(bool useAlphaMask)
	{
		var maskSource = new Rectangle { Width = 100, Height = 60, Fill = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var host = new Border { Width = 100, Height = 60, Opacity = 0.5 };
		var hostRoot = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { host } };
		var root = new StackPanel
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { maskSource, hostRoot },
		};
		await UITestHelper.Load(root);

		var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
		var maskBrush = compositor.CreateMaskBrush();
		maskBrush.Source = compositor.CreateColorBrush(Microsoft.UI.Colors.Red);
		if (useAlphaMask)
		{
			maskBrush.Mask = maskSource.GetAlphaMask();
		}
		else
		{
			var mask = compositor.CreateLinearGradientBrush();
			mask.ColorStops.Add(compositor.CreateColorGradientStop(0, Microsoft.UI.Colors.Black));
			mask.ColorStops.Add(compositor.CreateColorGradientStop(1, Microsoft.UI.Colors.Black));
			maskBrush.Mask = mask;
		}

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = maskBrush;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(hostRoot);
		ImageAssert.HasColorAt(screenshot, 50, 30, Windows.UI.Color.FromArgb(255, 255, 128, 128), tolerance: 10);
	}
}
