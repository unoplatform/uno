using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Extensions;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Parity tests ported from WinUI's StoryboardTests.cpp
/// (dxaml/test/native/external/foundation/graphics/animation/StoryboardTests.cpp).
/// Each test method documents the original WinUI test name it was ported from.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_Storyboard_Parity
{
	private static void AssertXAt(Storyboard storyboard, TranslateTransform translate, double milliseconds, double expected)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(expected, translate.X, 0.01, $"X at {milliseconds} ms");
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — "AutoReverse + SpeedRatio" section.
	/// SpeedRatio=2 on the storyboard plays a 1s animation in 0.5s.
	/// </summary>
	[TestMethod]
	public async Task When_SpeedRatio_2x_Halves_Duration()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.SpeedRatio = 2;

		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate, 250, 50);
		AssertXAt(storyboard, translate, 500, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — SpeedRatio variant.
	/// SpeedRatio=0.5 on the storyboard plays a 500ms animation in 1s.
	/// </summary>
	[TestMethod]
	public async Task When_SpeedRatio_Half_Doubles_Duration()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.SpeedRatio = 0.5;

		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate, 500, 50);
		AssertXAt(storyboard, translate, 1000, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — "BeginTime" section.
	/// Storyboard.BeginTime delays all children by the specified amount.
	/// </summary>
	[TestMethod]
	public async Task When_Storyboard_BeginTime_Delays_All_Children()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.BeginTime = TimeSpan.FromMilliseconds(500);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		storyboard.Pause();

		// Total time: 500ms delay + 300ms animation = 800ms.
		AssertXAt(storyboard, translate, 400, 0);
		AssertXAt(storyboard, translate, 650, 50);

		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");
		Assert.AreEqual(100.0, translate.X, 0.01,
			$"Fill value should be 100 after delayed animation completes, was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — "DoubleAnimation BeginTime" section.
	/// An animation with BeginTime within a storyboard starts after its own delay.
	/// </summary>
	[TestMethod]
	public async Task When_Animation_BeginTime_Within_Storyboard()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			BeginTime = TimeSpan.FromMilliseconds(300),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate, 150, 0);
		AssertXAt(storyboard, translate, 450, 50);

		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");

		// Total: 300ms begin time + 300ms animation = 600ms.
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);
		Assert.AreEqual(100.0, translate.X, 0.01,
			$"Fill value should be 100 after delayed animation, was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — "Multiple Animations" section.
	/// Two animations with different durations; storyboard completes when the longest finishes.
	/// </summary>
	[TestMethod]
	public async Task When_Multiple_Children_Different_Durations()
	{
		var translate1 = new TranslateTransform();
		var translate2 = new TranslateTransform();
		var border1 = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate1,
		};
		var border2 = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate2,
		};
		var panel = new StackPanel();
		panel.Children.Add(border1);
		panel.Children.Add(border2);
		TestServices.WindowHelper.WindowContent = panel;
		await TestServices.WindowHelper.WaitForLoaded(panel);
		await TestServices.WindowHelper.WaitForIdle();

		var animation1 = new DoubleAnimation
		{
			From = 0,
			To = 50,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		};
		Storyboard.SetTarget(animation1, translate1);
		Storyboard.SetTargetProperty(animation1, nameof(translate1.X));

		var animation2 = new DoubleAnimation
		{
			From = 0,
			To = 200,
			Duration = new Duration(TimeSpan.FromMilliseconds(600)),
		};
		Storyboard.SetTarget(animation2, translate2);
		Storyboard.SetTargetProperty(animation2, nameof(translate2.X));

		var storyboard = new Storyboard();
		storyboard.Children.Add(animation1);
		storyboard.Children.Add(animation2);

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		storyboard.Pause();

		AssertXAt(storyboard, translate1, 150, 25);
		AssertXAt(storyboard, translate2, 150, 50);

		// The short one holds its value while the long one goes on.
		AssertXAt(storyboard, translate1, 450, 50);
		AssertXAt(storyboard, translate2, 450, 150);

		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");

		// The storyboard completes when the longest animation (600ms) finishes.
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);
		Assert.AreEqual(50.0, translate1.X, 0.01,
			$"Short animation fill value should be 50, was {translate1.X}");
		Assert.AreEqual(200.0, translate2.X, 0.01,
			$"Long animation fill value should be 200, was {translate2.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — "RepeatForever" section.
	/// RepeatBehavior.Forever never fires the Completed event.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatForever_NeverFiresCompleted()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.RepeatBehavior = RepeatBehavior.Forever;

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		// The middle of the 101st iteration
		AssertXAt(storyboard, translate, 100.5 * 200, 50);

		// X only goes up within an iteration, so a lower value means that the next one started.
		await AnimationTestHelper.WaitForFrame(() => translate.X < 50, "the storyboard should start another iteration");
		await AnimationTestHelper.WaitForFrames();

		Assert.IsFalse(completed,
			"RepeatBehavior.Forever should never fire Completed");

		storyboard.Stop();
	}

	/// <summary>
	/// WinUI: StoryboardTests::RestartStoryboardWUC.
	/// Stop then Begin again fires Completed a second time.
	/// </summary>
	[TestMethod]
	public async Task When_Restart_After_Completion()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		// First run
		int completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completedCount >= 1, "First run should fire Completed");

		Assert.AreEqual(1, completedCount, "First run should fire Completed once");

		// Stop and restart
		storyboard.Stop();
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completedCount >= 2, "Second run should fire Completed");

		Assert.AreEqual(2, completedCount, "Second run should fire Completed again");
	}

	/// <summary>
	/// WinUI: StoryboardTests::SuspendResumeWUC.
	/// Pause just before the end, wait, then resume. The animation only completes after
	/// the resume because its clock is frozen while paused.
	/// </summary>
	[TestMethod]
	public async Task When_Pause_Resume_Extends_WallTime()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();
		storyboard.Pause();

		// 10 ms before the end, less than the frames below take.
		AssertXAt(storyboard, translate, 490, 98);
		await AnimationTestHelper.WaitForFrames(10);
		Assert.IsFalse(completed, "Should not complete while paused");
		Assert.AreEqual(98.0, translate.X, 0.01, "Value should not change while paused");

		// Resume
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed, "Should complete after resume");
		Assert.AreEqual(100.0, translate.X, 0.01,
			$"Fill value should be 100 after resume+complete, was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::CompletedEventWUC_ZeroDuration.
	/// A 0-duration animation completes with its final value.
	/// </summary>
	[TestMethod]
	public async Task When_ZeroDuration_CompletesImmediately()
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
			Duration = new Duration(TimeSpan.Zero),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool sbCompleted = false;
		storyboard.Completed += (s, e) => sbCompleted = true;

		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => sbCompleted, "Zero-duration storyboard should fire Completed");
		Assert.AreEqual(100.0, translate.X, 0.01);
	}

	/// <summary>
	/// WinUI: StoryboardTests::CompletedEventWUC_ClippedAnimation.
	/// A 600ms animation clipped by a 300ms storyboard duration completes at 300ms.
	/// </summary>
	[TestMethod]
	public async Task When_Animation_Clipped_By_Storyboard_Duration()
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

		// Animation is 600ms, but storyboard duration clips it to 300ms.
		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMilliseconds(600)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.Duration = new Duration(TimeSpan.FromMilliseconds(300));

		bool sbCompleted = false;
		storyboard.Completed += (s, e) => sbCompleted = true;

		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => sbCompleted, "Clipped storyboard should fire Completed");

		// The storyboard completes at 300ms, halfway through the 600ms animation.
		Assert.AreEqual(300, storyboard.GetCurrentTime().TotalMilliseconds, 1);
		Assert.AreEqual(50.0, translate.X, 0.01, $"Value should be held at 300ms, was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::CompletedEvent_TargetNotRenderedWUCFull.
	/// A storyboard targeting a collapsed/invisible element still fires Completed.
	/// </summary>
	[TestMethod]
	public async Task When_Collapsed_Target_Still_Fires_Completed()
	{
		var translate = new TranslateTransform();
		var border = new Border
		{
			Width = 50,
			Height = 50,
			RenderTransform = translate,
			Visibility = Visibility.Collapsed,
		};
		TestServices.WindowHelper.WindowContent = border;
		// WaitForLoaded may not fire for collapsed elements, so just wait for idle.
		await TestServices.WindowHelper.WaitForIdle();

		var animation = new DoubleAnimation
		{
			From = 0,
			To = 100,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool sbCompleted = false;
		storyboard.Completed += (s, e) => sbCompleted = true;

		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => sbCompleted,
			"Storyboard targeting collapsed element should still fire Completed");
	}

	/// <summary>
	/// Parity test: stopping a paused storyboard should clear the animated value.
	/// </summary>
	[TestMethod]
	public async Task When_Stop_While_Paused_Clears_Value()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		storyboard.Begin();
		storyboard.Pause();
		AssertXAt(storyboard, translate, 300, 30);
		await AnimationTestHelper.WaitForFrames();

		// Stop while paused — value should return to base (0 for TranslateTransform default).
		storyboard.Stop();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0.0, translate.X, 0.01,
			$"After Stop, animated value should return to base (0), was {translate.X}");
	}

	/// <summary>
	/// Parity test: two storyboards targeting the same property — the second one wins.
	/// </summary>
	[TestMethod]
	public async Task When_Multiple_Storyboards_Same_Property_LastWins()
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

		// First storyboard: animate X to 50.
		var animation1 = new DoubleAnimation
		{
			From = 0,
			To = 50,
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
		}.BindTo(translate, nameof(translate.X));
		var storyboard1 = animation1.ToStoryboard();
		bool completed1 = false;
		storyboard1.Completed += (s, e) => completed1 = true;
		storyboard1.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed1, "First storyboard should complete");

		// Verify first storyboard filled to 50.
		Assert.AreEqual(50.0, translate.X, 0.01,
			$"After first storyboard fills, X should be 50, was {translate.X}");

		// Second storyboard: animate X to 200. This should override.
		var animation2 = new DoubleAnimation
		{
			From = 0,
			To = 200,
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
		}.BindTo(translate, nameof(translate.X));
		var storyboard2 = animation2.ToStoryboard();
		bool completed2 = false;
		storyboard2.Completed += (s, e) => completed2 = true;
		storyboard2.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed2, "Second storyboard should complete");
		await AnimationTestHelper.WaitForFrames();

		// Second storyboard wins.
		Assert.AreEqual(200.0, translate.X, 0.01,
			$"After second storyboard fills, X should be 200 (last wins), was {translate.X}");
	}

	/// <summary>
	/// Parity test: Seek while paused, then resume from the sought position.
	/// </summary>
	[TestMethod]
	public async Task When_Seek_During_Pause()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();

		// Pause immediately
		storyboard.Pause();
		await TestServices.WindowHelper.WaitForIdle();

		// Seek to 80% (800ms of 1000ms)
		AssertXAt(storyboard, translate, 800, 80);
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(80.0, translate.X, 0.01, "Should stay at the sought position while paused");

		// Resume the remaining 200ms.
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed,
			"Storyboard should complete after resuming from seek at 80%");
		Assert.AreEqual(100.0, translate.X, 0.01,
			$"Fill value should be 100 after resume from seek, was {translate.X}");
	}

	/// <summary>
	/// Parity test: SkipToFill immediately sets the end value and fires Completed.
	/// </summary>
	[TestMethod]
	public async Task When_SkipToFill_Applies_Final_Value()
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
			Duration = new Duration(TimeSpan.FromMinutes(1)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();
		await TestServices.WindowHelper.WaitForIdle();

		// SkipToFill — should jump to final value immediately.
		storyboard.SkipToFill();
		await AnimationTestHelper.WaitForFrame(() => completed, "SkipToFill should fire Completed");
		Assert.AreEqual(100.0, translate.X, 0.01,
			$"SkipToFill should apply final value (100), was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::ComplexStoryboardsWUC — RepeatBehavior + AutoReverse combination.
	/// RepeatBehavior(2) + AutoReverse: each repetition is a full forward+reverse cycle.
	/// Total: 2 * (forward + reverse) = 4x the base duration.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatBehavior_Count_With_AutoReverse()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();
		storyboard.RepeatBehavior = new RepeatBehavior(2);
		storyboard.AutoReverse = true;

		storyboard.Begin();
		storyboard.Pause();

		// Forward and reverse of both repetitions
		AssertXAt(storyboard, translate, 50, 25);
		AssertXAt(storyboard, translate, 250, 75);
		AssertXAt(storyboard, translate, 450, 25);
		AssertXAt(storyboard, translate, 650, 75);

		// Total: 2 reps * (200ms forward + 200ms reverse) = 800ms, so there is no third repetition.
		AssertXAt(storyboard, translate, 850, 0);

		storyboard.Stop();
	}

	/// <summary>
	/// Parity test: FillBehavior.Stop on the animation returns its value to base after completion.
	/// </summary>
	[TestMethod]
	public async Task When_Storyboard_FillBehavior_Stop_Returns_To_Base()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.Stop,
		}.BindTo(translate, nameof(translate.X));

		var storyboard = animation.ToStoryboard();

		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");

		// With FillBehavior.Stop, the value should return to the base value (0) after completion.
		Assert.AreEqual(0.0, translate.X, 0.01,
			$"FillBehavior.Stop should return value to base (0) after completion, was {translate.X}");
	}

	/// <summary>
	/// WinUI: StoryboardTests::CompletedEventWUC.
	/// Multiple animations with various configs (SpeedRatio, BeginTime, AutoReverse, RepeatBehavior)
	/// all fire Completed. This is a simplified port testing 5 representative configurations.
	/// </summary>
	[TestMethod]
	public async Task When_CompletedEvent_SpeedRatio_BeginTime_AutoReverse_RepeatCount()
	{
		// Config 1: Simple 300ms animation
		var t1 = new TranslateTransform();
		var b1 = new Border { Width = 10, Height = 10, RenderTransform = t1 };

		// Config 2: SpeedRatio=2 on storyboard (500ms at 2x = 250ms effective)
		var t2 = new TranslateTransform();
		var b2 = new Border { Width = 10, Height = 10, RenderTransform = t2 };

		// Config 3: BeginTime=200ms + 200ms animation
		var t3 = new TranslateTransform();
		var b3 = new Border { Width = 10, Height = 10, RenderTransform = t3 };

		// Config 4: AutoReverse (200ms forward + 200ms reverse = 400ms)
		var t4 = new TranslateTransform();
		var b4 = new Border { Width = 10, Height = 10, RenderTransform = t4 };

		// Config 5: RepeatBehavior(2) (200ms * 2 = 400ms)
		var t5 = new TranslateTransform();
		var b5 = new Border { Width = 10, Height = 10, RenderTransform = t5 };

		// Build the full tree upfront before setting as WindowContent
		var panel = new StackPanel();
		panel.Children.Add(b1);
		panel.Children.Add(b2);
		panel.Children.Add(b3);
		panel.Children.Add(b4);
		panel.Children.Add(b5);
		TestServices.WindowHelper.WindowContent = panel;
		await TestServices.WindowHelper.WaitForLoaded(panel);
		await TestServices.WindowHelper.WaitForIdle();

		var a1 = new DoubleAnimation
		{
			From = 0,
			To = 10,
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
		}.BindTo(t1, nameof(t1.X));
		var sb1 = a1.ToStoryboard();

		var a2 = new DoubleAnimation
		{
			From = 0,
			To = 10,
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
		}.BindTo(t2, nameof(t2.X));
		var sb2 = a2.ToStoryboard();
		sb2.SpeedRatio = 2;

		var a3 = new DoubleAnimation
		{
			From = 0,
			To = 10,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			BeginTime = TimeSpan.FromMilliseconds(200),
		}.BindTo(t3, nameof(t3.X));
		var sb3 = a3.ToStoryboard();

		var a4 = new DoubleAnimation
		{
			From = 0,
			To = 10,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
		}.BindTo(t4, nameof(t4.X));
		var sb4 = a4.ToStoryboard();
		sb4.AutoReverse = true;

		var a5 = new DoubleAnimation
		{
			From = 0,
			To = 10,
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
		}.BindTo(t5, nameof(t5.X));
		var sb5 = a5.ToStoryboard();
		sb5.RepeatBehavior = new RepeatBehavior(2);

		// Track completion for all 5 storyboards.
		bool c1 = false, c2 = false, c3 = false, c4 = false, c5 = false;
		sb1.Completed += (s, e) => c1 = true;
		sb2.Completed += (s, e) => c2 = true;
		sb3.Completed += (s, e) => c3 = true;
		sb4.Completed += (s, e) => c4 = true;
		sb5.Completed += (s, e) => c5 = true;

		// Start all 5 at once.
		sb1.Begin();
		sb2.Begin();
		sb3.Begin();
		sb4.Begin();
		sb5.Begin();

		await AnimationTestHelper.WaitForFrame(() => c1, "Config 1 (simple) should fire Completed");
		await AnimationTestHelper.WaitForFrame(() => c2, "Config 2 (SpeedRatio=2) should fire Completed");
		await AnimationTestHelper.WaitForFrame(() => c3, "Config 3 (BeginTime) should fire Completed");
		await AnimationTestHelper.WaitForFrame(() => c4, "Config 4 (AutoReverse) should fire Completed");
		await AnimationTestHelper.WaitForFrame(() => c5, "Config 5 (RepeatBehavior(2)) should fire Completed");
	}
}
