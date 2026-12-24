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

[TestClass]
[RunsOnUIThread]
public class Given_PointAnimationUsingKeyFrames_Parity
{
	private (EllipseGeometry ellipse, Path path) CreateEllipsePath(Point initialCenter)
	{
		var ellipse = new EllipseGeometry { Center = initialCenter, RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Red),
			Width = 300,
			Height = 300,
		};
		return (ellipse, path);
	}

	private static void AssertCenterAt(Storyboard storyboard, EllipseGeometry ellipse, double milliseconds, double x, double y, double tolerance = 0.01)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(x, ellipse.Center.X, tolerance, $"X at {milliseconds} ms");
		Assert.AreEqual(y, ellipse.Center.Y, tolerance, $"Y at {milliseconds} ms");
	}

	[TestMethod]
	public async Task When_Linear_KeyFrames_Interpolate_XY()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)),
			Value = new Point(50, 50),
		});
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = new Point(100, 200),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// The middle of each segment
		AssertCenterAt(storyboard, ellipse, 75, 25, 25);
		AssertCenterAt(storyboard, ellipse, 225, 75, 125);
		AssertCenterAt(storyboard, ellipse, 300, 100, 200);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Mixed_Discrete_And_Linear_Point()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new DiscretePointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = new Point(10, 20),
		});
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = new Point(100, 100),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 0, 10, 20);
		AssertCenterAt(storyboard, ellipse, 150, 55, 60);
		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_RepeatCount_With_PointKeyFrames()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			RepeatBehavior = new RepeatBehavior(2),
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = new Point(50, 50),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// The middle of each iteration
		AssertCenterAt(storyboard, ellipse, 100, 25, 25);
		AssertCenterAt(storyboard, ellipse, 300, 25, 25);

		AssertCenterAt(storyboard, ellipse, 10_000, 50, 50);
		Assert.AreEqual(400, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_AutoReverse_With_PointKeyFrames()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			AutoReverse = true,
			FillBehavior = FillBehavior.HoldEnd,
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = new Point(100, 100),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 50, 25, 25);
		AssertCenterAt(storyboard, ellipse, 250, 75, 75);

		// AutoReverse should return to starting point (0,0)
		AssertCenterAt(storyboard, ellipse, 10_000, 0, 0);
		Assert.AreEqual(400, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_FillBehavior_Stop_PointKeyFrames()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(25, 35));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			FillBehavior = FillBehavior.Stop,
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)),
			Value = new Point(100, 100),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// FillBehavior.Stop should return to local value
		Assert.AreEqual(new Point(25, 35), ellipse.Center);
	}

	[TestMethod]
	public async Task When_Pause_Resume_PointKeyFrames()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMinutes(2)),
			Value = new Point(100, 200),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();

		// Let it run a bit from the middle then pause
		AssertCenterAt(storyboard, ellipse, 60_000, 50, 100);
		await AnimationTestHelper.WaitForFrame(() => ellipse.Center.X > 50, "Center should start moving");
		storyboard.Pause();

		var frozenCenter = ellipse.Center;
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(frozenCenter, ellipse.Center, "Center should be frozen while paused");

		// If it started over instead, it would need a minute to get here.
		storyboard.Resume();
		await AnimationTestHelper.WaitForFrame(
			() => ellipse.Center.X > frozenCenter.X && ellipse.Center.Y > frozenCenter.Y,
			"Center should move on after resume");

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_SplinePointKeyFrame_Applied()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new SplinePointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = new Point(100, 100),
			KeySpline = new KeySpline
			{
				ControlPoint1 = new Point(0.5, 0),
				ControlPoint2 = new Point(0.5, 1),
			},
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// Slow at both ends, so below 25 at 25% and above 75 at 75%
		AssertCenterAt(storyboard, ellipse, 75, 10.6, 10.6, tolerance: 0.5);
		AssertCenterAt(storyboard, ellipse, 225, 89.4, 89.4, tolerance: 0.5);
		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_EasingPointKeyFrame_Applied()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new EasingPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
			Value = new Point(100, 100),
			EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// 0.5^2 = 25% at 50% time
		AssertCenterAt(storyboard, ellipse, 150, 25, 25);
		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Single_DiscretePointKeyFrame_At_Zero()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
		};
		animation.KeyFrames.Add(new DiscretePointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
			Value = new Point(42, 84),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(
			() => ellipse.Center == new Point(42, 84),
			"Center should be (42,84) after discrete keyframe at time 0");
	}

	[TestMethod]
	public async Task When_PointKeyFrame_SpeedRatio()
	{
		var (ellipse, path) = CreateEllipsePath(new Point(0, 0));
		WindowHelper.WindowContent = path;
		await WindowHelper.WaitForLoaded(path);
		await WindowHelper.WaitForIdle();

		var animation = new PointAnimationUsingKeyFrames
		{
			EnableDependentAnimation = true,
			SpeedRatio = 2.0,
		};
		animation.KeyFrames.Add(new LinearPointKeyFrame
		{
			KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)),
			Value = new Point(100, 100),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// SpeedRatio=2 halves the 400ms duration of the animation, and so the one of its storyboard.
		AssertCenterAt(storyboard, ellipse, 100, 50, 50);
		AssertCenterAt(storyboard, ellipse, 10_000, 100, 100);
		Assert.AreEqual(200, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}
}
