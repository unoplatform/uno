#nullable enable

#if UNO_DRAWING_SKIA
using System;
using System.Numerics;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_SkiaDrawingFactory
{
	private const int Size = 20;

	private static readonly Color Red = Color.FromArgb(255, 255, 0, 0);
	private static readonly Color Blue = Color.FromArgb(255, 0, 0, 255);
	private static readonly SKColor Background = new(0, 128, 0);

	public enum GradientKind
	{
		Linear,
		Radial,
		RadialWithOffsetOrigin,
	}

	[TestMethod]
	[DataRow(GradientKind.Linear)]
	[DataRow(GradientKind.Radial)]
	[DataRow(GradientKind.RadialWithOffsetOrigin)]
	public void When_Gradient_Has_No_Stops_Then_Nothing_Is_Drawn(GradientKind kind)
		=> AssertCenter(DrawGradient(kind, Array.Empty<Color>(), Array.Empty<float>(), Matrix3x2.Identity), Background);

	[TestMethod]
	[DataRow(GradientKind.Linear)]
	[DataRow(GradientKind.Radial)]
	[DataRow(GradientKind.RadialWithOffsetOrigin)]
	public void When_Gradient_Has_One_Stop_Then_Its_Color_Fills(GradientKind kind)
		=> AssertCenter(DrawGradient(kind, new[] { Red }, new[] { 0.25f }, Matrix3x2.Identity), SKColors.Red);

	[TestMethod]
	[DataRow(GradientKind.Linear)]
	[DataRow(GradientKind.Radial)]
	[DataRow(GradientKind.RadialWithOffsetOrigin)]
	public void When_Gradient_Local_Matrix_Is_Singular_Then_Nothing_Is_Drawn(GradientKind kind)
		=> AssertCenter(DrawGradient(kind, new[] { Red, Blue }, new[] { 0f, 1f }, Matrix3x2.CreateScale(0, 1)), Background);

	[TestMethod]
	[DataRow(GradientKind.Linear)]
	[DataRow(GradientKind.Radial)]
	[DataRow(GradientKind.RadialWithOffsetOrigin)]
	public void When_Gradient_Has_One_Stop_And_Local_Matrix_Is_Singular_Then_Nothing_Is_Drawn(GradientKind kind)
		=> AssertCenter(DrawGradient(kind, new[] { Red }, new[] { 0.25f }, Matrix3x2.CreateScale(0, 1)), Background);

	[TestMethod]
	[DataRow(GradientKind.Linear)]
	[DataRow(GradientKind.Radial)]
	[DataRow(GradientKind.RadialWithOffsetOrigin)]
	public void When_Gradient_Point_Is_NaN_Then_Nothing_Is_Drawn(GradientKind kind)
		=> AssertCenter(DrawGradient(kind, new[] { Red, Blue }, new[] { 0f, 1f }, Matrix3x2.Identity, nanPoint: true), Background);

	[TestMethod]
	public void When_Color_Matrix_Is_Not_Finite_Then_Colors_Are_Kept()
	{
		var matrix = new float[20];
		matrix[0] = float.NaN;
		matrix[6] = matrix[12] = matrix[18] = 1;

		using var surface = CreateSurface();
		using var factory = new SkiaDrawingFactory();
		var session = new SkiaDrawingSession(surface.Canvas, factory);
		using (var filter = factory.CreateColorMatrixColorFilter(matrix))
		{
			var count = session.Save();
			session.SaveLayer(filter);
			session.DrawRect(new Rect(0, 0, Size, Size), Red);
			session.RestoreToCount(count);
		}

		AssertCenter(ReadCenter(surface), SKColors.Red);
	}

	[TestMethod]
	public void When_Effect_Color_Matrix_Is_Not_Finite_Then_Colors_Are_Kept()
	{
		var matrix = new float[20];
		matrix[0] = float.NaN;
		matrix[6] = matrix[12] = matrix[18] = 1;

		AssertCenter(DrawEffect(new ColorMatrixEffectNode(new ColorInput(Red), matrix)), SKColors.Red);
	}

	[TestMethod]
	public void When_CrossFade_Weight_Is_NaN_Then_It_Is_Treated_As_Zero()
		=> AssertCenter(DrawEffect(new CrossFadeEffectNode(new ColorInput(Blue), new ColorInput(Red), float.NaN)), SKColors.Red);

	[TestMethod]
	[DataRow(0f, 0f, 0f)]
	[DataRow(0f, 0f, -1f)]
	[DataRow(0f, 0f, float.NaN)]
	[DataRow(0f, 0f, float.PositiveInfinity)]
	[DataRow(float.NaN, float.NaN, 1f)]
	[DataRow(float.PositiveInfinity, 0f, 1f)]
	public void When_Drop_Shadow_Input_Is_Degenerate_Then_The_Shadow_Still_Draws(float dx, float dy, float sigma)
	{
		using var surface = CreateSurface();
		using var factory = new SkiaDrawingFactory();
		var session = new SkiaDrawingSession(surface.Canvas, factory);
		using (var filter = factory.CreateDropShadowFilter(dx, dy, sigma, sigma, Red))
		{
			// The red tint turns the white square's shadow red; a shadow that lost its tint stays white.
			var count = session.Save();
			session.SaveLayer(filter);
			session.DrawRect(new Rect(5, 5, 10, 10), Color.FromArgb(255, 255, 255, 255));
			session.RestoreToCount(count);
		}

		AssertCenter(ReadCenter(surface), SKColors.Red);
	}

	[TestMethod]
	public void When_Drop_Shadow_Offset_And_Blur_Are_Negative_Then_The_Shadow_Is_Up_And_To_The_Left()
	{
		using var surface = CreateSurface();
		using var factory = new SkiaDrawingFactory();
		var session = new SkiaDrawingSession(surface.Canvas, factory);
		using (var filter = factory.CreateDropShadowFilter(-7, -7, -1, -1, Red))
		{
			// The square starts right of and below the center, so only its shadow, from (5, 5), covers it.
			var count = session.Save();
			session.SaveLayer(filter);
			session.DrawRect(new Rect(12, 12, 8, 8), Color.FromArgb(255, 255, 255, 255));
			session.RestoreToCount(count);
		}

		AssertCenter(ReadCenter(surface), SKColors.Red);
	}

	private static SKColor DrawEffect(EffectNode node)
	{
		using var surface = CreateSurface();
		using var factory = new SkiaDrawingFactory();
		var session = new SkiaDrawingSession(surface.Canvas, factory);
		using (var filter = factory.CreateEffectFilter(node, new Rect(0, 0, Size, Size)))
		{
			Assert.IsNotNull(filter, "The effect graph should be realized.");
			var count = session.Save();
			session.SaveLayer(filter);
			session.RestoreToCount(count);
		}

		return ReadCenter(surface);
	}

	private static SKColor DrawGradient(GradientKind kind, Color[] colors, float[] positions, Matrix3x2 localMatrix, bool nanPoint = false)
	{
		using var surface = CreateSurface();
		using var factory = new SkiaDrawingFactory();
		var session = new SkiaDrawingSession(surface.Canvas, factory);

		var center = new Vector2(Size / 2f, Size / 2f);
		var nan = new Vector2(float.NaN, Size / 2f);
		using (var shader = kind switch
		{
			GradientKind.Linear => factory.CreateLinearGradientShader(
				nanPoint ? nan : Vector2.Zero, new Vector2(Size, 0), colors, positions, GradientTileMode.Clamp, localMatrix),
			GradientKind.Radial => factory.CreateRadialGradientShader(
				nanPoint ? nan : center, nanPoint ? nan : center, Size / 2f, Size / 2f, colors, positions, GradientTileMode.Clamp, localMatrix),
			_ => factory.CreateRadialGradientShader(
				center, nanPoint ? nan : new Vector2(Size / 4f, Size / 2f), Size / 2f, Size / 2f, colors, positions, GradientTileMode.Clamp, localMatrix),
		})
		{
			session.DrawRect(new Rect(0, 0, Size, Size), shader);
		}

		return ReadCenter(surface);
	}

	private static SKSurface CreateSurface()
	{
		var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul));
		surface.Canvas.Clear(Background);
		return surface;
	}

	private static SKColor ReadCenter(SKSurface surface)
	{
		surface.Canvas.Flush();
		using var pixmap = surface.PeekPixels();
		return pixmap.GetPixelColor(Size / 2, Size / 2);
	}

	private static void AssertCenter(SKColor actual, SKColor expected)
		=> Assert.AreEqual(expected, actual, $"Expected {expected} at the center, got {actual}.");
}
#endif
