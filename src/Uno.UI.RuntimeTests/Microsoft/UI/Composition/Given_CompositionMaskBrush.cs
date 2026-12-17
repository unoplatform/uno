using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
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
		maskBrush.Mask = transparentMask ? compositor.CreateColorBrush(Microsoft.UI.Colors.Transparent) : null;
		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = maskBrush;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorAt(screenshot, 50, 30, expectRed ? Microsoft.UI.Colors.Red : Microsoft.UI.Colors.LightGray, tolerance: 10);
	}
}
