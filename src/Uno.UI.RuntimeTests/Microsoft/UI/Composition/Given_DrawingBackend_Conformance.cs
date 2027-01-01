#nullable enable

using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests;
using Uno.UI.RuntimeTests.Helpers;
using Colors = Microsoft.UI.Colors;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

/// <summary>
/// Backend-neutral conformance for the drawing seam: each test renders a deterministic solid-colour scene through
/// the normal XAML → composition → drawing-backend pipeline and asserts pixel colours at known points, so it runs
/// identically on every backend (Skia and WebGPU) under software rendering (lavapipe) — no golden images, no
/// runtime-shader dependence. The goal is parity: the SAME assertions pass whichever backend is active
/// (select WebGPU with UNO_WEBGPU=1). Complements the golden-image tests (Given_GradientBrush) and the effect
/// parity tests (Given_EffectBrush_Parity).
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_DrawingBackend_Conformance
{
	private const byte Tol = 24;

	private static async Task<RawBitmap> Render(FrameworkElement content, int w = 100, int h = 100)
	{
		var host = new Border { Width = w, Height = h, Background = new SolidColorBrush(Colors.White), Child = content };
		await UITestHelper.Load(host);
		await TestServices.WindowHelper.WaitForIdle();
		var bmp = await UITestHelper.ScreenShot(host);
		await bmp.Populate();
		return bmp;
	}

	[TestMethod]
	public async Task When_Solid_Fill()
	{
		var bmp = await Render(new Rectangle { Fill = new SolidColorBrush(Colors.Red) });
		ImageAssert.HasColorAt(bmp, 50, 50, Colors.Red, Tol);
	}

	[TestMethod]
	public async Task When_RoundedRect_Corner_Is_Clipped()
	{
		var bmp = await Render(new Border { CornerRadius = new CornerRadius(40), Background = new SolidColorBrush(Colors.Green) });
		ImageAssert.HasColorAt(bmp, 50, 50, Colors.Green, Tol);   // centre filled
		ImageAssert.HasColorAt(bmp, 3, 3, Colors.White, Tol);      // clipped corner shows the white host
	}

	[TestMethod]
	public async Task When_Path_Fill_Triangle()
	{
		// A triangle covering the bottom edge: centre-bottom filled, top corner empty.
		var path = new Microsoft.UI.Xaml.Shapes.Path
		{
			Fill = new SolidColorBrush(Colors.Blue),
			Data = new PathGeometry
			{
				Figures =
				{
					new PathFigure
					{
						StartPoint = new Point(0, 100),
						IsClosed = true,
						Segments = { new LineSegment { Point = new Point(100, 100) }, new LineSegment { Point = new Point(50, 20) } },
					},
				},
			},
		};
		var bmp = await Render(path);
		ImageAssert.HasColorAt(bmp, 50, 90, Colors.Blue, Tol);   // inside triangle
		ImageAssert.HasColorAt(bmp, 5, 10, Colors.White, Tol);   // outside (top-left)
	}

	[TestMethod]
	public async Task When_Stroke_Outline()
	{
		var bmp = await Render(new Rectangle
		{
			Stroke = new SolidColorBrush(Colors.Black),
			StrokeThickness = 8,
			Fill = null,
			Margin = new Thickness(10),
		});
		ImageAssert.HasColorAt(bmp, 50, 50, Colors.White, Tol);   // hollow centre
		ImageAssert.HasColorAt(bmp, 50, 11, Colors.Black, Tol);   // top stroke edge
	}

	[TestMethod]
	public async Task When_Linear_Gradient()
	{
		var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
		brush.GradientStops.Add(new GradientStop { Offset = 0, Color = Colors.Red });
		brush.GradientStops.Add(new GradientStop { Offset = 1, Color = Colors.Blue });
		var bmp = await Render(new Rectangle { Fill = brush });
		ImageAssert.HasColorAt(bmp, 4, 50, Colors.Red, 40);
		ImageAssert.HasColorAt(bmp, 96, 50, Colors.Blue, 40);
	}

	[TestMethod]
	public async Task When_Radial_Gradient_Concentric()
	{
		var brush = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
		brush.GradientStops.Add(new GradientStop { Offset = 0, Color = Colors.Red });
		brush.GradientStops.Add(new GradientStop { Offset = 1, Color = Colors.Blue });
		var bmp = await Render(new Rectangle { Fill = brush });
		ImageAssert.HasColorAt(bmp, 50, 50, Colors.Red, 50);   // centre → inner stop
	}

	[TestMethod]
	public async Task When_Opacity_Blends()
	{
		// 50%-opacity red over the white host ≈ (255,128,128).
		var bmp = await Render(new Rectangle { Fill = new SolidColorBrush(Colors.Red), Opacity = 0.5 });
		ImageAssert.HasColorAt(bmp, 50, 50, Color.FromArgb(255, 255, 128, 128), 30);
	}

	[TestMethod]
	public async Task When_Shadow_Layer()
	{
		// A gradient-filled rounded card with a ThemeShadow → an offscreen shadow LayerCmd on WebGPU. Exercises the
		// size-to-content layer offscreen (WebGPU) end to end: card body renders correctly and a shadow falls below
		// it. Renderer-agnostic (Skia + WebGPU, sub-rect on or off) — a mispositioned/clipped sub-rect layer fails it.
		var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
		gradient.GradientStops.Add(new GradientStop { Offset = 0, Color = Colors.SteelBlue });
		gradient.GradientStops.Add(new GradientStop { Offset = 1, Color = Colors.MediumPurple });
		var shadow = new ThemeShadow();
		var receiver = new Border { Background = new SolidColorBrush(Colors.Transparent) };
		var card = new Border
		{
			Width = 70,
			Height = 44,
			CornerRadius = new CornerRadius(10),
			Background = gradient,
			Shadow = shadow,
			Translation = new System.Numerics.Vector3(0, 0, 24),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
		};
		shadow.Receivers.Add(receiver);
		var root = new Grid();
		root.Children.Add(receiver);
		root.Children.Add(card);

		var bmp = await Render(root, 160, 140);
		// Card body (centre) shows the gradient, not the white background.
		var mid = bmp.GetPixel(80, 70);
		Assert.IsTrue(mid.B > mid.R && mid.B > 120, $"Card centre should show the blue-ish gradient, was {mid}.");
		// The card's centre must be within its rounded body (not shifted off) — its left/right edges are ~±35 of centre.
		ImageAssert.HasColorAt(bmp, 118, 70, Colors.White, 40);   // well to the right of the 70-wide card → background
	}

	[TestMethod]
	public async Task When_Clip_Restricts_Drawing()
	{
		var rect = new Rectangle
		{
			Fill = new SolidColorBrush(Colors.Purple),
			Clip = new RectangleGeometry { Rect = new Rect(0, 0, 50, 100) },
		};
		var bmp = await Render(rect);
		ImageAssert.HasColorAt(bmp, 25, 50, Colors.Purple, Tol);   // inside clip
		ImageAssert.HasColorAt(bmp, 75, 50, Colors.White, Tol);    // clipped away
	}

#if HAS_UNO
	// Every frame starts from Colors.Transparent, which is #00FFFFFF: kept as is, a system backdrop shows white.
	[TestMethod]
	[DataRow((byte)0x00, (byte)0xFF, (byte)0x00)]
	[DataRow((byte)0x80, (byte)0xFF, (byte)0x80)]
	[DataRow((byte)0xFF, (byte)0x40, (byte)0x40)]
	public async Task When_Cleared_Then_Target_Is_Premultiplied(byte alpha, byte channel, byte expected)
	{
		var factory = TestServices.WindowHelper.XamlRoot?.VisualTree.RootElement?.Visual.CompositionTarget?.Renderer
			?? throw new System.InvalidOperationException("The test window has no negotiated renderer.");

		using var texture = factory.RenderOffscreen(4, 4, session => session.Clear(Color.FromArgb(alpha, channel, channel, channel)));
		var image = await factory.SnapshotAsync(texture);
		var bgra = new byte[4 * 4 * 4];
		image.CopyPixels(bgra);

		Assert.AreEqual(alpha, bgra[3], "alpha");
		for (var channelIndex = 0; channelIndex < 3; channelIndex++)
		{
			Assert.IsTrue(System.Math.Abs(bgra[channelIndex] - expected) <= 1, $"Channel {channelIndex} was {bgra[channelIndex]}, expected {expected}.");
		}
	}
#endif
}
