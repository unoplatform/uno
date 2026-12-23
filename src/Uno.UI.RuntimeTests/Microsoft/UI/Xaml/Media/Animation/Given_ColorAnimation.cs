using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_ColorAnimation
{
	[TestMethod]
	public async Task When_FromTo_AnimatesColor()
	{
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			From = Microsoft.UI.Colors.Red,
			To = Microsoft.UI.Colors.Blue,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		animation.ToStoryboard().Begin();

		await AnimationTestHelper.WaitForFrame(() => brush.Color == Microsoft.UI.Colors.Blue, "the color should reach Blue");
	}

	[TestMethod]
	public async Task When_EasingFunction_Applied()
	{
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			From = Color.FromArgb(255, 0, 0, 0),
			To = Color.FromArgb(255, 255, 255, 255),
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
			EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// With QuadraticEase.EaseIn at 30% time: progress = 0.3^2 = 0.09 → 9% of 255 ≈ 23
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(150));
		var easedColor = brush.Color;
		Assert.AreEqual(23, easedColor.R, 2, $"R at 30% time should be 23, was {easedColor.R}");
		Assert.AreEqual(23, easedColor.G, 2, $"G at 30% time should be 23, was {easedColor.G}");
		Assert.AreEqual(23, easedColor.B, 2, $"B at 30% time should be 23, was {easedColor.B}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
		Assert.AreEqual(Microsoft.UI.Colors.White, brush.Color);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Default_Duration_Is_One_Second()
	{
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			From = Microsoft.UI.Colors.Red,
			To = Microsoft.UI.Colors.Blue,
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
		Assert.AreEqual(127, brush.Color.R, 2, $"R should be halfway after 500 ms, was {brush.Color.R}");
		Assert.AreEqual(127, brush.Color.B, 2, $"B should be halfway after 500 ms, was {brush.Color.B}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(Microsoft.UI.Colors.Blue, brush.Color);
		Assert.AreEqual(1000, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_AutoReverse_ReturnsToFrom()
	{
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			From = Microsoft.UI.Colors.Red,
			To = Microsoft.UI.Colors.Blue,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			AutoReverse = true,
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(75));
		Assert.AreEqual(64, brush.Color.B, 2, $"B should be at 25% after 75 ms, was {brush.Color.B}");

		// 75 ms into the way back
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(375));
		Assert.AreEqual(191, brush.Color.B, 2, $"B should be back at 75% after 375 ms, was {brush.Color.B}");

		// After AutoReverse with HoldEnd, value returns to From (Red)
		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(Microsoft.UI.Colors.Red, brush.Color);
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_FillBehavior_Stop_ClearsValue()
	{
		var originalColor = Microsoft.UI.Colors.Green;
		var brush = new SolidColorBrush(originalColor);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			To = Microsoft.UI.Colors.Yellow,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			FillBehavior = FillBehavior.Stop,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// After FillBehavior.Stop, value should revert to local value
		Assert.AreEqual(originalColor, brush.Color);
	}

	[TestMethod]
	public async Task When_Stop_While_Filling_ClearsValue()
	{
		var originalColor = Color.FromArgb(255, 50, 100, 150);
		var brush = new SolidColorBrush(originalColor);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			To = Microsoft.UI.Colors.White,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		Assert.AreEqual(Microsoft.UI.Colors.White, brush.Color);

		storyboard.Stop();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(originalColor, brush.Color);
	}
}
