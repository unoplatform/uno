using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Tests ported from WinUI PointAnimationTests.cpp for parity validation.
/// Source: dxaml/test/native/external/foundation/graphics/animation/PointAnimationTests.cpp
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_PointAnimation_Parity
{
	private static void AssertCenterAt(Storyboard storyboard, EllipseGeometry ellipse, double milliseconds, double x, double y)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(x, ellipse.Center.X, 0.01, $"X at {milliseconds} ms");
		Assert.AreEqual(y, ellipse.Center.Y, 0.01, $"Y at {milliseconds} ms");
	}

	/// <summary>
	/// Ported from PointAnimationTests::PauseSeekResume.
	/// One minute animation from (50,50) to (250,150). Play, pause (verify frozen),
	/// seek to near end, resume, verify completion at (250,150).
	/// </summary>
	[TestMethod]
	public async Task When_PauseSeekResume()
	{
		var ellipse = new EllipseGeometry { Center = new Point(50, 50), RadiusX = 50, RadiusY = 50 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Gold),
			Width = 300,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			To = new Point(250, 150),
			Duration = new Duration(TimeSpan.FromMinutes(1)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;

		// Begin and let it advance a bit
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(
			() => ellipse.Center.X > 50.0 && ellipse.Center.Y > 50.0,
			"center should move from (50,50)");

		storyboard.Pause();
		var pausedCenter = ellipse.Center;

		// Wait while paused and verify value stays frozen
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(pausedCenter, ellipse.Center, "While paused, center should not change");

		// Seek near end (95% of 1min = 57s): X = 50 + 0.95*200 = 240, Y = 50 + 0.95*100 = 145
		storyboard.Seek(TimeSpan.FromSeconds(57));
		await AnimationTestHelper.WaitForFrame(
			() => Math.Abs(ellipse.Center.X - 240.0) < 0.01 && Math.Abs(ellipse.Center.Y - 145.0) < 0.01,
			"center should be at (240,145) after seeking to 95%");

		// Resume and let it complete
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete after resume");
		Assert.AreEqual(new Point(250, 150), ellipse.Center);

		storyboard.Stop();
	}

	/// <summary>
	/// Ported from PointAnimationTests::NegativeTests.
	/// EnableDependentAnimation=false blocks the visual animation, but the
	/// storyboard still completes and fires the Completed event on WinUI.
	/// </summary>
	[TestMethod]
	public async Task When_EnableDependentAnimation_False_Blocks()
	{
		var ellipse = new EllipseGeometry { Center = new Point(50, 50), RadiusX = 50, RadiusY = 50 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Gold),
			Width = 300,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			To = new Point(250, 150),
			Duration = new Duration(TimeSpan.FromMilliseconds(100)),
			EnableDependentAnimation = false,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		// WinUI fires Completed even when the animation is blocked by EnableDependentAnimation=false
		await AnimationTestHelper.WaitForFrame(() => completed,
			"Completed event should fire even when EnableDependentAnimation is false");

		// The animation should NOT have changed the value — it was blocked
		Assert.AreEqual(new Point(50, 50), ellipse.Center);

		storyboard.Stop();
	}

	/// <summary>
	/// SpeedRatio=2 on the storyboard plays a 1s Point animation in 500 ms.
	/// </summary>
	[TestMethod]
	public async Task When_SpeedRatio_2x()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Red),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(1000)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.SpeedRatio = 2.0;

		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 250, 50, 50);
		AssertCenterAt(storyboard, ellipse, 500, 100, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// SpeedRatio=0.5 on the storyboard plays a 500ms Point animation in 1s.
	/// </summary>
	[TestMethod]
	public async Task When_SpeedRatio_Half()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Blue),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.SpeedRatio = 0.5;

		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 500, 50, 50);
		AssertCenterAt(storyboard, ellipse, 1000, 100, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// FillBehavior.HoldEnd should maintain the To point after completion.
	/// </summary>
	[TestMethod]
	public async Task When_FillBehavior_HoldEnd_Holds_Point()
	{
		var ellipse = new EllipseGeometry { Center = new Point(10, 20), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Green),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(10, 20),
			To = new Point(150, 180),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// Verify held at To value
		Assert.AreEqual(new Point(150, 180), ellipse.Center);

		// Wait a bit more and verify it's still held
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(new Point(150, 180), ellipse.Center, "Should still be held after waiting");
	}

	/// <summary>
	/// FillBehavior.Stop should revert to the local Point value after completion.
	/// Ported from PointAnimationTests::PointAnimationBasic (FillBehavior.Stop section).
	/// </summary>
	[TestMethod]
	public async Task When_FillBehavior_Stop_Returns_To_Base()
	{
		var ellipse = new EllipseGeometry { Center = new Point(50, 50), RadiusX = 50, RadiusY = 50 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Gold),
			Width = 300,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			To = new Point(250, 150),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.Stop,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// After FillBehavior.Stop, value should revert to local (50,50)
		Assert.AreEqual(new Point(50, 50), ellipse.Center);
	}

	/// <summary>
	/// HoldEnd fill, then Stop storyboard should return to local value.
	/// Ported from PointAnimationTests::PointAnimationBasic (Stop after fill).
	/// </summary>
	[TestMethod]
	public async Task When_FillBehavior_HoldEnd_Then_Stop_Clears()
	{
		var ellipse = new EllipseGeometry { Center = new Point(50, 50), RadiusX = 50, RadiusY = 50 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Gold),
			Width = 300,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			To = new Point(250, 150),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// Verify fill holds the To value
		Assert.AreEqual(new Point(250, 150), ellipse.Center);

		// Stop the storyboard - should clear the fill and return to local value
		storyboard.Stop();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(new Point(50, 50), ellipse.Center);
	}

	/// <summary>
	/// BeginTime=300ms should delay the start of the animation.
	/// Verify the point hasn't moved at 200ms, then verify the rest of the animation.
	/// </summary>
	[TestMethod]
	public async Task When_BeginTime_Delays_Start()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Orange),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			BeginTime = TimeSpan.FromMilliseconds(300),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 200, 0, 0);
		AssertCenterAt(storyboard, ellipse, 450, 50, 50);
		AssertCenterAt(storyboard, ellipse, 10_000, 100, 100);
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// RepeatBehavior(2) + AutoReverse: 2 full cycles, ends at From.
	/// Each cycle is forward+reverse, so 2 reps * (300ms forward + 300ms reverse) = 1200ms total.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatCount_With_AutoReverse()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Teal),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(10, 20),
			To = new Point(100, 200),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			AutoReverse = true,
			RepeatBehavior = new RepeatBehavior(2),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// 100 ms into the forward and the reverse part of both cycles
		AssertCenterAt(storyboard, ellipse, 100, 40, 80);
		AssertCenterAt(storyboard, ellipse, 400, 70, 140);
		AssertCenterAt(storyboard, ellipse, 700, 40, 80);
		AssertCenterAt(storyboard, ellipse, 1000, 70, 140);

		// After 2 reps with AutoReverse, value ends at From
		AssertCenterAt(storyboard, ellipse, 10_000, 10, 20);
		Assert.AreEqual(1200, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	/// <summary>
	/// RepeatBehavior.Forever: values keep changing, Completed never fires.
	/// </summary>
	[TestMethod]
	public async Task When_RepeatForever_NeverCompletes()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Cyan),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			RepeatBehavior = RepeatBehavior.Forever,
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		try
		{
			// The middle of the 101st cycle
			storyboard.Pause();
			AssertCenterAt(storyboard, ellipse, 100.5 * 300, 50, 50);
			storyboard.Resume();

			// X only goes up within a cycle, so a lower value means that the next one started.
			await AnimationTestHelper.WaitForFrame(() => ellipse.Center.X < 50, "the animation should start another cycle");
			await AnimationTestHelper.WaitForFrames();
			Assert.IsFalse(completed, "Forever animation should not fire Completed");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	/// <summary>
	/// BounceEase on Point animation, verify it is applied and reaches final value.
	/// </summary>
	[TestMethod]
	public async Task When_EasingFunction_BounceEase()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Pink),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(600)),
			EasingFunction = new BounceEase { Bounces = 3, Bounciness = 2 },
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 300, 53.125, 53.125);
		AssertCenterAt(storyboard, ellipse, 600, 100, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// ElasticEase on Point animation, verify it is applied and reaches final value.
	/// </summary>
	[TestMethod]
	public async Task When_EasingFunction_ElasticEase()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Yellow),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(0, 0),
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(600)),
			EasingFunction = new ElasticEase { Oscillations = 3, Springiness = 3 },
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// It overshoots on the way.
		AssertCenterAt(storyboard, ellipse, 300, 112.9, 112.9);
		AssertCenterAt(storyboard, ellipse, 600, 100, 100);

		storyboard.Stop();
	}

	/// <summary>
	/// Duration=0 should jump directly to the To point.
	/// </summary>
	[TestMethod]
	public async Task When_ZeroDuration_Jumps()
	{
		var ellipse = new EllipseGeometry { Center = new Point(10, 20), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Brown),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(10, 20),
			To = new Point(80, 90),
			Duration = new Duration(TimeSpan.Zero),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		Assert.AreEqual(new Point(80, 90), ellipse.Center);
	}

	/// <summary>
	/// By=(30,40) with current=(10,20) should animate to (40,60).
	/// Both X and Y components should be animated by the By offset.
	/// </summary>
	[TestMethod]
	public async Task When_By_Animates_Both_Components()
	{
		var ellipse = new EllipseGeometry { Center = new Point(10, 20), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Magenta),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			By = new Point(30, 40),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 150, 25, 40);
		AssertCenterAt(storyboard, ellipse, 300, 40, 60);

		storyboard.Stop();
	}

	/// <summary>
	/// From=(10,10), By=(50,90) with no To should animate to (60,100).
	/// By is added to the From value.
	/// </summary>
	[TestMethod]
	public async Task When_From_And_By_No_To()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Lime),
			Width = 200,
			Height = 200,
		};
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimation
		{
			From = new Point(10, 10),
			By = new Point(50, 90),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 150, 35, 55);
		AssertCenterAt(storyboard, ellipse, 300, 60, 100);

		storyboard.Stop();
	}
}
