using System;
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

// Key-frame animations on objects that aren't visuals (brushes, geometries...) must tick like on WinUI.
// Shimmer, in Windows Community Toolkit Labs, sweeps its gradient by animating StartPoint and EndPoint.
[TestClass]
[RunsOnUIThread]
public class Given_KeyFrameAnimation_NonVisual
{
	private static async Task<(Border Host, Grid Root, Compositor Compositor)> LoadHost()
	{
		var host = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		await UITestHelper.Load(root);
		return (host, root, ElementCompositionPreview.GetElementVisual(host).Compositor);
	}

	private static CompositionLinearGradientBrush RedToBlue(Compositor compositor)
	{
		var gradient = compositor.CreateLinearGradientBrush();
		gradient.ColorStops.Add(compositor.CreateColorGradientStop(0, Microsoft.UI.Colors.Red));
		gradient.ColorStops.Add(compositor.CreateColorGradientStop(1, Microsoft.UI.Colors.Blue));
		return gradient;
	}

	// The middle of a red-to-blue gradient is purple; once EndPoint moves next to StartPoint it's blue.
	private static Vector2KeyFrameAnimation SqueezeEndPoint(Compositor compositor)
	{
		var animation = compositor.CreateVector2KeyFrameAnimation();
		animation.Duration = TimeSpan.FromMilliseconds(200);
		animation.InsertKeyFrame(0, new Vector2(1, 0));
		animation.InsertKeyFrame(1, new Vector2(0.02f, 0));
		return animation;
	}

	private static async Task AssertBlueMiddle(Grid root)
	{
		await Task.Delay(600);
		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorAt(screenshot, 50, 30, Microsoft.UI.Colors.Blue, tolerance: 10);
	}

	[TestMethod]
	public async Task When_Brush_Property_Animated_Then_It_Ticks()
	{
		var (host, root, compositor) = await LoadHost();
		var gradient = RedToBlue(compositor);
		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = gradient;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		gradient.StartAnimation("EndPoint", SqueezeEndPoint(compositor));

		await AssertBlueMiddle(root);
	}

	[TestMethod]
	public async Task When_Brush_Animated_Before_It_Is_Used_Then_It_Ticks()
	{
		var (host, root, compositor) = await LoadHost();
		var gradient = RedToBlue(compositor);
		gradient.StartAnimation("EndPoint", SqueezeEndPoint(compositor));

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = gradient;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);

		await AssertBlueMiddle(root);
	}
}
