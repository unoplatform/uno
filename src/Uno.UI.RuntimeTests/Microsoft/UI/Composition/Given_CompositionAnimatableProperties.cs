using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

// Regression for #27042: composition objects that documented properties as animatable, but didn't
// override Get/SetAnimatableProperty for them, silently ignored StartAnimation on those properties.
[TestClass]
[RunsOnUIThread]
// WinUI evaluates expressions in the compositor process, so the animated values aren't readable back.
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
public class Given_CompositionAnimatableProperties
{
	private static async Task<Compositor> GetCompositorAsync()
	{
		var anchor = new Border { Width = 1, Height = 1 };
		await UITestHelper.Load(anchor);
		return ElementCompositionPreview.GetElementVisual(anchor).Compositor;
	}

	private sealed class AnimationScope : IDisposable
	{
		private readonly Compositor _compositor;
		private readonly List<(CompositionObject target, string property)> _started = new();

		public AnimationScope(Compositor compositor) => _compositor = compositor;

		public void Start(CompositionObject target, string property, string expression)
		{
			target.StartAnimation(property, _compositor.CreateExpressionAnimation(expression));
			_started.Add((target, property));
		}

		public void Dispose()
		{
			foreach (var (target, property) in _started)
			{
				target.StopAnimation(property);
			}
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_ViewBox_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		using var scope = new AnimationScope(compositor);

		var viewBox = compositor.CreateViewBox();
		scope.Start(viewBox, "Size", "Vector2(240, 60)");
		scope.Start(viewBox, "Offset", "Vector2(5, 6)");
		scope.Start(viewBox, "HorizontalAlignmentRatio", "0.25");
		scope.Start(viewBox, "VerticalAlignmentRatio", "0.75");

		var subProperty = compositor.CreateViewBox();
		scope.Start(subProperty, "Size.X", "12");
		scope.Start(subProperty, "Offset.Y", "7");

		Assert.AreEqual(new Vector2(240, 60), viewBox.Size);
		Assert.AreEqual(new Vector2(5, 6), viewBox.Offset);
		Assert.AreEqual(0.25f, viewBox.HorizontalAlignmentRatio);
		Assert.AreEqual(0.75f, viewBox.VerticalAlignmentRatio);
		Assert.AreEqual(new Vector2(12, 0), subProperty.Size);
		Assert.AreEqual(new Vector2(0, 7), subProperty.Offset);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_InsetClip_Transform_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		using var scope = new AnimationScope(compositor);

		var clip = compositor.CreateInsetClip();
		scope.Start(clip, "AnchorPoint", "Vector2(1, 2)");
		scope.Start(clip, "CenterPoint", "Vector2(3, 4)");
		scope.Start(clip, "Offset", "Vector2(5, 6)");
		scope.Start(clip, "Scale", "Vector2(2, 3)");
		scope.Start(clip, "RotationAngle", "1.5");
		scope.Start(clip, "TransformMatrix", "Matrix3x2.CreateTranslation(Vector2(7, 8))");

		var degrees = compositor.CreateInsetClip();
		scope.Start(degrees, "RotationAngleInDegrees", "90");

		var subProperty = compositor.CreateInsetClip();
		scope.Start(subProperty, "Offset.X", "9");
		scope.Start(subProperty, "TransformMatrix.M32", "11");

		// The insets keep working alongside the inherited properties.
		scope.Start(clip, "LeftInset", "4");

		Assert.AreEqual(new Vector2(1, 2), clip.AnchorPoint);
		Assert.AreEqual(new Vector2(3, 4), clip.CenterPoint);
		Assert.AreEqual(new Vector2(5, 6), clip.Offset);
		Assert.AreEqual(new Vector2(2, 3), clip.Scale);
		Assert.AreEqual(1.5f, clip.RotationAngle);
		Assert.AreEqual(Matrix3x2.CreateTranslation(7, 8), clip.TransformMatrix);
		Assert.AreEqual(4f, clip.LeftInset);
		Assert.AreEqual(90f, degrees.RotationAngleInDegrees, 0.001f);
		Assert.AreEqual(new Vector2(9, 0), subProperty.Offset);
		Assert.AreEqual(new Matrix3x2(1, 0, 0, 1, 0, 11), subProperty.TransformMatrix);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_RectangleClip_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		using var scope = new AnimationScope(compositor);

		var clip = compositor.CreateRectangleClip();
		scope.Start(clip, "Left", "1");
		scope.Start(clip, "Top", "2");
		scope.Start(clip, "Right", "30");
		scope.Start(clip, "Bottom", "40");
		scope.Start(clip, "TopLeftRadius", "Vector2(1, 2)");
		scope.Start(clip, "TopRightRadius", "Vector2(3, 4)");
		scope.Start(clip, "BottomRightRadius", "Vector2(5, 6)");
		scope.Start(clip, "BottomLeftRadius", "Vector2(7, 8)");
		scope.Start(clip, "Offset", "Vector2(9, 10)");

		var subProperty = compositor.CreateRectangleClip();
		scope.Start(subProperty, "TopLeftRadius.X", "12");
		scope.Start(subProperty, "BottomLeftRadius.Y", "13");

		Assert.AreEqual(1f, clip.Left);
		Assert.AreEqual(2f, clip.Top);
		Assert.AreEqual(30f, clip.Right);
		Assert.AreEqual(40f, clip.Bottom);
		Assert.AreEqual(new Vector2(1, 2), clip.TopLeftRadius);
		Assert.AreEqual(new Vector2(3, 4), clip.TopRightRadius);
		Assert.AreEqual(new Vector2(5, 6), clip.BottomRightRadius);
		Assert.AreEqual(new Vector2(7, 8), clip.BottomLeftRadius);
		Assert.AreEqual(new Vector2(9, 10), clip.Offset);
		Assert.AreEqual(new Vector2(12, 0), subProperty.TopLeftRadius);
		Assert.AreEqual(new Vector2(0, 13), subProperty.BottomLeftRadius);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_SurfaceBrush_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		using var scope = new AnimationScope(compositor);

		var brush = compositor.CreateSurfaceBrush();
		scope.Start(brush, "AnchorPoint", "Vector2(1, 2)");
		scope.Start(brush, "CenterPoint", "Vector2(3, 4)");
		scope.Start(brush, "Offset", "Vector2(5, 6)");
		scope.Start(brush, "Scale", "Vector2(2, 3)");
		scope.Start(brush, "RotationAngle", "1.5");
		scope.Start(brush, "TransformMatrix", "Matrix3x2.CreateTranslation(Vector2(7, 8))");
		scope.Start(brush, "HorizontalAlignmentRatio", "0.25");
		scope.Start(brush, "VerticalAlignmentRatio", "0.75");

		var degrees = compositor.CreateSurfaceBrush();
		scope.Start(degrees, "RotationAngleInDegrees", "90");

		var subProperty = compositor.CreateSurfaceBrush();
		scope.Start(subProperty, "Offset.Y", "9");
		scope.Start(subProperty, "Scale.X", "4");

		Assert.AreEqual(new Vector2(1, 2), brush.AnchorPoint);
		Assert.AreEqual(new Vector2(3, 4), brush.CenterPoint);
		Assert.AreEqual(new Vector2(5, 6), brush.Offset);
		Assert.AreEqual(new Vector2(2, 3), brush.Scale);
		Assert.AreEqual(1.5f, brush.RotationAngle);
		Assert.AreEqual(Matrix3x2.CreateTranslation(7, 8), brush.TransformMatrix);
		Assert.AreEqual(0.25f, brush.HorizontalAlignmentRatio);
		Assert.AreEqual(0.75f, brush.VerticalAlignmentRatio);
		Assert.AreEqual(90f, degrees.RotationAngleInDegrees, 0.001f);
		Assert.AreEqual(9f, subProperty.Offset.Y);
		Assert.AreEqual(4f, subProperty.Scale.X);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_NineGridBrush_Animated_By_Expression()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();
		using var scope = new AnimationScope(compositor);

		var brush = compositor.CreateNineGridBrush();
		scope.Start(brush, "LeftInset", "1");
		scope.Start(brush, "TopInset", "2");
		scope.Start(brush, "RightInset", "3");
		scope.Start(brush, "BottomInset", "4");
		scope.Start(brush, "LeftInsetScale", "5");
		scope.Start(brush, "TopInsetScale", "6");
		scope.Start(brush, "RightInsetScale", "7");
		scope.Start(brush, "BottomInsetScale", "8");

		Assert.AreEqual(1f, brush.LeftInset);
		Assert.AreEqual(2f, brush.TopInset);
		Assert.AreEqual(3f, brush.RightInset);
		Assert.AreEqual(4f, brush.BottomInset);
		Assert.AreEqual(5f, brush.LeftInsetScale);
		Assert.AreEqual(6f, brush.TopInsetScale);
		Assert.AreEqual(7f, brush.RightInsetScale);
		Assert.AreEqual(8f, brush.BottomInsetScale);
	}

