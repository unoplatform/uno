using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using Colors = Microsoft.UI.Colors;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Tests ported from WinUI ColorAnimationTests.cpp for parity validation.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_ColorAnimation_Parity
{
	/// <summary>
	/// Ported from ColorAnimationTests::LoopingColorAnimationWUCFull.
	/// From black to blue, repeat 3 times.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatCount3()
	{
		var brush = new SolidColorBrush(Colors.Black);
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
			From = Colors.Black,
			To = Colors.Blue,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			RepeatBehavior = new RepeatBehavior(3),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// The middle of each iteration
		foreach (var time in new[] { 150, 450, 750 })
		{
			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(time));
			Assert.AreEqual(127, brush.Color.B, 2, $"B should be halfway at {time} ms, was {brush.Color.B}");
		}

		// Total duration should be 3 * 300ms = 900ms
		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(Colors.Blue, brush.Color);
		Assert.AreEqual(900, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// Ported from ColorAnimationTests::ColorAndDoubleAnimationWUCFull.
	/// Color + opacity animation running in parallel in the same storyboard.
	/// </summary>
	[TestMethod]
	public async Task When_ColorAndDouble_InSameStoryboard()
	{
		var brush = new SolidColorBrush(Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
			Opacity = 1.0,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var colorAnim = new ColorAnimation
		{
			From = Colors.Red,
			To = Colors.Green,
			Duration = new Duration(TimeSpan.FromMilliseconds(400)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var doubleAnim = new DoubleAnimation
		{
			From = 1.0,
			To = 0.5,
			Duration = new Duration(TimeSpan.FromMilliseconds(400)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(border, nameof(Border.Opacity));

		var storyboard = new Storyboard();
		storyboard.Children.Add(colorAnim);
		storyboard.Children.Add(doubleAnim);

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(
			() => brush.Color == Colors.Green && Math.Abs(border.Opacity - 0.5) < 0.01,
			"the color should reach Green and the opacity 0.5");
	}

	/// <summary>
	/// Color animation with Duration=0 should jump to the target value instantly.
	/// </summary>
	[TestMethod]
	public async Task When_ZeroDuration_JumpsToValue()
	{
		var brush = new SolidColorBrush(Colors.Red);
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
			From = Colors.Red,
			To = Colors.Blue,
			Duration = new Duration(TimeSpan.Zero),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		Assert.AreEqual(Colors.Blue, brush.Color);
	}

	/// <summary>
	/// Ported from ColorAnimationTests::ForeverColorAnimationWUCFull.
	/// Verify values change over multiple cycles and the animation never completes.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatForever_Loops()
	{
		var brush = new SolidColorBrush(Colors.Red);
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
			To = Color.FromArgb(255, 0, 0, 255),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			RepeatBehavior = RepeatBehavior.Forever,
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		try
		{
			// The middle of the 101st iteration
			storyboard.Pause();
			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(100.5 * 300));
			Assert.AreEqual(127, brush.Color.B, 2, $"B should be halfway, was {brush.Color.B}");
			storyboard.Resume();

			// B only goes up within an iteration, so a lower value means that the next one started.
			await AnimationTestHelper.WaitForFrame(() => brush.Color.B < 100, "the animation should start another iteration");
			await AnimationTestHelper.WaitForFrames();
			Assert.IsFalse(completed, "Forever animation should not fire Completed");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	/// <summary>
	/// Color By animation: animates relative to current color by adding the By offset.
	/// </summary>
	[TestMethod]
	public async Task When_By_Animates_Relative()
	{
		var brush = new SolidColorBrush(Color.FromArgb(255, 100, 0, 0));
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		// By = Color(0, 50, 100, 0) means add these channels to the current color
		// Current: R=100, G=0, B=0 + By: R=50, G=100, B=0 = R=150, G=100, B=0
		var animation = new ColorAnimation
		{
			By = Color.FromArgb(0, 50, 100, 0),
			Duration = new Duration(TimeSpan.FromMilliseconds(400)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(200));
		Assert.AreEqual(125, brush.Color.R, 2, $"R should be halfway, was {brush.Color.R}");
		Assert.AreEqual(50, brush.Color.G, 2, $"G should be halfway, was {brush.Color.G}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(400));
		var color = brush.Color;
		Assert.AreEqual(150, color.R, 1, $"R should be 150 (100+50), was {color.R}");
		Assert.AreEqual(100, color.G, 1, $"G should be 100 (0+100), was {color.G}");
		Assert.AreEqual(0, color.B, 1, $"B should be 0 (0+0), was {color.B}");

		storyboard.Stop();
	}

	/// <summary>
	/// SpeedRatio=2 on the storyboard plays a 1s color animation in 500 ms.
	/// </summary>
	[TestMethod]
	public async Task When_SpeedRatio_Applied()
	{
		var brush = new SolidColorBrush(Colors.Black);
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
			From = Colors.Black,
			To = Colors.White,
			Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.SpeedRatio = 2.0;

		storyboard.Begin();
		storyboard.Pause();

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(250));
		Assert.AreEqual(127, brush.Color.R, 2, $"R should be halfway after 250 ms, was {brush.Color.R}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
		Assert.AreEqual(Colors.White, brush.Color);

		storyboard.Stop();
	}

	/// <summary>
	/// BeginTime=300ms should delay the start of the color animation.
	/// </summary>
	[TestMethod]
	public async Task When_BeginTime_Delays_Start()
	{
		var brush = new SolidColorBrush(Colors.Red);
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
			From = Colors.Red,
			To = Colors.Blue,
			Duration = new Duration(TimeSpan.FromMilliseconds(400)),
			BeginTime = TimeSpan.FromMilliseconds(300),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(200));
		Assert.AreEqual(Colors.Red, brush.Color);

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(500));
		Assert.AreEqual(127, brush.Color.R, 2, $"R should be halfway after 500 ms, was {brush.Color.R}");
		Assert.AreEqual(127, brush.Color.B, 2, $"B should be halfway after 500 ms, was {brush.Color.B}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(Colors.Blue, brush.Color);
		Assert.AreEqual(700, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// 2 repeats + AutoReverse: each repetition plays forward then backward.
	/// After 2 full repetitions (each with auto-reverse), the held value should be at From.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatBehavior_Count_With_AutoReverse()
	{
		var brush = new SolidColorBrush(Colors.Red);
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
			From = Colors.Red,
			To = Colors.Blue,
			Duration = new Duration(TimeSpan.FromMilliseconds(250)),
			AutoReverse = true,
			RepeatBehavior = new RepeatBehavior(2),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// The middle of the way there and of the way back, in both repetitions
		foreach (var time in new[] { 125, 375, 625, 875 })
		{
			storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(time));
			Assert.AreEqual(127, brush.Color.B, 2, $"B should be halfway at {time} ms, was {brush.Color.B}");
		}

		// 50 ms into the way back of the second repetition
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(800));
		Assert.AreEqual(204, brush.Color.B, 2, $"B should be at 80%, was {brush.Color.B}");

		// Total: 2 reps * (250ms forward + 250ms reverse) = 1000ms
		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(Colors.Red, brush.Color);
		Assert.AreEqual(1000, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// QuadraticEase with EaseOut mode: fast start, slow end.
	/// At 30% of the time, the animated color should already be past the linear midpoint.
	/// </summary>
	[TestMethod]
	public async Task When_EasingFunction_EaseOut()
	{
		var brush = new SolidColorBrush(Colors.Black);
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
			Duration = new Duration(TimeSpan.FromMilliseconds(600)),
			EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// With QuadraticEase.EaseOut at t=0.3: progress = 1 - (1-0.3)^2 = 1 - 0.49 = 0.51 → ~130
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(180));
		Assert.AreEqual(130, brush.Color.R, 2, $"R at 30% time should be 130, was {brush.Color.R}");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(600));
		Assert.AreEqual(Colors.White, brush.Color);

		storyboard.Stop();
	}

	/// <summary>
	/// Ported from ColorAnimationTests::ColorCompletedEvent_BrushNotRenderedWUCFull.
	/// A color animation targeting a brush on a collapsed element should still complete.
	/// </summary>
	[TestMethod]
	public async Task When_Collapsed_Target_Completes()
	{
		var brush = new SolidColorBrush(Colors.Red);
		var border = new Border
		{
			Background = brush,
			Width = 50,
			Height = 50,
			Visibility = Visibility.Collapsed,
		};
		WindowHelper.WindowContent = border;
		// Collapsed elements never raise Loaded, so just wait for idle.
		await WindowHelper.WaitForIdle();

		var animation = new ColorAnimation
		{
			From = Colors.Red,
			To = Colors.Green,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(brush, nameof(SolidColorBrush.Color));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed,
			"Color animation targeting a collapsed element's brush should still fire Completed");

		Assert.AreEqual(Colors.Green, brush.Color);
	}
}
