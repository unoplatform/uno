using System;
using System.Threading.Tasks;
using Private.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_Storyboard
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24600")]
	public async Task When_Begin_Again_After_Local_Value_Animated_Value_Wins()
	{
		var red = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var blue = new SolidColorBrush(Microsoft.UI.Colors.Blue);
		var target = new ContentControl { Content = "Target" };
		await UITestHelper.Load(target);

		var animation = new ObjectAnimationUsingKeyFrames
		{
			KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = red } },
		};
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Foreground");
		var storyboard = new Storyboard { Children = { animation } };

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(target.Foreground, red), timeoutMS: 30_000);

			// A local value set after the animation wins while it is filling.
			target.Foreground = blue;
			Assert.AreSame(blue, target.Foreground);

			// Restarting re-applies the very value the animated slot already holds, which must retake precedence.
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(target.Foreground, red), timeoutMS: 30_000, message: "The restarted animation should win over the older local value.");
		}
		finally
		{
			// A filling animation must not outlive the test.
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_SkipToFill_Running_Object_Animation_Completes(FillBehavior fillBehavior)
	{
		var red = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var target = new ContentControl { Content = "Target" };
		await UITestHelper.Load(target);
		var originalForeground = target.Foreground;

		var animation = new ObjectAnimationUsingKeyFrames
		{
			FillBehavior = fillBehavior,
			KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.FromSeconds(10), Value = red } },
		};
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Foreground");
		var storyboard = new Storyboard { Children = { animation } };
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(completed);

			storyboard.SkipToFill();

			await TestServices.WindowHelper.WaitFor(() => completed, timeoutMS: 30_000, message: "Skipping a running storyboard to its fill should complete it.");
			if (fillBehavior == FillBehavior.HoldEnd)
			{
				Assert.AreSame(red, target.Foreground);
				Assert.AreEqual(ClockState.Filling, storyboard.GetCurrentState());
			}
			else
			{
				Assert.AreSame(originalForeground, target.Foreground, "An animation that stops at its end should release its value.");
			}
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Completes()
	{
		var storyboard = new Storyboard();
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => completed, timeoutMS: 30_000);
	}

	// An empty Storyboard is zero-length: with the default FillBehavior.HoldEnd it completes into ClockState.Filling.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23409")]
	public async Task When_UsingCompletedCallback()
	{
		var completedCount = 0;
		void OnCompleted(object sender, object e) => completedCount++;

		var sut = new Storyboard();
		sut.Completed += OnCompleted;

		Assert.AreEqual(0, completedCount);
		sut.Begin();

		await TestServices.WindowHelper.WaitFor(() => completedCount == 1, timeoutMS: 30_000);
		Assert.AreEqual(ClockState.Filling, sut.GetCurrentState());
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Completed_Attached_After()
	{
		var storyboard = new Storyboard();
		bool completed = false;
		storyboard.Begin();
		storyboard.Completed += (s, e) => completed = true;
		await TestServices.WindowHelper.WaitFor(() => completed, timeoutMS: 30_000);
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Stopped()
	{
		var storyboard = new Storyboard();
		storyboard.Completed += (s, e) => Assert.Fail("Storyboard should not trigger Completed");
		storyboard.Begin();
		storyboard.Stop();
		Assert.AreEqual(ClockState.Stopped, storyboard.GetCurrentState());
		await TestServices.WindowHelper.WaitForIdle();
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Paused()
	{
		var storyboard = new Storyboard();
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		storyboard.Pause();
		Assert.AreEqual(ClockState.Active, storyboard.GetCurrentState());
		await TestServices.WindowHelper.WaitFor(() => completed, timeoutMS: 30_000);
	}

	[TestMethod]
	public async Task When_Restarted_After_Natural_Completion_Fires_Completed_Again()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		TestServices.WindowHelper.WindowContent = border;
		await TestServices.WindowHelper.WaitForLoaded(border);
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			To = 100,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(translate.Y));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		int run1Completed = 0;
		int run2Completed = 0;
		storyboard.Completed += (s, e) => run1Completed++;

		// First run
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => run1Completed > 0, "First run should fire Completed");

		Assert.AreEqual(1, run1Completed, "First run should fire Completed once");
		Assert.AreEqual(100.0, translate.Y, 0.01, "Fill value should be 100 after first run");

		// Second run without explicit Stop - should also complete
		storyboard.Completed += (s, e) => run2Completed++;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => run2Completed > 0, "Second run should fire Completed");

		Assert.AreEqual(1, run2Completed, "Second run should fire Completed again");
		Assert.AreEqual(100.0, translate.Y, 0.01, "Fill value should be 100 after second run");
	}

	[TestMethod]
	public async Task When_Pause_Resume_Preserves_Progress()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		TestServices.WindowHelper.WindowContent = border;
		await TestServices.WindowHelper.WaitForLoaded(border);
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMinutes(2)),
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(translate.Y));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMinutes(1));
		await AnimationTestHelper.WaitForFrame(() => translate.Y > 50, "Value should move on from the middle");

		storyboard.Pause();
		var pausedValue = translate.Y;
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(pausedValue, translate.Y, "Value should not change while paused");

		// If it started over instead, it would need a minute to get here.
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => translate.Y > pausedValue, "Value should move on after resume");

		// Skip most of the remaining minute.
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Seek(TimeSpan.FromSeconds(119.9));
		await AnimationTestHelper.WaitForFrame(() => completed, "Storyboard should complete after resume");
		Assert.AreEqual(100.0, translate.Y, 0.01, "Fill value should be 100 after resume+complete");
	}

	[TestMethod]
	public async Task When_Seek_Applies_Value_At_Offset()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		TestServices.WindowHelper.WindowContent = border;
		await TestServices.WindowHelper.WaitForLoaded(border);
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMinutes(2)),
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(translate.Y));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		storyboard.Begin();
		await TestServices.WindowHelper.WaitForIdle();

		// Seek the running storyboard to 50% of the animation
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMinutes(1));

		// Value should be 50 (50% of 0-100)
		Assert.AreEqual(50.0, translate.Y, 0.01, $"After seek to 50%, value should be 50, was {translate.Y}");

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Storyboard_RepeatBehavior_Count_Loops_Children()
	{
		// Verify that RepeatBehavior.Count on the STORYBOARD (not on the animation)
		// causes children to repeat. Children should see time wrapped back to 0
		// at each iteration boundary.
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		TestServices.WindowHelper.WindowContent = border;
		await TestServices.WindowHelper.WaitForLoaded(border);
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(translate.Y));

		var storyboard = new Storyboard
		{
			RepeatBehavior = new RepeatBehavior(2),
		};
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// The middle of each repetition
		AssertYAt(storyboard, translate, 100, 50);
		AssertYAt(storyboard, translate, 300, 50);

		// Total duration should be 2 * 200ms = 400ms, so there is no third repetition.
		AssertYAt(storyboard, translate, 450, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Storyboard_AutoReverse_Doubles_Duration()
	{
		// Verify that AutoReverse on the STORYBOARD causes the total duration
		// to be doubled (forward + backward).
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
		};
		TestServices.WindowHelper.WindowContent = border;
		await TestServices.WindowHelper.WaitForLoaded(border);
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		};
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, nameof(translate.Y));

		var storyboard = new Storyboard
		{
			AutoReverse = true,
		};
		storyboard.Children.Add(animation);

		storyboard.Begin();
		storyboard.Pause();

		// Total duration: 300ms forward + 300ms backward = 600ms
		AssertYAt(storyboard, translate, 75, 25);
		AssertYAt(storyboard, translate, 375, 75);
		AssertYAt(storyboard, translate, 525, 25);
		AssertYAt(storyboard, translate, 700, 0);

		storyboard.Stop();
	}

	private static void AssertYAt(Storyboard storyboard, TranslateTransform translate, double milliseconds, double expected)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(expected, translate.Y, 0.01, $"Y at {milliseconds} ms");
	}
}