	// The tests below cover the read side (GetAnimatableProperty): an expression reading the property
	// from a reference parameter, and a keyframe animation without a 0% keyframe, which starts from
	// the property's current value.
	private static float ReadScalar(Compositor compositor, CompositionObject source, string expression)
	{
		var result = compositor.CreatePropertySet();
		result.InsertScalar("Result", 0);
		var animation = compositor.CreateExpressionAnimation(expression);
		animation.SetReferenceParameter("src", source);
		result.StartAnimation("Result", animation);

		try
		{
			result.TryGetScalar("Result", out var value);
			return value;
		}
		finally
		{
			result.StopAnimation("Result");
		}
	}

	private static Vector2 ReadVector2(Compositor compositor, CompositionObject source, string expression)
	{
		var result = compositor.CreatePropertySet();
		result.InsertVector2("Result", Vector2.Zero);
		var animation = compositor.CreateExpressionAnimation(expression);
		animation.SetReferenceParameter("src", source);
		result.StartAnimation("Result", animation);

		try
		{
			result.TryGetVector2("Result", out var value);
			return value;
		}
		finally
		{
			result.StopAnimation("Result");
		}
	}

	private static Matrix3x2 ReadMatrix3x2(Compositor compositor, CompositionObject source, string expression)
	{
		var result = compositor.CreatePropertySet();
		result.InsertMatrix3x2("Result", Matrix3x2.Identity);
		var animation = compositor.CreateExpressionAnimation(expression);
		animation.SetReferenceParameter("src", source);
		result.StartAnimation("Result", animation);

		try
		{
			result.TryGetMatrix3x2("Result", out var value);
			return value;
		}
		finally
		{
			result.StopAnimation("Result");
		}
	}

