#if HAS_UNO
using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_ThemeGeneratedTimeline
{
	[TestMethod]
	public async Task When_Begin_New_Then_Stop_Old_Hands_Off_Current_Value()
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		// Both run so slowly that the frames in between hardly change the value.
		var a = CreateStoryboard(target, (TimeSpan.FromMinutes(20), 0.2));
		a.Begin();
		TimeManager.Instance.TickNewTimelines();
		a.SeekAlignedToLastTick(TimeSpan.FromMinutes(10));
		await AnimationTestHelper.WaitForFrames();

		var midValue = target.Opacity;
		Assert.AreEqual(0.6, midValue, 0.05, "A should be mid-run");

		// No explicit From: B starts from the current animated value.
		var b = CreateStoryboard(target, (TimeSpan.FromMinutes(20), 0.2));
		b.Begin();
		TimeManager.Instance.TickNewTimelines();
		a.Stop();

		// Before the next animator tick, the slot still holds the hand-off value.
		Assert.AreEqual(midValue, target.Opacity, 0.05, "Opacity snapped right after the hand-off");

		var bitmap = new RenderTargetBitmap();
		await bitmap.RenderAsync(root);
		var pixels = await RawBitmap.From(bitmap, root);
		var center = pixels.GetPixel(pixels.Width / 2, pixels.Height / 2);

		// Black over white: R = 255 * (1 - opacity). A snap to 1 renders black.
		var renderedOpacity = 1 - center.R / 255.0;
		Assert.AreEqual(midValue, renderedOpacity, 0.15, $"Rendered opacity {renderedOpacity} (pixel {center})");

		b.Stop();
		Assert.AreEqual(1.0, target.Opacity, "Stopping the owner should restore the base value");
	}

	[TestMethod]
	public async Task When_KeyTime_Zero_Value_Is_Written_During_Begin()
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		var sb = CreateStoryboard(target, (TimeSpan.Zero, 0.4), (TimeSpan.FromSeconds(10), 0.2));
		sb.Begin();
		TimeManager.Instance.TickNewTimelines();

		Assert.AreEqual(0.4, target.Opacity, 0.001);

		sb.Stop();
		Assert.AreEqual(1.0, target.Opacity);
	}

	[TestMethod]
	public async Task When_Non_Owner_Stops_Value_Is_Kept()
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		var a = CreateObjectStoryboard(target, 0.5);
		var b = CreateObjectStoryboard(target, 0.3);

		a.Begin();
		TimeManager.Instance.TickNewTimelines();
		Assert.AreEqual(0.5, target.Opacity, "Object keyframe at 0 should apply during Begin");

		b.Begin();
		TimeManager.Instance.TickNewTimelines();
		Assert.AreEqual(0.3, target.Opacity);

		a.Stop();
		Assert.AreEqual(0.3, target.Opacity, "A no longer owns Opacity and must not clear it");

		b.Stop();
		Assert.AreEqual(1.0, target.Opacity);
	}

	[TestMethod]
	[DataRow(FillBehavior.HoldEnd, 0.2)]
	[DataRow(FillBehavior.Stop, 1.0)]
	public async Task When_Zero_Duration_Ends_With_Final_State(FillBehavior fillBehavior, double expected)
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		var sb = CreateStoryboard(target, (TimeSpan.Zero, 0.4), (TimeSpan.FromSeconds(1), 0.2));
		var animation = (DoubleAnimationUsingKeyFrames)sb.Children[0];
		animation.Duration = TimeSpan.Zero;
		animation.FillBehavior = fillBehavior;

		sb.Begin();
		TimeManager.Instance.TickNewTimelines();

		Assert.AreEqual(expected, target.Opacity, 0.001);

		sb.Stop();
	}

	[TestMethod]
	public async Task When_Superseded_While_Running_Old_Stops_Writing()
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		var a = CreateStoryboard(target, (TimeSpan.FromMinutes(1), 0.2));
		a.Begin();
		TimeManager.Instance.TickNewTimelines();
		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 1, "A should be running");

		var b = CreateObjectStoryboard(target, 0.5);
		b.Begin();
		TimeManager.Instance.TickNewTimelines();
		Assert.AreEqual(0.5, target.Opacity);

		await AnimationTestHelper.WaitForFrames();

		Assert.AreEqual(0.5, target.Opacity, "A still ticks but no longer owns Opacity");

		a.Stop();
		b.Stop();
		Assert.AreEqual(1.0, target.Opacity);
	}

	[TestMethod]
	public async Task When_KeyFrame_Value_Bound_After_Begin()
	{
		var (root, target) = CreateSetup();
		await UITestHelper.Load(root);

		var sb = CreateStoryboard(target, (TimeSpan.Zero, 0.9));
		var keyFrame = ((DoubleAnimationUsingKeyFrames)sb.Children[0]).KeyFrames[0];
		sb.Begin();

		// Mimics a TemplatedParent binding on DoubleKeyFrame.Value that resolves right after Begin.
		BindingOperations.SetBinding(keyFrame, DoubleKeyFrame.ValueProperty, new Binding { Source = 0.35 });

		await AnimationTestHelper.WaitForFrame(() => Math.Abs(target.Opacity - 0.35) < 0.001, "Opacity should be the bound value");

		sb.Stop();
	}

	private static (Grid Root, Border Target) CreateSetup()
	{
		var target = new Border
		{
			Width = 50,
			Height = 50,
			Background = new SolidColorBrush(Colors.Black),
		};
		var root = new Grid
		{
			Width = 50,
			Height = 50,
			Background = new SolidColorBrush(Colors.White),
			Children = { target },
		};

		return (root, target);
	}

	private static Storyboard CreateStoryboard(DependencyObject target, params (TimeSpan KeyTime, double Value)[] keyFrames)
	{
		DoubleAnimationUsingKeyFrames animation = new();
		foreach (var (keyTime, value) in keyFrames)
		{
			animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = keyTime, Value = value });
		}

		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));

		return new Storyboard { Children = { animation } };
	}

	private static Storyboard CreateObjectStoryboard(DependencyObject target, double value)
	{
		ObjectAnimationUsingKeyFrames animation = new();
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = value });

		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));

		return new Storyboard { Children = { animation } };
	}
}
#endif
