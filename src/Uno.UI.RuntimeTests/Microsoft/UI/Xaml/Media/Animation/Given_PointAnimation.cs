using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_PointAnimation
{
	private static void AssertCenterAt(Storyboard storyboard, EllipseGeometry ellipse, double milliseconds, double x, double y)
	{
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds));
		Assert.AreEqual(x, ellipse.Center.X, 0.01, $"X at {milliseconds} ms");
		Assert.AreEqual(y, ellipse.Center.Y, 0.01, $"Y at {milliseconds} ms");
	}

	[TestMethod]
	public async Task When_FromTo_AnimatesPoint()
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
			From = new Point(10, 20),
			To = new Point(100, 200),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		animation.ToStoryboard().Begin();

		await AnimationTestHelper.WaitForFrame(() => ellipse.Center == new Point(100, 200), "Center should reach (100,200)");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25455")]
	[DataRow("""<LineGeometry x:Name="Target" StartPoint="10,10" EndPoint="{0}" />""", "EndPoint", DisplayName = "Line end")]
	[DataRow("""<LineGeometry x:Name="Target" StartPoint="{0}" EndPoint="10,10" />""", "StartPoint", DisplayName = "Line start")]
	[DataRow("""<EllipseGeometry x:Name="Target" Center="{0}" RadiusX="10" RadiusY="10" />""", "Center", DisplayName = "Ellipse center")]
	[DataRow("""<PathGeometry><PathFigure x:Name="Target" StartPoint="{0}"><LineSegment Point="10,10" /></PathFigure></PathGeometry>""", "StartPoint", DisplayName = "Figure start")]
	[DataRow("""<PathGeometry><PathFigure StartPoint="10,10"><LineSegment x:Name="Target" Point="{0}" /></PathFigure></PathGeometry>""", "Point", DisplayName = "Line segment")]
	[DataRow("""<PathGeometry><PathFigure StartPoint="10,10"><ArcSegment x:Name="Target" Point="{0}" Size="200,200" /></PathFigure></PathGeometry>""", "Point", DisplayName = "Arc segment")]
	[DataRow("""<PathGeometry><PathFigure StartPoint="10,10"><BezierSegment x:Name="Target" Point1="20,10" Point2="30,20" Point3="{0}" /></PathFigure></PathGeometry>""", "Point3", DisplayName = "Bezier segment")]
	[DataRow("""<PathGeometry><PathFigure StartPoint="10,10"><QuadraticBezierSegment x:Name="Target" Point1="20,10" Point2="{0}" /></PathFigure></PathGeometry>""", "Point2", DisplayName = "Quadratic segment")]
	[DataRow("""<GeometryGroup><LineGeometry x:Name="Target" StartPoint="10,10" EndPoint="{0}" /></GeometryGroup>""", "EndPoint", DisplayName = "Line in a group")]
	public async Task When_Point_Of_A_Geometry_Is_Animated_Then_The_Path_Follows(string geometry, string property)
	{
		var animated = LoadPath(geometry.Replace("{0}", "40,30"));
		var expected = LoadPath(geometry.Replace("{0}", "150,90"));
		var animatedArea = Area(animated);
		var expectedArea = Area(expected);
		await UITestHelper.Load(new StackPanel { Children = { animatedArea, expectedArea } }, panel => panel.IsLoaded);
		var expectedImage = await UITestHelper.ScreenShot(expectedArea);
		await ImageAssert.AreNotEqualAsync(await UITestHelper.ScreenShot(animatedArea), expectedImage);

		var storyboard = (Storyboard)animated.Resources["Storyboard"];
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => storyboard.GetCurrentState() == ClockState.Filling, "The animation should end");
		await AnimationTestHelper.WaitForFrames();

		// WinUI's edge smoothing varies by a single step between two renders of the same curve.
		await ImageAssert.AreEqualAsync(await UITestHelper.ScreenShot(animatedArea), expectedImage, tolerance: 3);

		static Border Area(Path path) => new() { Width = 200, Height = 120, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = path };

		Path LoadPath(string data) => (Path)XamlReader.Load($"""
			<Path xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				  Stroke="Red"
				  StrokeThickness="4">
				<Path.Resources>
					<Storyboard x:Key="Storyboard">
						<PointAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="{property}" To="150,90" Duration="0" EnableDependentAnimation="True" />
					</Storyboard>
				</Path.Resources>
				<Path.Data>{data}</Path.Data>
			</Path>
			""");
	}

	[TestMethod]
	public async Task When_ToOnly_AnimatesFromCurrentValue()
	{
		var ellipse = new EllipseGeometry { Center = new Point(30, 40), RadiusX = 20, RadiusY = 20 };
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
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 150, 65, 70);
		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_By_AnimatesRelativeToCurrentValue()
	{
		var ellipse = new EllipseGeometry { Center = new Point(20, 30), RadiusX = 20, RadiusY = 20 };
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
			By = new Point(50, 70),
			Duration = new Duration(TimeSpan.FromMilliseconds(300)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// From (20,30) to (20+50,30+70)
		AssertCenterAt(storyboard, ellipse, 150, 45, 65);
		AssertCenterAt(storyboard, ellipse, 300, 70, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_AutoReverse_ReturnsToFrom()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Purple),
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
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// A third of the way there, then a third of the way back
		AssertCenterAt(storyboard, ellipse, 100, 40, 80);
		AssertCenterAt(storyboard, ellipse, 400, 70, 140);

		// After AutoReverse with HoldEnd, value returns to the From value
		AssertCenterAt(storyboard, ellipse, 10_000, 10, 20);
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Default_Duration_Is_One_Second()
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
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 500, 50, 50);
		AssertCenterAt(storyboard, ellipse, 10_000, 100, 100);
		Assert.AreEqual(1000, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_FillBehavior_Stop_ClearsValue()
	{
		var ellipse = new EllipseGeometry { Center = new Point(25, 35), RadiusX = 20, RadiusY = 20 };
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
			To = new Point(100, 100),
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			FillBehavior = FillBehavior.Stop,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		bool completed = false;
		var storyboard = animation.ToStoryboard();
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		// After FillBehavior.Stop, the value should return to the local value
		Assert.AreEqual(new Point(25, 35), ellipse.Center);
	}

	[TestMethod]
	public async Task When_EasingFunction_Applied()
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
			Duration = new Duration(TimeSpan.FromMilliseconds(500)),
			EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// With QuadraticEase.EaseIn, at 30% time, progress = 0.3^2 = 0.09 (9%)
		AssertCenterAt(storyboard, ellipse, 150, 9, 9);
		AssertCenterAt(storyboard, ellipse, 500, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Stop_While_Filling_ClearsValue()
	{
		var ellipse = new EllipseGeometry { Center = new Point(15, 25), RadiusX = 20, RadiusY = 20 };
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
			To = new Point(80, 90),
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the animation should complete");

		Assert.AreEqual(new Point(80, 90), ellipse.Center);

		storyboard.Stop();
		await WindowHelper.WaitForIdle();

		// After Stop, the value should return to the local value
		Assert.AreEqual(new Point(15, 25), ellipse.Center);
	}

	[TestMethod]
	public async Task When_RepeatBehavior_Count()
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
			To = new Point(50, 50),
			Duration = new Duration(TimeSpan.FromMilliseconds(200)),
			RepeatBehavior = new RepeatBehavior(3),
			FillBehavior = FillBehavior.HoldEnd,
			EnableDependentAnimation = true,
		}.BindTo(ellipse, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// The middle of each iteration
		AssertCenterAt(storyboard, ellipse, 100, 25, 25);
		AssertCenterAt(storyboard, ellipse, 300, 25, 25);
		AssertCenterAt(storyboard, ellipse, 500, 25, 25);

		// 3 iterations of 200ms = 600ms
		AssertCenterAt(storyboard, ellipse, 10_000, 50, 50);
		Assert.AreEqual(600, storyboard.GetCurrentTime().TotalMilliseconds, 1);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrames_LinearAndDiscrete()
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
			Value = new Point(100, 200),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		AssertCenterAt(storyboard, ellipse, 0, 10, 20);
		AssertCenterAt(storyboard, ellipse, 150, 55, 110);
		AssertCenterAt(storyboard, ellipse, 300, 100, 200);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrames_DiscreteAtTime0_AppliedImmediately()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Coral),
			Width = 200,
			Height = 200,
		};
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
			Value = new Point(50, 75),
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		animation.ToStoryboard().Begin();

		await AnimationTestHelper.WaitForFrame(() => ellipse.Center == new Point(50, 75), "Center should be (50,75)");
	}

	[TestMethod]
	public async Task When_KeyFrames_SplineInterpolation()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Violet),
			Width = 200,
			Height = 200,
		};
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
			KeySpline = new KeySpline { ControlPoint1 = new Point(0.0, 0.0), ControlPoint2 = new Point(1.0, 1.0) },
		});
		Storyboard.SetTarget(animation, ellipse);
		Storyboard.SetTargetProperty(animation, nameof(EllipseGeometry.Center));

		var storyboard = animation.ToStoryboard();
		storyboard.Begin();
		storyboard.Pause();

		// With linear key spline (0,0)-(1,1), the result is the same as linear, within the precision of the spline.
		storyboard.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(75));
		Assert.AreEqual(25.0, ellipse.Center.X, 0.5);
		Assert.AreEqual(25.0, ellipse.Center.Y, 0.5);

		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_KeyFrames_EasingFunction()
	{
		var ellipse = new EllipseGeometry { Center = new Point(0, 0), RadiusX = 20, RadiusY = 20 };
		var path = new Path
		{
			Data = ellipse,
			Fill = new SolidColorBrush(Microsoft.UI.Colors.Gold),
			Width = 200,
			Height = 200,
		};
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

		// EaseIn starts slow: 0.3^2 = 9% at 30% time
		AssertCenterAt(storyboard, ellipse, 90, 9, 9);
		AssertCenterAt(storyboard, ellipse, 300, 100, 100);

		storyboard.Stop();
	}
}
