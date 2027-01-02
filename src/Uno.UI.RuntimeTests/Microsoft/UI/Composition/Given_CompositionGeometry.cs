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

[TestClass]
[RunsOnUIThread]
public class Given_CompositionGeometry
{
	// WinUI doesn't expose Compositor.GetSharedCompositor; load a throwaway Border and pull the
	// compositor off its visual so these tests also compile and run against native WinUI.
	private static async Task<Compositor> GetCompositorAsync()
	{
		var anchor = new Border { Width = 1, Height = 1 };
		await UITestHelper.Load(anchor);
		return ElementCompositionPreview.GetElementVisual(anchor).Compositor;
	}

	// Regression for a crash surfaced by LottieGen-generated output (fireworks): a shape's Offset is
	// bound to an expression referencing the geometry's own Size — "my.Position-(my.Size/Vector2(2,2))".
	// CompositionRectangleGeometry did not expose Size/Offset as animatable properties, so evaluating
	// the expression threw "Unable to get property 'Size'".
	[TestMethod]
	// WinUI evaluates expressions in the compositor process, so the animated Offset isn't readable back.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Rectangle_Size_Referenced_By_Expression()
	{
		var compositor = await GetCompositorAsync();
		var rectangle = compositor.CreateRectangleGeometry();
		rectangle.Size = new Vector2(40, 20);

		var animation = compositor.CreateExpressionAnimation("my.Size / Vector2(2, 2)");
		animation.SetReferenceParameter("my", rectangle);
		rectangle.StartAnimation("Offset", animation);

		try
		{
			Assert.AreEqual(new Vector2(20, 10), rectangle.Offset);

			// Changing Size re-evaluates the expression bound to Offset.
			rectangle.Size = new Vector2(80, 40);
			Assert.AreEqual(new Vector2(40, 20), rectangle.Offset);
		}
		finally
		{
			rectangle.StopAnimation("Offset");
		}
	}

	// Shimmer (Windows Community Toolkit Labs) sizes its rounded shape from the host visual: "host.Size".
	[TestMethod]
	public async Task When_RoundedRectangle_Size_Animated_Then_Shape_Is_Drawn()
	{
		var host = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		await UITestHelper.Load(root);

		var hostVisual = ElementCompositionPreview.GetElementVisual(host);
		var compositor = hostVisual.Compositor;
		var geometry = compositor.CreateRoundedRectangleGeometry();
		geometry.CornerRadius = new Vector2(4);
		var shape = compositor.CreateSpriteShape(geometry);
		shape.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Red);
		var shapeVisual = compositor.CreateShapeVisual();
		shapeVisual.Size = new Vector2(100, 60);
		shapeVisual.Shapes.Add(shape);
		ElementCompositionPreview.SetElementChildVisual(host, shapeVisual);

		var size = compositor.CreateExpressionAnimation("host.Size");
		size.SetReferenceParameter("host", hostVisual);
		geometry.StartAnimation("Size", size);
		await UITestHelper.WaitForIdle();

