#if __SKIA__
using System;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Graphics.DirectX;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

/// <summary>
/// Where things end up, as measured on WinUI. A picture shows an area of 100 x 100, one character for each 10 x 10:
/// # is red, b is blue, . is the background.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_Composition_Rendering
{
	private const string Nothing = """
		..........
		..........
		..........
		..........
		..........
		..........
		..........
		..........
		..........
		..........
		""";

	private const string CenteredSquare = """
		..........
		..........
		..........
		...####...
		...####...
		...####...
		...####...
		..........
		..........
		..........
		""";

	private const string LeftRedRightBlue = """
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		#####bbbbb
		""";

	private static Compositor Compositor => TestServices.WindowHelper.XamlRoot.Compositor;

	[TestMethod]
	public async Task When_Orientation_Turns_About_The_CenterPoint()
	{
		var sprite = Sprite(40, 20, 20, 60, Colors.Red);
		sprite.CenterPoint = new(10, 30, 0);
		sprite.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);

		await AssertPicture(sprite, """
			..........
			..........
			..........
			..........
			..######..
			..######..
			..........
			..........
			..........
			..........
			""");
	}

	[TestMethod]
	public async Task When_RotationAngle_Is_Applied_Before_Orientation()
	{
		// Upright first, then tilted to half its height. The other way round it would be half as wide instead.
		var sprite = Sprite(10, 40, 80, 20, Colors.Red);
		sprite.CenterPoint = new(40, 10, 0);
		sprite.RotationAngleInDegrees = 90;
		sprite.Orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3);

		await AssertPicture(sprite, """
			..........
			..........
			..........
			....##....
			....##....
			....##....
			....##....
			..........
			..........
			..........
			""");
	}

	// WebGPU draws the square too small and in the wrong place.
	[BackendCondition(ConditionMode.Exclude, RuntimeTestBackends.WebGpu)]
	[TestMethod]
	public async Task When_Offset_Has_Depth_Under_A_Perspective()
	{
		// Halfway to the eye, which makes it twice as large.
		var sprite = Sprite(-10, -10, 20, 20, Colors.Red);
		sprite.Offset = new(-10, -10, 50);
		var camera = Compositor.CreateContainerVisual();
		camera.Offset = new(50, 50, 0);
		camera.TransformMatrix = Matrix4x4.Identity with { M34 = -1 / 100f };
		camera.Children.InsertAtTop(sprite);

		await AssertPicture(camera, CenteredSquare);
	}

	[TestMethod]
	[DataRow(CompositionBackfaceVisibility.Visible, 180, CenteredSquare)]
	[DataRow(CompositionBackfaceVisibility.Hidden, 180, Nothing)]
	[DataRow(CompositionBackfaceVisibility.Hidden, 0, CenteredSquare)]
	public async Task When_BackfaceVisibility(CompositionBackfaceVisibility visibility, float angle, string expected)
	{
		var sprite = Sprite(30, 30, 40, 40, Colors.Red);
		sprite.CenterPoint = new(20, 20, 0);
		sprite.RotationAxis = Vector3.UnitY;
		sprite.RotationAngleInDegrees = angle;
		sprite.BackfaceVisibility = visibility;

		await AssertPicture(sprite, expected);
	}

	[TestMethod]
	public async Task When_BackfaceVisibility_Is_Inherited()
	{
		var parent = Compositor.CreateContainerVisual();
		parent.Size = new(100, 100);
		parent.CenterPoint = new(50, 50, 0);
		parent.RotationAxis = Vector3.UnitY;
		parent.RotationAngleInDegrees = 180;
		parent.BackfaceVisibility = CompositionBackfaceVisibility.Hidden;
		parent.Children.InsertAtTop(Sprite(30, 30, 40, 40, Colors.Red));

		await AssertPicture(parent, Nothing);
	}

	[TestMethod]
	public async Task When_Visual_Surface_Is_Stretched()
	{
		var brush = TwoColorBrush();
		brush.Stretch = CompositionStretch.Fill;
		await AssertPicture(Sprite(0, 0, 100, 100, brush), LeftRedRightBlue);

		brush.Stretch = CompositionStretch.None;
		await AssertPicture(Sprite(0, 0, 100, 100, brush), """
			..........
			..........
			..........
			..........
			....#b....
			....#b....
			..........
			..........
			..........
			..........
			""");

		brush.Stretch = CompositionStretch.Uniform;
		await AssertPicture(Sprite(0, 20, 100, 60, brush), """
			..........
			..........
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..........
			..........
			""");

		brush.Stretch = CompositionStretch.UniformToFill;
		await AssertPicture(Sprite(20, 0, 60, 100, brush), """
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			..###bbb..
			""");
	}

	[TestMethod]
	public async Task When_Surface_Brush_Is_Transformed()
	{
		var brush = TwoColorBrush();
		brush.Stretch = CompositionStretch.Fill;
		brush.CenterPoint = new(50, 50);
		brush.RotationAngleInDegrees = 180;
		brush.Scale = new(0.4f, 0.2f);
		brush.Offset = new(20, -10);

		await AssertPicture(Sprite(0, 0, 100, 100, brush), """
			..........
			..........
			..........
			.....bb##.
			.....bb##.
			..........
			..........
			..........
			..........
			..........
			""");
	}

	[TestMethod]
	public async Task When_Shape_Has_Offset_And_TransformMatrix()
	{
		var geometry = Compositor.CreateRectangleGeometry();
		geometry.Size = new(20, 20);
		var shape = Compositor.CreateSpriteShape(geometry);
		shape.FillBrush = Compositor.CreateColorBrush(Colors.Red);
		shape.Offset = new(10, 10);
		shape.TransformMatrix = Matrix3x2.CreateScale(2);
		var visual = Compositor.CreateShapeVisual();
		visual.Size = new(100, 100);
		visual.Shapes.Add(shape);

		await AssertPicture(visual, """
			..........
			..........
			..####....
			..####....
			..####....
			..####....
			..........
			..........
			..........
			..........
			""");
	}

	[TestMethod]
	public async Task When_ShapeVisual_Is_Smaller_Than_Its_Content()
	{
		var geometry = Compositor.CreateRectangleGeometry();
		geometry.Size = new(80, 80);
		var shape = Compositor.CreateSpriteShape(geometry);
		shape.FillBrush = Compositor.CreateColorBrush(Colors.Red);
		var visual = Compositor.CreateShapeVisual();
		visual.Size = new(50, 30);
		visual.Shapes.Add(shape);
		visual.Children.InsertAtTop(Sprite(60, 60, 20, 20, Colors.Blue));

		// It cuts off its shapes, but not its children.
		await AssertPicture(visual, """
			#####.....
			#####.....
			#####.....
			..........
			..........
			..........
			......bb..
			......bb..
			..........
			..........
			""");
	}

	[TestMethod]
	public async Task When_Clip_Is_Transformed()
	{
		var sprite = Sprite(0, 0, 100, 100, Colors.Red);
		var clip = Compositor.CreateInsetClip(10, 40, 10, 40);
		clip.CenterPoint = new(50, 50);
		clip.RotationAngleInDegrees = 90;
		clip.Scale = new(0.5f, 1);
		clip.Offset = new(20, 0);
		sprite.Clip = clip;

		await AssertPicture(sprite, """
			..........
			..........
			..........
			......##..
			......##..
			......##..
			......##..
			..........
			..........
			..........
			""");
	}

	[TestMethod]
	[DataRow(255, 0, 0, 0, 255, 0, 255, 255, 0, DisplayName = "Red to green goes through yellow")]
	[DataRow(255, 0, 0, 0, 0, 255, 255, 0, 255, DisplayName = "Red to blue takes the short way, through magenta")]
	public async Task When_Color_Is_Animated(int r1, int g1, int b1, int r2, int g2, int b2, int r, int g, int b)
	{
		var brush = Compositor.CreateColorBrush(Colors.White);
		var animation = Compositor.CreateColorKeyFrameAnimation();
		animation.InsertKeyFrame(0, Color.FromArgb(255, (byte)r1, (byte)g1, (byte)b1));
		animation.InsertKeyFrame(1, Color.FromArgb(255, (byte)r2, (byte)g2, (byte)b2), Compositor.CreateLinearEasingFunction());
		animation.Duration = TimeSpan.FromSeconds(1);
		var controller = Compositor.CreateAnimationController();
		controller.Pause();
		controller.Progress = 0.5f;
		brush.StartAnimation("Color", animation, controller);

		var bitmap = await Render(Sprite(0, 0, 100, 100, brush));

		ImageAssert.HasColorAt(bitmap, 50, 50, Color.FromArgb(255, (byte)r, (byte)g, (byte)b), tolerance: 2);
	}

	[TestMethod]
	public async Task When_Visual_With_Animation_Is_Removed_And_Added_Again()
	{
		var source = Compositor.CreateContainerVisual();
		var sprite = Sprite(0, 0, 20, 100, Colors.Red);
		var expression = Compositor.CreateExpressionAnimation("source.Offset.X");
		expression.SetReferenceParameter("source", source);
		sprite.StartAnimation("Offset.X", expression);
		var root = Compositor.CreateContainerVisual();
		root.Children.InsertAtTop(sprite);
		await Render(root);

		root.Children.Remove(sprite);
		await TestServices.WindowHelper.WaitForIdle();
		root.Children.InsertAtTop(sprite);
		source.Offset = new(50, 0, 0);

		await AssertPicture(root, """
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			.....##...
			""");
	}

	[TestMethod]
	public async Task When_Animation_Reaches_A_Visual_Through_An_Expression()
	{
		var properties = Compositor.CreatePropertySet();
		properties.InsertScalar("Position", 0);
		var sprite = Sprite(0, 0, 20, 100, Colors.Red);
		var expression = Compositor.CreateExpressionAnimation("properties.Position");
		expression.SetReferenceParameter("properties", properties);
		sprite.StartAnimation("Offset.X", expression);
		await Show(sprite);

		var animation = Compositor.CreateScalarKeyFrameAnimation();
		animation.InsertKeyFrame(1, 50, Compositor.CreateLinearEasingFunction());
		animation.Duration = TimeSpan.FromMilliseconds(100);
		properties.StartAnimation("Position", animation);

		await TestServices.WindowHelper.WaitFor(() => sprite.Offset.X == 50, message: "The visual should follow the animated property");
	}

	[TestMethod]
	public async Task When_Radial_Gradient_Has_An_Origin()
	{
		var brush = Compositor.CreateRadialGradientBrush();
		AddHalves(brush);
		brush.EllipseCenter = new(0.5f, 0.5f);
		brush.EllipseRadius = new(0.4f, 0.4f);
		// From the center of the ellipse. The colors in between move halfway along.
		brush.GradientOriginOffset = new(0.2f, 0);

		await AssertPicture(Sprite(0, 0, 100, 100, brush), """
			bbbbbbbbbb
			bbbbbbbbbb
			bbbbbbbbbb
			bbbbb##bbb
			bbbb####bb
			bbbb####bb
			bbbbb##bbb
			bbbbbbbbbb
			bbbbbbbbbb
			bbbbbbbbbb
			""");
	}

	[TestMethod]
	public async Task When_Gradient_Has_An_AnchorPoint()
	{
		var brush = Compositor.CreateLinearGradientBrush();
		AddHalves(brush);
		brush.AnchorPoint = new(0.2f, 0);

		await AssertPicture(Sprite(0, 0, 100, 100, brush), """
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			###bbbbbbb
			""");
	}

	[TestMethod]
	public async Task When_Drawing_Surface_Is_Drawn_In_Parts()
	{
		CompositionGraphicsDevice device = new(Compositor);
		var surface = device.CreateDrawingSurface2(new SizeInt32(20, 20), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
		surface.BeginDraw().DrawRect(new Rect(0, 0, 20, 20), Colors.Red);
		surface.EndDraw();
		// Keeps what is outside of the area.
		surface.BeginDraw(new Rect(10, 0, 10, 20)).DrawRect(new Rect(0, 0, 20, 20), Colors.Blue);
		surface.EndDraw();
		var brush = Compositor.CreateSurfaceBrush(surface);
		brush.Stretch = CompositionStretch.Fill;
		brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.NearestNeighbor;

		await AssertPicture(Sprite(0, 0, 100, 100, brush), LeftRedRightBlue);
	}

	[TestMethod]
	public async Task When_Drawing_Surface_Is_Updated_Many_Times()
	{
		CompositionGraphicsDevice device = new(Compositor);
		var surface = device.CreateDrawingSurface2(new SizeInt32(100, 100), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
		var host = await Show(Sprite(0, 0, 100, 100, Compositor.CreateSurfaceBrush(surface)));

		// Shown after each update, so that all of them build on what was there before.
		for (var i = 0; i < 100; i++)
		{
			Rect cell = new(i % 10 * 10, i / 10 * 10, 10, 10);
			surface.BeginDraw(cell).DrawRect(cell, i % 10 < 5 ? Colors.Red : Colors.Blue);
			surface.EndDraw();
			await TestServices.WindowHelper.WaitForIdle();
		}

		AssertPicture(await UITestHelper.ScreenShot(host), LeftRedRightBlue);
	}

	[TestMethod]
	public async Task When_Images_Are_Drawn_At_Once()
	{
		// 4 x 4 pixels of red, of blue and of white.
		var pixels = new byte[12 * 4 * 4];
		for (var i = 0; i < pixels.Length; i += 4)
		{
			var color = (i / 4 % 12 / 4) switch { 0 => Colors.Red, 1 => Colors.Blue, _ => Colors.White };
			(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, color.A);
		}

		var factory = TestServices.WindowHelper.XamlRoot.VisualTree.RootElement.Visual.CompositionTarget.Renderer;
		using var texture = factory.CreateTexture(12, 4, pixels);
		CompositionGraphicsDevice device = new(Compositor);
		var surface = device.CreateDrawingSurface2(new SizeInt32(100, 100), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);
		Rect redAndBlue = new(0, 0, 8, 4), white = new(8, 0, 4, 4);
		var large = Matrix3x2.CreateScale(5);
		surface.BeginDraw().DrawImages(texture,
		[
			new(redAndBlue, large, Colors.White),
			new(redAndBlue, Matrix3x2.CreateScale(-5, 5) * Matrix3x2.CreateTranslation(100, 0), Colors.White),
			new(redAndBlue, large * Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(80, 40), Colors.White),
			new(white, large * Matrix3x2.CreateTranslation(-40, 40), Colors.Red),
			new(white, large * Matrix3x2.CreateTranslation(-20, 40), Colors.Blue),
			// Invisible, so it doesn't cover the red one.
			new(white, large * Matrix3x2.CreateTranslation(-40, 40), Color.FromArgb(0, 0, 0, 255)),
			new(white, large * Matrix3x2.CreateTranslation(-40, 80), Colors.Red),
			new(white, large * Matrix3x2.CreateTranslation(-40, 80), Colors.Blue),
		]);
		surface.EndDraw();

		await AssertPicture(Sprite(0, 0, 100, 100, Compositor.CreateSurfaceBrush(surface)), """
			##bb..bb##
			##bb..bb##
			..........
			..........
			##bb..##..
			##bb..##..
			......bb..
			......bb..
			bb........
			bb........
			""");
	}

	[TestMethod]
	public async Task When_Path_Comes_From_Another_Library()
	{
		using var square = GeometryFactory.Current.CreateRectangleGeometry(new Rect(30, 30, 40, 40));
		var shape = Compositor.CreateSpriteShape(Compositor.CreatePathGeometry(new CompositionPath(new ForeignGeometry(square))));
		shape.FillBrush = Compositor.CreateColorBrush(Colors.Red);
		var visual = Compositor.CreateShapeVisual();
		visual.Size = new(100, 100);
		visual.Shapes.Add(shape);

		await AssertPicture(visual, CenteredSquare);
	}

	private sealed class ForeignGeometry(IGeometry geometry) : IGeometrySource2D, IGeometryProvider
	{
		public IGeometry Geometry => geometry;
	}

	private static SpriteVisual Sprite(float x, float y, float width, float height, Color color)
		=> Sprite(x, y, width, height, Compositor.CreateColorBrush(color));

	private static SpriteVisual Sprite(float x, float y, float width, float height, CompositionBrush brush)
	{
		var sprite = Compositor.CreateSpriteVisual();
		sprite.Offset = new(x, y, 0);
		sprite.Size = new(width, height);
		sprite.Brush = brush;
		return sprite;
	}

	// 20 x 20, the left half red and the right half blue.
	private static CompositionSurfaceBrush TwoColorBrush()
	{
		var content = Compositor.CreateContainerVisual();
		content.Children.InsertAtTop(Sprite(0, 0, 10, 20, Colors.Red));
		content.Children.InsertAtTop(Sprite(10, 0, 10, 20, Colors.Blue));
		var surface = Compositor.CreateVisualSurface();
		surface.SourceVisual = content;
		surface.SourceSize = new(20, 20);
		return Compositor.CreateSurfaceBrush(surface);
	}

	private static void AddHalves(CompositionGradientBrush brush)
	{
		brush.ColorStops.Add(Compositor.CreateColorGradientStop(0, Colors.Red));
		brush.ColorStops.Add(Compositor.CreateColorGradientStop(0.5f, Colors.Red));
		brush.ColorStops.Add(Compositor.CreateColorGradientStop(0.5f, Colors.Blue));
		brush.ColorStops.Add(Compositor.CreateColorGradientStop(1, Colors.Blue));
	}

	private static async Task<Border> Show(Visual visual)
	{
		var host = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.White) };
		ElementCompositionPreview.SetElementChildVisual(host, visual);
		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(host);
		await TestServices.WindowHelper.WaitForIdle();
		return host;
	}

	private static async Task<RawBitmap> Render(Visual visual)
	{
		var host = await Show(visual);
		var bitmap = await UITestHelper.ScreenShot(host);
		ElementCompositionPreview.SetElementChildVisual(host, null);
		return bitmap;
	}

	private static async Task AssertPicture(Visual visual, string expected) => AssertPicture(await Render(visual), expected);

	private static void AssertPicture(RawBitmap bitmap, string expected)
	{
		StringBuilder actual = new();
		for (var y = 5; y < 100; y += 10)
		{
			for (var x = 5; x < 100; x += 10)
			{
				var color = bitmap.GetPixel(x, y);
				actual.Append(color == Colors.Red ? '#' : color == Colors.Blue ? 'b' : color == Colors.White ? '.' : '?');
			}

			actual.Append('\n');
		}

		var picture = actual.ToString().TrimEnd();
		Assert.AreEqual(expected.ReplaceLineEndings("\n"), picture, $"\nexpected\n{expected}\nactual\n{picture}\n");
	}
}
#endif