	// The animation target is a sub-property when "property" contains a dot (e.g. "Size.X").
	private static void AssertStartsFromCurrentScalar(Compositor compositor, CompositionObject target, string property, Func<float> read)
	{
		var expected = read();
		var animation = compositor.CreateScalarKeyFrameAnimation();
		animation.InsertKeyFrame(1f, expected + 100);
		animation.Duration = TimeSpan.FromMinutes(1);
		target.StartAnimation(property, animation);

		try
		{
			Assert.AreEqual(expected, read());
		}
		finally
		{
			target.StopAnimation(property);
		}
	}

	private static void AssertStartsFromCurrentVector2(Compositor compositor, CompositionObject target, string property, Func<Vector2> read)
	{
		var expected = read();
		var animation = compositor.CreateVector2KeyFrameAnimation();
		animation.InsertKeyFrame(1f, expected + new Vector2(100, 100));
		animation.Duration = TimeSpan.FromMinutes(1);
		target.StartAnimation(property, animation);

		try
		{
			Assert.AreEqual(expected, read());
		}
		finally
		{
			target.StopAnimation(property);
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_ViewBox_Read_By_Expression_And_KeyFrame()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var viewBox = compositor.CreateViewBox();
		viewBox.Size = new Vector2(30, 40);
		viewBox.Offset = new Vector2(5, 6);
		viewBox.HorizontalAlignmentRatio = 0.25f;
		viewBox.VerticalAlignmentRatio = 0.75f;

		Assert.AreEqual(new Vector2(30, 40), ReadVector2(compositor, viewBox, "src.Size"));
		Assert.AreEqual(new Vector2(5, 6), ReadVector2(compositor, viewBox, "src.Offset"));
		Assert.AreEqual(0.25f, ReadScalar(compositor, viewBox, "src.HorizontalAlignmentRatio"));
		Assert.AreEqual(0.75f, ReadScalar(compositor, viewBox, "src.VerticalAlignmentRatio"));
		Assert.AreEqual(40f, ReadScalar(compositor, viewBox, "src.Size.Y"));

		AssertStartsFromCurrentVector2(compositor, viewBox, "Offset", () => viewBox.Offset);
		AssertStartsFromCurrentScalar(compositor, viewBox, "Size.Y", () => viewBox.Size.Y);
		AssertStartsFromCurrentScalar(compositor, viewBox, "VerticalAlignmentRatio", () => viewBox.VerticalAlignmentRatio);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_InsetClip_Transform_Read_By_Expression_And_KeyFrame()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var clip = compositor.CreateInsetClip();
		clip.AnchorPoint = new Vector2(1, 2);
		clip.CenterPoint = new Vector2(3, 4);
		clip.Offset = new Vector2(5, 6);
		clip.Scale = new Vector2(2, 3);
		clip.RotationAngle = 1.5f;
		clip.TransformMatrix = new Matrix3x2(1, 2, 3, 4, 7, 8);

		Assert.AreEqual(new Vector2(1, 2), ReadVector2(compositor, clip, "src.AnchorPoint"));
		Assert.AreEqual(new Vector2(3, 4), ReadVector2(compositor, clip, "src.CenterPoint"));
		Assert.AreEqual(new Vector2(5, 6), ReadVector2(compositor, clip, "src.Offset"));
		Assert.AreEqual(new Vector2(2, 3), ReadVector2(compositor, clip, "src.Scale"));
		Assert.AreEqual(1.5f, ReadScalar(compositor, clip, "src.RotationAngle"));
		Assert.AreEqual(clip.RotationAngleInDegrees, ReadScalar(compositor, clip, "src.RotationAngleInDegrees"), 0.001f);
		Assert.AreEqual(new Matrix3x2(1, 2, 3, 4, 7, 8), ReadMatrix3x2(compositor, clip, "src.TransformMatrix"));
		Assert.AreEqual(8f, ReadScalar(compositor, clip, "src.TransformMatrix.M32"));
		Assert.AreEqual(3f, ReadScalar(compositor, clip, "src.Scale.Y"));

		AssertStartsFromCurrentVector2(compositor, clip, "Offset", () => clip.Offset);
		AssertStartsFromCurrentScalar(compositor, clip, "Scale.Y", () => clip.Scale.Y);
		AssertStartsFromCurrentScalar(compositor, clip, "RotationAngle", () => clip.RotationAngle);
		AssertStartsFromCurrentScalar(compositor, clip, "TransformMatrix.M32", () => clip.TransformMatrix.M32);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_RectangleClip_Read_By_Expression_And_KeyFrame()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var clip = compositor.CreateRectangleClip();
		clip.Left = 1;
		clip.Top = 2;
		clip.Right = 30;
		clip.Bottom = 40;
		clip.TopLeftRadius = new Vector2(1, 2);
		clip.TopRightRadius = new Vector2(3, 4);
		clip.BottomRightRadius = new Vector2(5, 6);
		clip.BottomLeftRadius = new Vector2(7, 8);
		clip.Offset = new Vector2(9, 10);

		Assert.AreEqual(1f, ReadScalar(compositor, clip, "src.Left"));
		Assert.AreEqual(2f, ReadScalar(compositor, clip, "src.Top"));
		Assert.AreEqual(30f, ReadScalar(compositor, clip, "src.Right"));
		Assert.AreEqual(40f, ReadScalar(compositor, clip, "src.Bottom"));
		Assert.AreEqual(new Vector2(1, 2), ReadVector2(compositor, clip, "src.TopLeftRadius"));
		Assert.AreEqual(new Vector2(3, 4), ReadVector2(compositor, clip, "src.TopRightRadius"));
		Assert.AreEqual(new Vector2(5, 6), ReadVector2(compositor, clip, "src.BottomRightRadius"));
		Assert.AreEqual(new Vector2(7, 8), ReadVector2(compositor, clip, "src.BottomLeftRadius"));
		Assert.AreEqual(8f, ReadScalar(compositor, clip, "src.BottomLeftRadius.Y"));
		// Inherited from CompositionClip.
		Assert.AreEqual(new Vector2(9, 10), ReadVector2(compositor, clip, "src.Offset"));

		AssertStartsFromCurrentScalar(compositor, clip, "Right", () => clip.Right);
		AssertStartsFromCurrentVector2(compositor, clip, "TopRightRadius", () => clip.TopRightRadius);
		AssertStartsFromCurrentScalar(compositor, clip, "BottomLeftRadius.Y", () => clip.BottomLeftRadius.Y);
		AssertStartsFromCurrentVector2(compositor, clip, "Offset", () => clip.Offset);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_SurfaceBrush_Read_By_Expression_And_KeyFrame()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var brush = compositor.CreateSurfaceBrush();
		brush.AnchorPoint = new Vector2(1, 2);
		brush.CenterPoint = new Vector2(3, 4);
		brush.Offset = new Vector2(5, 6);
		brush.Scale = new Vector2(2, 3);
		brush.RotationAngle = 1.5f;
		brush.TransformMatrix = new Matrix3x2(1, 2, 3, 4, 7, 8);
		brush.HorizontalAlignmentRatio = 0.25f;
		brush.VerticalAlignmentRatio = 0.75f;

		Assert.AreEqual(new Vector2(1, 2), ReadVector2(compositor, brush, "src.AnchorPoint"));
		Assert.AreEqual(new Vector2(3, 4), ReadVector2(compositor, brush, "src.CenterPoint"));
		Assert.AreEqual(new Vector2(5, 6), ReadVector2(compositor, brush, "src.Offset"));
		Assert.AreEqual(new Vector2(2, 3), ReadVector2(compositor, brush, "src.Scale"));
		Assert.AreEqual(1.5f, ReadScalar(compositor, brush, "src.RotationAngle"));
		Assert.AreEqual(brush.RotationAngleInDegrees, ReadScalar(compositor, brush, "src.RotationAngleInDegrees"), 0.001f);
		Assert.AreEqual(new Matrix3x2(1, 2, 3, 4, 7, 8), ReadMatrix3x2(compositor, brush, "src.TransformMatrix"));
		Assert.AreEqual(8f, ReadScalar(compositor, brush, "src.TransformMatrix.M32"));
		Assert.AreEqual(0.25f, ReadScalar(compositor, brush, "src.HorizontalAlignmentRatio"));
		Assert.AreEqual(0.75f, ReadScalar(compositor, brush, "src.VerticalAlignmentRatio"));
		Assert.AreEqual(6f, ReadScalar(compositor, brush, "src.Offset.Y"));

		AssertStartsFromCurrentVector2(compositor, brush, "Scale", () => brush.Scale);
		AssertStartsFromCurrentScalar(compositor, brush, "Offset.Y", () => brush.Offset.Y);
		AssertStartsFromCurrentScalar(compositor, brush, "HorizontalAlignmentRatio", () => brush.HorizontalAlignmentRatio);
		AssertStartsFromCurrentScalar(compositor, brush, "TransformMatrix.M32", () => brush.TransformMatrix.M32);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27042")]
	public async Task When_NineGridBrush_Read_By_Expression_And_KeyFrame()
	{
		using var resetWindowContent = UITestHelper.ResetWindowContent();
		var compositor = await GetCompositorAsync();

		var brush = compositor.CreateNineGridBrush();
		brush.LeftInset = 1;
		brush.TopInset = 2;
		brush.RightInset = 3;
		brush.BottomInset = 4;
		brush.LeftInsetScale = 5;
		brush.TopInsetScale = 6;
		brush.RightInsetScale = 7;
		brush.BottomInsetScale = 8;

		Assert.AreEqual(1f, ReadScalar(compositor, brush, "src.LeftInset"));
		Assert.AreEqual(2f, ReadScalar(compositor, brush, "src.TopInset"));
		Assert.AreEqual(3f, ReadScalar(compositor, brush, "src.RightInset"));
		Assert.AreEqual(4f, ReadScalar(compositor, brush, "src.BottomInset"));
		Assert.AreEqual(5f, ReadScalar(compositor, brush, "src.LeftInsetScale"));
		Assert.AreEqual(6f, ReadScalar(compositor, brush, "src.TopInsetScale"));
		Assert.AreEqual(7f, ReadScalar(compositor, brush, "src.RightInsetScale"));
		Assert.AreEqual(8f, ReadScalar(compositor, brush, "src.BottomInsetScale"));

		AssertStartsFromCurrentScalar(compositor, brush, "LeftInset", () => brush.LeftInset);
		AssertStartsFromCurrentScalar(compositor, brush, "BottomInsetScale", () => brush.BottomInsetScale);
	}
}
