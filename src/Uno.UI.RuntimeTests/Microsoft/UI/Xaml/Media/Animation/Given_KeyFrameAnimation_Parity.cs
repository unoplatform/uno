using System;
using Colors = Microsoft.UI.Colors;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Tests for DoubleAnimationUsingKeyFrames and ObjectAnimationUsingKeyFrames
/// covering gaps not in the existing test files.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_KeyFrameAnimation_Parity
{
	private static void AssertXAt(Storyboard storyboard, TranslateTransform translate, double milliseconds, double expected, double tolerance = 0.01)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(expected, translate.X, tolerance, $"X at {milliseconds} ms");
	}

	private static void AssertTagAt(Storyboard storyboard, Border border, double milliseconds, string expected)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(expected, border.Tag as string, $"Tag at {milliseconds} ms");
	}

	/// <summary>
	/// 3 linear keyframes at 100ms, 200ms, 300ms with values 25, 75, 100.
	/// Verifies smooth interpolation between keyframes.
	/// </summary>
	[TestMethod]
	public async Task When_Linear_KeyFrames_Interpolate_Smoothly()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100)), Value = 25 });
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 75 });
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		storyboard.Begin();
		storyboard.Pause();

		// The middle of each segment
		AssertXAt(storyboard, translate, 50, 12.5);
		AssertXAt(storyboard, translate, 150, 50);
		AssertXAt(storyboard, translate, 250, 87.5);
		AssertXAt(storyboard, translate, 300, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// Key frames run in the order of their key times. The sort isn't stable: of two with the same key time, the one
	/// declared first can come last and win (CKeyFrameCollection::GetSortedCollection).
	/// </summary>
	[TestMethod]
	public async Task When_KeyFrames_Are_Unordered_And_Share_A_Key_Time()
	{
		TranslateTransform translate = new();
		Border border = new() { Width = 50, Height = 50, RenderTransform = translate };
		await UITestHelper.Load(border);

		DoubleAnimationUsingKeyFrames animation = new()
		{
			KeyFrames =
			{
				new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 10 },
				new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 20 },
				new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100)), Value = 30 },
			},
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));
		Storyboard storyboard = new() { Children = { animation } };
		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate, 50, 0);
		AssertXAt(storyboard, translate, 150, 30);
		AssertXAt(storyboard, translate, 200, 10);

		storyboard.Stop();
	}

	/// <summary>
	/// Discrete at 0ms=10, Linear at 200ms=50, Discrete at 300ms=100.
	/// Tests mixing discrete (instant) and linear (interpolated) keyframes.
	/// </summary>
	[TestMethod]
	public async Task When_Mixed_Discrete_And_Linear_KeyFrames()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = 10 });
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 50 });
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		storyboard.Begin();
		storyboard.Pause();

		// The time-0 discrete keyframe should set value to 10 immediately
		AssertXAt(storyboard, translate, 0, 10);
		AssertXAt(storyboard, translate, 100, 30);

		// The linear keyframe value holds until the last discrete keyframe at 300ms, then the value jumps to 100
		AssertXAt(storyboard, translate, 250, 50);
		AssertXAt(storyboard, translate, 300, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// SplineDoubleKeyFrame with a non-linear KeySpline.
	/// Verifies that the spline curve is applied (non-linear interpolation).
	/// </summary>
	[TestMethod]
	public async Task When_SplineKeyFrame_CustomCurve()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		// Ease-in style spline: slow start, fast end
		animation.KeyFrames.Add(new SplineDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)),
			Value = 100,
			KeySpline = new KeySpline { ControlPoint1 = new Windows.Foundation.Point(0.8, 0.0), ControlPoint2 = new Windows.Foundation.Point(1.0, 1.0) },
		});

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		storyboard.Begin();
		storyboard.Pause();

		// Ease-in: slow start means value at 30% time is only 5.3
		AssertXAt(storyboard, translate, 180, 5.3, tolerance: 0.5);
		AssertXAt(storyboard, translate, 600, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// DoubleAnimationUsingKeyFrames with RepeatBehavior(2).
	/// Verifies the keyframe sequence plays twice.
	/// </summary>
	[TestMethod]
	public async Task When_KeyFrame_Animation_RepeatCount()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
			RepeatBehavior = new RepeatBehavior(2),
		};
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// The middle of each iteration
		AssertXAt(storyboard, translate, 100, 50);
		AssertXAt(storyboard, translate, 300, 50);

		// Total: 2 * 200ms = 400ms
		AssertXAt(storyboard, translate, 10_000, 100);
		Assert.AreEqual(400, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// DoubleAnimationUsingKeyFrames with AutoReverse.
	/// After forward + reverse, fill value should be at the starting value.
	/// </summary>
	[TestMethod]
	public async Task When_KeyFrame_Animation_AutoReverse()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		translate.X = 0;

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
			AutoReverse = true,
		};
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate, 75, 25);
		AssertXAt(storyboard, translate, 375, 75);

		// After AutoReverse with HoldEnd, value returns to the starting value (0)
		AssertXAt(storyboard, translate, 10_000, 0);
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// DoubleAnimationUsingKeyFrames with empty KeyFrames collection.
	/// Should handle gracefully without crashing.
	/// </summary>
	[TestMethod]
	public async Task When_Empty_KeyFrames_Handles_Gracefully()
	{
		var border = new Border
		{
			Width = 50,
			Height = 50,
			Opacity = 0.8,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			FillBehavior = FillBehavior.HoldEnd,
		};
		// No keyframes added

		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, nameof(Border.Opacity));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		// Should not throw.
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrames();

		// Opacity should remain at its original value
		Assert.AreEqual(0.8, border.Opacity, 0.01,
			$"With empty keyframes, opacity should remain at 0.8, was {border.Opacity}");
	}

	/// <summary>
	/// Only one DiscreteDoubleKeyFrame at time=0.
	/// The value should be applied immediately.
	/// </summary>
	[TestMethod]
	public async Task When_Single_KeyFrame_At_Zero()
	{
		var border = new Border
		{
			Width = 50,
			Height = 50,
			Opacity = 1.0,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new DiscreteDoubleKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = 0.3,
		});

		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, nameof(Border.Opacity));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => Math.Abs(border.Opacity - 0.3) < 0.01,
			"Single keyframe at time=0 should apply immediately");

		// Value should remain held
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(0.3, border.Opacity, 0.01,
			$"Value should be held at 0.3, was {border.Opacity}");
	}

	/// <summary>
	/// DoubleAnimationUsingKeyFrames with FillBehavior.Stop.
	/// After animation completes, value should return to the base/local value.
	/// </summary>
	[TestMethod]
	public async Task When_KeyFrame_Animation_FillBehavior_Stop()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		translate.X = 20.0;

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.Stop,
		};
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// After FillBehavior.Stop, animated value is cleared; returns to local value
		Assert.AreEqual(20.0, translate.X, 0.01,
			$"After FillBehavior.Stop, should return to local value 20, was {translate.X}");
	}

	/// <summary>
	/// Pause and resume a DoubleAnimationUsingKeyFrames mid-animation.
	/// After resume, the animation should continue and complete normally.
	/// </summary>
	[TestMethod]
	public async Task When_KeyFrame_Animation_Pause_Resume()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Background = new SolidColorBrush(Colors.Pink),
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new DoubleAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMinutes(2)), Value = 100 });

		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		// Let animation run a bit from the middle then pause
		AssertXAt(storyboard, translate, 60_000, 50);
		await AnimationTestHelper.WaitForFrame(() => translate.X > 50, "X should start moving");
		storyboard.Pause();
		var pausedValue = translate.X;

		// Wait while paused - value should not change
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(pausedValue, translate.X, "While paused, value should not change");

		// If it started over instead, it would need a minute to get here.
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => translate.X > pausedValue, "X should move on after resume");

		// Skip most of the remaining minute.
		storyboard.Seek(TimeSpan.FromSeconds(119.9));
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete after resume");
		Assert.AreEqual(100.0, translate.X, 0.01, "Fill value after resume");
	}

	/// <summary>
	/// ObjectAnimationUsingKeyFrames with AutoReverse.
	/// Discrete values play forward then backward.
	/// </summary>
	[TestMethod]
	public async Task When_ObjectAnimation_AutoReverse()
	{
		var border = new Border
		{
			Width = 50,
			Height = 50,
			Tag = "Initial",
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ObjectAnimationUsingKeyFrames
		{
			AutoReverse = true,
			// Holds the second value for 100 ms before the way back.
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = "First",
		});
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = "Second",
		});

		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, nameof(Border.Tag));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		AssertTagAt(storyboard, border, 100, "First");
		AssertTagAt(storyboard, border, 250, "Second");
		AssertTagAt(storyboard, border, 350, "Second");
		AssertTagAt(storyboard, border, 500, "First");

		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		// After AutoReverse, the animation reverses through the keyframes.
		// The held value should be the first keyframe value ("First") or the base value,
		// depending on the platform. On WinUI, AutoReverse on OAKF ends at the starting state.
		var finalTag = border.Tag as string;
		Assert.IsTrue(finalTag == "First" || finalTag == "Initial",
			$"After AutoReverse, Tag should be 'First' or 'Initial', was '{finalTag}'");

		storyboard.Stop();
	}

	/// <summary>
	/// ObjectAnimationUsingKeyFrames with FillBehavior.Stop.
	/// After completing, the value should return to the local/base value.
	/// </summary>
	[TestMethod]
	public async Task When_ObjectAnimation_FillBehavior_Stop()
	{
		var border = new Border
		{
			Width = 50,
			Height = 50,
			Tag = "Original",
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ObjectAnimationUsingKeyFrames
		{
			FillBehavior = FillBehavior.Stop,
		};
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = "Animated",
		});
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = "Final",
		});

		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, nameof(Border.Tag));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// After FillBehavior.Stop, animated value is cleared
		Assert.AreEqual("Original", border.Tag as string,
			$"After FillBehavior.Stop, Tag should return to 'Original', was '{border.Tag}'");
	}

	/// <summary>
	/// SpeedRatio=2 on the storyboard plays a 1s ObjectAnimationUsingKeyFrames in 500 ms.
	/// </summary>
	[TestMethod]
	public async Task When_ObjectAnimation_SpeedRatio()
	{
		var border = new Border
		{
			Width = 50,
			Height = 50,
			Tag = "Initial",
		};
		WindowHelper.WindowContent = border;
		await WindowHelper.WaitForLoaded(border);
		await WindowHelper.WaitForIdle();

		var animation = new ObjectAnimationUsingKeyFrames
		{
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = "Start",
		});
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000)),
			Value = "End",
		});

		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, nameof(Border.Tag));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);
		storyboard.SpeedRatio = 2.0;

		storyboard.Begin();
		storyboard.Pause();

		AssertTagAt(storyboard, border, 400, "Start");
		AssertTagAt(storyboard, border, 550, "End");

		storyboard.Stop();
	}
}
