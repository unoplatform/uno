using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_DoubleAnimationUsingKeyFrames_Parity
{
	private static void AssertOpacityAt(Storyboard storyboard, Border border, double milliseconds, double expected)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(expected, border.Opacity, 0.01, $"Opacity at {milliseconds} ms");
	}

	[TestMethod]
	public async Task When_Linear_KeyFrames_Interpolate()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100)),
			Value = 0.25,
		});
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 0.75,
		});
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// The middle of each segment
		AssertOpacityAt(storyboard, border, 50, 0.125);
		AssertOpacityAt(storyboard, border, 150, 0.5);
		AssertOpacityAt(storyboard, border, 250, 0.875);
		AssertOpacityAt(storyboard, border, 300, 1.0);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Mixed_Discrete_And_Linear()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = 0.1,
		});
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 0.8,
		});
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		AssertOpacityAt(storyboard, border, 0, 0.1);
		AssertOpacityAt(storyboard, border, 100, 0.45);
		// The value of the linear key frame holds until the discrete one.
		AssertOpacityAt(storyboard, border, 250, 0.8);
		AssertOpacityAt(storyboard, border, 300, 1.0);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_SplineKeyFrame_Applied()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new SplineDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = 1.0,
			KeySpline = new KeySpline
			{
				ControlPoint1 = new Point(0.5, 0),
				ControlPoint2 = new Point(0.5, 1),
			},
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// Slow at both ends, so below 0.25 at 25% and above 0.75 at 75%
		AssertOpacityAt(storyboard, border, 75, 0.106);
		AssertOpacityAt(storyboard, border, 150, 0.5);
		AssertOpacityAt(storyboard, border, 225, 0.894);
		AssertOpacityAt(storyboard, border, 300, 1.0);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_RepeatCount_With_KeyFrames()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			RepeatBehavior = new RepeatBehavior(2),
		};
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// The middle of each iteration
		AssertOpacityAt(storyboard, border, 100, 0.5);
		AssertOpacityAt(storyboard, border, 300, 0.5);

		AssertOpacityAt(storyboard, border, 10_000, 1.0);
		Assert.AreEqual(400, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_AutoReverse_With_KeyFrames()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			AutoReverse = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		AssertOpacityAt(storyboard, border, 50, 0.25);
		AssertOpacityAt(storyboard, border, 250, 0.75);
		AssertOpacityAt(storyboard, border, 350, 0.25);

		// AutoReverse should return opacity back to the base value (0.0)
		AssertOpacityAt(storyboard, border, 10_000, 0.0);
		Assert.AreEqual(400, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_FillBehavior_Stop_KeyFrames()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.5 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			FillBehavior = FillBehavior.Stop,
		};
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// FillBehavior.Stop should return to the local value after completion
		Assert.AreEqual(0.5, border.Opacity, 0.01,
			$"After FillBehavior.Stop, opacity should return to local value 0.5, was {border.Opacity}");
	}

	[TestMethod]
	public async Task When_Pause_Resume_KeyFrames()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMinutes(2)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();

		// Let it run a bit from the middle then pause
		AssertOpacityAt(storyboard, border, 60_000, 0.5);
		await AnimationTestHelper.WaitForFrame(() => border.Opacity > 0.5, "Opacity should start moving");
		storyboard.Pause();

		var frozenValue = border.Opacity;
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(frozenValue, border.Opacity, "Opacity should be frozen while paused");

		// If it started over instead, it would need a minute to get here.
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => border.Opacity > frozenValue, "Opacity should move on after resume");

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Empty_KeyFrames_Collection()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.75 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		// No keyframes added

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		// Should not crash
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrames();

		// Opacity should remain at its local value since there are no keyframes
		Assert.AreEqual(0.75, border.Opacity, 0.01,
			$"Opacity should remain at local value 0.75 with empty keyframes, was {border.Opacity}");
	}

	[TestMethod]
	public async Task When_Single_DiscreteKeyFrame_At_Zero()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 1.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = 0.42,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(
			() => Math.Abs(border.Opacity - 0.42) < 0.01,
			"Opacity should be 0.42 after discrete keyframe at time 0");
	}

	[TestMethod]
	public async Task When_EasingKeyFrame_ExponentialEase()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new EasingDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = 1.0,
			EasingFunction = new ExponentialEase
			{
				Exponent = 2,
				EasingMode = EasingMode.EaseIn,
			},
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// (e^(2 * 0.5) - 1) / (e^2 - 1)
		AssertOpacityAt(storyboard, border, 150, 0.269);
		AssertOpacityAt(storyboard, border, 300, 1.0);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_EasingKeyFrame_CubicEase_And_SineEase()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new EasingDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 0.5,
			EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
		});
		animation.KeyFrames.Add(new EasingDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
			Value = 1.0,
			EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// CubicEase, 0 to 0.5: 4 * 0.25^3 at 25%
		AssertOpacityAt(storyboard, border, 50, 0.031);
		AssertOpacityAt(storyboard, border, 100, 0.25);
		// SineEase, 0.5 to 1: sin(pi / 4) at 50%
		AssertOpacityAt(storyboard, border, 300, 0.854);
		AssertOpacityAt(storyboard, border, 400, 1.0);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrame_Animation_SpeedRatio()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			SpeedRatio = 2.0,
		};
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// SpeedRatio=2 halves the 400ms duration of the animation, and so the one of its storyboard.
		AssertOpacityAt(storyboard, border, 100, 0.5);
		AssertOpacityAt(storyboard, border, 10_000, 1.0);
		Assert.AreEqual(200, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrame_Animation_BeginTime()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			BeginTime = TimeSpan.FromMilliseconds(300),
		};
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 1.0,
		});

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// Not started yet due to BeginTime delay
		AssertOpacityAt(storyboard, border, 150, 0.0);
		AssertOpacityAt(storyboard, border, 400, 0.5);

		// BeginTime 300ms + Duration 200ms = 500ms total
		AssertOpacityAt(storyboard, border, 10_000, 1.0);
		Assert.AreEqual(500, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrames_Clipped_By_Storyboard_Duration()
	{
		var border = new Border { Width = 50, Height = 50, Opacity = 0.0 };
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames();
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Opacity");
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = 0.5,
		});
		animation.KeyFrames.Add(new LinearDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
			Value = 1.0,
		});

		var storyboard = new Storyboard
		{
			// Storyboard duration clips at 250ms, so only the first keyframe at 200ms is fully reached
			Duration = new Duration(TimeSpan.FromMilliseconds(250)),
		};
		storyboard.Children.Add(animation);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");

		// The storyboard ends at 250ms. At that point the first keyframe (200ms=0.5) has been reached
		// and the animation is only 50ms into the 200ms segment from 0.5 to 1.0.
		Assert.AreEqual(0.625, border.Opacity, 0.01, $"Opacity should be held at 250ms, was {border.Opacity}");
		Assert.AreEqual(250, storyboard.GetCurrentTime().TotalMilliseconds, 1);
	}
}
