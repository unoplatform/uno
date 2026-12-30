using System;
using System.Diagnostics;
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
[PlatformSensitive]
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
		RawBitmap screenshot;
		var elapsed = Stopwatch.StartNew();
		do
		{
			await Task.Delay(50);
			await UITestHelper.WaitForIdle();
			screenshot = await UITestHelper.ScreenShot(root);
		}
		while (screenshot.GetPixel(screenshot.Width / 2, screenshot.Height / 2) is not { R: < 10, B: > 245 } && elapsed.Elapsed < TimeSpan.FromSeconds(5));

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
	public async Task When_Gradient_Stop_Animated_Then_It_Ticks()
	{
		var (host, root, compositor) = await LoadHost();
		var gradient = RedToBlue(compositor);
		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = gradient;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);
		await UITestHelper.WaitForIdle();

		var animation = compositor.CreateColorKeyFrameAnimation();
		animation.Duration = TimeSpan.FromMilliseconds(200);
		animation.InsertKeyFrame(1, Microsoft.UI.Colors.Blue);
		gradient.ColorStops[0].StartAnimation("Color", animation);

		await AssertBlueMiddle(root);
	}

	[TestMethod]
	public async Task When_Shape_Geometry_Animated_Then_It_Ticks()
	{
		var (host, root, compositor) = await LoadHost();
		var geometry = compositor.CreateRectangleGeometry();
		geometry.Size = new Vector2(10, 60);
		var shape = compositor.CreateSpriteShape(geometry);
		shape.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Blue);
		var visual = compositor.CreateShapeVisual();
		visual.Size = new Vector2(100, 60);
		visual.Shapes.Add(shape);
		ElementCompositionPreview.SetElementChildVisual(host, visual);
		await UITestHelper.WaitForIdle();

		var animation = compositor.CreateVector2KeyFrameAnimation();
		animation.Duration = TimeSpan.FromMilliseconds(200);
		animation.InsertKeyFrame(1, new Vector2(100, 60));
		geometry.StartAnimation("Size", animation);

		await AssertBlueMiddle(root);
	}

	[TestMethod]
	public async Task When_Animation_Stopped_Before_Brush_Is_Used_Then_It_Does_Not_Tick()
	{
		var (host, root, compositor) = await LoadHost();
		var gradient = RedToBlue(compositor);
		gradient.StartAnimation("EndPoint", SqueezeEndPoint(compositor));
		gradient.StopAnimation("EndPoint");
		gradient.EndPoint = new Vector2(1, 0);

		var sprite = compositor.CreateSpriteVisual();
		sprite.Size = new Vector2(100, 60);
		sprite.Brush = gradient;
		ElementCompositionPreview.SetElementChildVisual(host, sprite);

		// Longer than the animation.
		await Task.Delay(400);
		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorAt(screenshot, 50, 30, Windows.UI.Color.FromArgb(255, 128, 0, 128), tolerance: 15);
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