		var screenshot = await UITestHelper.ScreenShot(root);
		ImageAssert.HasColorAt(screenshot, 50, 30, Microsoft.UI.Colors.Red, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 92, 30, Microsoft.UI.Colors.Red, tolerance: 10);
	}

	[TestMethod]
	// WinUI evaluates expressions in the compositor process, so the animated Offset isn't readable back.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RoundedRectangle_Properties_Referenced_By_Expression()
	{
		var compositor = await GetCompositorAsync();
		var rounded = compositor.CreateRoundedRectangleGeometry();
		rounded.Size = new Vector2(40, 20);
		rounded.CornerRadius = new Vector2(4, 4);

		var animation = compositor.CreateExpressionAnimation("my.Size / Vector2(2, 2) + my.CornerRadius");
		animation.SetReferenceParameter("my", rounded);
		rounded.StartAnimation("Offset", animation);

		try
		{
			Assert.AreEqual(new Vector2(24, 14), rounded.Offset);

			rounded.Size = new Vector2(80, 40);
			Assert.AreEqual(new Vector2(44, 24), rounded.Offset);
		}
		finally
		{
			rounded.StopAnimation("Offset");
		}
	}

	// Regression for #27042: CompositionRoundedRectangleGeometry and CompositionLineGeometry didn't
	// expose their Vector2 properties as animatable, so animating them was silently ignored.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	// WinUI evaluates expressions in the compositor process, so the animated values aren't readable back.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RoundedRectangle_And_Line_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var rounded = compositor.CreateRoundedRectangleGeometry();
		rounded.StartAnimation("Size", compositor.CreateExpressionAnimation("Vector2(240, 60)"));
		rounded.StartAnimation("Offset", compositor.CreateExpressionAnimation("Vector2(5, 6)"));
		rounded.StartAnimation("CornerRadius", compositor.CreateExpressionAnimation("Vector2(40, 40)"));

		var subProperty = compositor.CreateRoundedRectangleGeometry();
		subProperty.StartAnimation("CornerRadius.X", compositor.CreateExpressionAnimation("12"));

		var line = compositor.CreateLineGeometry();
		line.StartAnimation("Start", compositor.CreateExpressionAnimation("Vector2(1, 2)"));
		line.StartAnimation("End", compositor.CreateExpressionAnimation("Vector2(3, 4)"));

		try
		{
			Assert.AreEqual(new Vector2(240, 60), rounded.Size);
			Assert.AreEqual(new Vector2(5, 6), rounded.Offset);
			Assert.AreEqual(new Vector2(40, 40), rounded.CornerRadius);
			Assert.AreEqual(new Vector2(12, 0), subProperty.CornerRadius);
			Assert.AreEqual(new Vector2(1, 2), line.Start);
			Assert.AreEqual(new Vector2(3, 4), line.End);
		}
		finally
		{
			rounded.StopAnimation("Size");
			rounded.StopAnimation("Offset");
			rounded.StopAnimation("CornerRadius");
			subProperty.StopAnimation("CornerRadius.X");
			line.StopAnimation("Start");
			line.StopAnimation("End");
		}
	}

	// Same regression, read side: expressions referencing these geometries must be able to read
	// their properties (GetAnimatableProperty), not only write them.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	// WinUI evaluates expressions in the compositor process, so the animated values aren't readable back.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RoundedRectangle_And_Line_Referenced_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var rounded = compositor.CreateRoundedRectangleGeometry();
		rounded.Size = new Vector2(40, 20);
		rounded.Offset = new Vector2(5, 6);
		rounded.CornerRadius = new Vector2(7, 8);

		var line = compositor.CreateLineGeometry();
		line.Start = new Vector2(1, 2);
		line.End = new Vector2(3, 4);

		// Each target is bound to expressions reading properties of a geometry under test.
		var fromRounded = compositor.CreateRectangleGeometry();
		var fromRoundedCorners = compositor.CreateRectangleGeometry();
		var fromLine = compositor.CreateRectangleGeometry();

		void Bind(CompositionRectangleGeometry target, string property, string expression, CompositionObject source)
		{
			var animation = compositor.CreateExpressionAnimation(expression);
			animation.SetReferenceParameter("my", source);
			target.StartAnimation(property, animation);
		}

		Bind(fromRounded, "Size", "my.Size", rounded);
		Bind(fromRounded, "Offset", "my.Offset", rounded);
		Bind(fromRoundedCorners, "Size", "my.CornerRadius", rounded);
		// Nested member access on a property read.
		Bind(fromRoundedCorners, "Offset", "Vector2(my.Size.X, my.CornerRadius.Y)", rounded);
		Bind(fromLine, "Size", "my.Start", line);
		Bind(fromLine, "Offset", "my.End", line);

		try
		{
			Assert.AreEqual(new Vector2(40, 20), fromRounded.Size);
			Assert.AreEqual(new Vector2(5, 6), fromRounded.Offset);
			Assert.AreEqual(new Vector2(7, 8), fromRoundedCorners.Size);
			Assert.AreEqual(new Vector2(40, 8), fromRoundedCorners.Offset);
			Assert.AreEqual(new Vector2(1, 2), fromLine.Size);
			Assert.AreEqual(new Vector2(3, 4), fromLine.Offset);

			// Changing a source property re-evaluates the bound expressions.
			rounded.Size = new Vector2(80, 40);
			rounded.CornerRadius = new Vector2(9, 10);
			line.Start = new Vector2(11, 12);
			Assert.AreEqual(new Vector2(80, 40), fromRounded.Size);
			Assert.AreEqual(new Vector2(9, 10), fromRoundedCorners.Size);
			Assert.AreEqual(new Vector2(80, 10), fromRoundedCorners.Offset);
			Assert.AreEqual(new Vector2(11, 12), fromLine.Size);
		}
		finally
		{
			fromRounded.StopAnimation("Size");
			fromRounded.StopAnimation("Offset");
			fromRoundedCorners.StopAnimation("Size");
			fromRoundedCorners.StopAnimation("Offset");
			fromLine.StopAnimation("Size");
			fromLine.StopAnimation("Offset");
		}
	}

	// Regression: CompositionSpriteShape.StrokeDashArray returned null until assigned, so
	// LottieGen output doing `shape.StrokeDashArray.Add(...)` threw a NullReferenceException.
	// WinUI returns a live, mutable collection.
	[TestMethod]
	public async Task When_StrokeDashArray_Is_Non_Null_And_Mutable()
	{
		var compositor = await GetCompositorAsync();
		var shape = compositor.CreateSpriteShape();

		Assert.IsNotNull(shape.StrokeDashArray);

		shape.StrokeDashArray.Add(2f);
		shape.StrokeDashArray.Add(10f);
		Assert.AreEqual(2, shape.StrokeDashArray.Count);
	}

	// The docs say TrimEnd defaults to 0, but WinUI reports (and renders) 1: an untrimmed geometry.
	[TestMethod]
	public async Task When_Default_Trim_Values()
	{
		var compositor = await GetCompositorAsync();
		var ellipse = compositor.CreateEllipseGeometry();

		Assert.AreEqual(0f, ellipse.TrimStart);
		Assert.AreEqual(1f, ellipse.TrimEnd);
		Assert.AreEqual(0f, ellipse.TrimOffset);
	}

	// A zero-length trim window draws nothing; TrimEnd = 0 must not read as "untrimmed".
	[TestMethod]
	[DataRow(0f, 0f, 0f)]
	[DataRow(0.3f, 0.3f, 0f)]
	[DataRow(0f, 0f, 0.25f)]
	public async Task When_Trim_Window_Is_Empty_Then_Nothing_Drawn(float trimStart, float trimEnd, float trimOffset)
	{
		var screenshot = await RenderStrokedEllipse(e =>
		{
			e.TrimStart = trimStart;
			e.TrimEnd = trimEnd;
			e.TrimOffset = trimOffset;
		});

		ImageAssert.DoesNotHaveColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, 100, 100), Microsoft.UI.Colors.Red, tolerance: 100);
	}

	// With TrimEnd left at its default (1), TrimStart = 0.5 keeps the second half: 6 o'clock clockwise to 12.
	[TestMethod]
	public async Task When_Only_TrimStart_Set_Then_Draws_To_End()
	{
		var screenshot = await RenderStrokedEllipse(e => e.TrimStart = 0.5f);

		ImageAssert.HasColorAt(screenshot, 10, 50, Microsoft.UI.Colors.Red, tolerance: 30);
		ImageAssert.HasColorAt(screenshot, 90, 50, Microsoft.UI.Colors.White, tolerance: 30);
	}

	// WinUI wraps a window whose start is past its end through the path origin, even without TrimOffset.
	[TestMethod]
	public async Task When_TrimStart_Greater_Than_TrimEnd_Then_Wraps()
	{
		var screenshot = await RenderStrokedEllipse(e =>
		{
			e.TrimStart = 0.9f;
			e.TrimEnd = 0.1f;
		});

		ImageAssert.HasColorAt(screenshot, 50, 10, Microsoft.UI.Colors.Red, tolerance: 30);
		ImageAssert.HasColorAt(screenshot, 50, 90, Microsoft.UI.Colors.White, tolerance: 30);
	}

	[TestMethod]
	[DataRow(-0.1f, 1f)]
	[DataRow(0f, 1.2f)]
	public async Task When_Trim_Out_Of_Range_Then_Throws(float trimStart, float trimEnd)
	{
		var compositor = await GetCompositorAsync();
		var ellipse = compositor.CreateEllipseGeometry();

		Assert.ThrowsExactly<ArgumentException>(() =>
		{
			ellipse.TrimStart = trimStart;
			ellipse.TrimEnd = trimEnd;
		});
	}

	private static async Task<RawBitmap> RenderStrokedEllipse(Action<CompositionEllipseGeometry> configure)
	{
		var compositor = await GetCompositorAsync();
		var ellipse = compositor.CreateEllipseGeometry();
		ellipse.Center = new Vector2(50, 50);
		ellipse.Radius = new Vector2(40, 40);
		configure(ellipse);

		var shape = compositor.CreateSpriteShape(ellipse);
		shape.StrokeThickness = 8f;
		shape.StrokeBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.Red);

		var shapeVisual = compositor.CreateShapeVisual();
		shapeVisual.Shapes.Add(shape);
		shapeVisual.Size = new Vector2(100, 100);

		var host = new Border
		{
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.White),
		};
		ElementCompositionPreview.SetElementChildVisual(host, shapeVisual);

		await UITestHelper.Load(host);
		await UITestHelper.WaitForIdle();
		return await UITestHelper.ScreenShot(host);
	}
}
