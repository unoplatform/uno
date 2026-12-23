using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation.TestPages;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>Reported issues of storyboards and animations.</summary>
[TestClass]
[RunsOnUIThread]
public class Given_AnimationIssues
{
	private static readonly TimeSpan _long = TimeSpan.FromMinutes(10);
	private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(50);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27051")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Zero_Length_Iterations_Repeat_Forever_Then_The_Value_Is_Held(bool repeatStoryboard)
	{
		var border = await LoadBorder();
		ObjectAnimationUsingKeyFrames animation = new() { Duration = TimeSpan.Zero, KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = "held" } } };
		var storyboard = CreateStoryboard(border, "Tag", animation);
		(repeatStoryboard ? storyboard : (Timeline)animation).RepeatBehavior = RepeatBehavior.Forever;

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => border.Tag is "held", "the value should apply");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual("held", border.Tag);
		storyboard.Stop();
		Assert.IsNull(border.Tag);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26407")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_SpeedRatio_Is_Set_Then_It_Scales_The_Time(bool onStoryboard)
	{
		var border = await LoadBorder();
		DoubleAnimation animation = new() { From = 1, To = 0.5, Duration = _long };
		var storyboard = CreateStoryboard(border, "Opacity", animation);
		(onStoryboard ? storyboard : (Timeline)animation).SpeedRatio = 6000;
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => completed, "ten minutes should pass in a tenth of a second");
		Assert.AreEqual(0.5, border.Opacity, 0.001);
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26405")]
	public async Task When_Paused_Storyboard_Seeks_Then_The_Value_Moves_And_Resume_Continues_From_There()
	{
		var border = await LoadBorder();
		var storyboard = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 1, To = 0, Duration = _long });
		storyboard.Begin();
		storyboard.Pause();
		await AnimationTestHelper.WaitForFrames();

		storyboard.Seek(_long / 2);

		await AnimationTestHelper.WaitForFrame(() => Math.Abs(border.Opacity - 0.5) < 0.0001, "the value of that time should apply");

		storyboard.Resume();

		await AnimationTestHelper.WaitForFrame(() => border.Opacity < 0.4999, "the animation should continue");
		Assert.IsTrue(border.Opacity > 0.4, $"The animation should continue from the middle, was {border.Opacity}");
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26405")]
	public async Task When_Running_Storyboard_Seeks_Then_It_Keeps_Running()
	{
		var border = await LoadBorder();
		var storyboard = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 1, To = 0, Duration = _long });
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrames();

		storyboard.Seek(_long / 2);

		await AnimationTestHelper.WaitForFrame(() => border.Opacity < 0.5, "the value should jump");
		var value = border.Opacity;
		await AnimationTestHelper.WaitForFrame(() => border.Opacity < value, "the animation should keep running");
		Assert.IsTrue(border.Opacity > 0.4, $"The animation should continue from the middle, was {border.Opacity}");

		var completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Seek(_long + _long);

		await AnimationTestHelper.WaitForFrame(() => completed, "seeking past the end should complete the storyboard");
		Assert.AreEqual(0, border.Opacity, 0.001);
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23002")]
	public async Task When_Color_KeyFrames_Target_A_Path_From_Code_Then_The_Color_Changes()
	{
		var border = await LoadBorder();
		ColorAnimationUsingKeyFrames animation = new() { KeyFrames = { new DiscreteColorKeyFrame { KeyTime = TimeSpan.Zero, Value = Colors.Blue } } };
		var storyboard = CreateStoryboard(border, "(Border.Background).(SolidColorBrush.Color)", animation);

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)border.Background).Color == Colors.Blue, "the color should change");
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25875")]
	public async Task When_Point_Is_Animated_Then_It_Changes()
	{
		EllipseGeometry ellipse = new() { Center = new Point(10, 10), RadiusX = 5, RadiusY = 5 };
		Path path = new() { Data = ellipse, Fill = new SolidColorBrush(Colors.Pink), Width = 50, Height = 50 };
		await Load(path);
		var animation = CreateStoryboard(ellipse, "Center", new PointAnimation { To = new Point(20, 30), Duration = _short, EnableDependentAnimation = true });
		PointAnimationUsingKeyFrames keyFrames = new() { EnableDependentAnimation = true, KeyFrames = { new LinearPointKeyFrame { KeyTime = _short, Value = new Point(30, 5) } } };
		var keyFrameAnimation = CreateStoryboard(ellipse, "Center", keyFrames);
		var origin = CreateStoryboard(path, "RenderTransformOrigin", new PointAnimation { To = new Point(0.5, 1), Duration = TimeSpan.Zero });

		animation.Begin();
		origin.Begin();
		await AnimationTestHelper.WaitForFrame(() => ellipse.Center == new Point(20, 30), "the animation should apply");
		await AnimationTestHelper.WaitForFrame(() => path.RenderTransformOrigin == new Point(0.5, 1), "the zero-duration animation should apply");

		keyFrameAnimation.Begin();
		await AnimationTestHelper.WaitForFrame(() => ellipse.Center == new Point(30, 5), "the key frame should apply");
		keyFrameAnimation.Stop();
		animation.Stop();
		origin.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25355")]
	public async Task When_First_KeyFrames_Are_At_Zero_Then_They_Apply_Together_On_The_First_Tick()
	{
		var border = await LoadBorder();
		ObjectAnimationUsingKeyFrames tag = new() { KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = "applied" } } };
		DoubleAnimationUsingKeyFrames opacity = new() { KeyFrames = { new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0.5 } } };
		var storyboard = CreateStoryboard(border, "Tag", tag);
		Storyboard.SetTarget(opacity, border);
		Storyboard.SetTargetProperty(opacity, "Opacity");
		storyboard.Children.Add(opacity);

		storyboard.Begin();

		Assert.IsNull(border.Tag, "Begin should not change the value.");
		Assert.AreEqual(1, border.Opacity, "Begin should not change the value.");
		await AnimationTestHelper.WaitForFrame(
			() =>
			{
				Assert.AreEqual(border.Tag is "applied", border.Opacity == 0.5, "Both values should apply on the same tick.");
				return border.Tag is "applied";
			},
			"the key frames should apply");
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25284")]
	public async Task When_KeyFrame_Animation_Replaces_Another_One_Then_It_Continues_From_Its_Value()
	{
		var border = await LoadBorder();
		var first = CreateStoryboard(border, "Opacity", new DoubleAnimation { To = 0.5, Duration = TimeSpan.Zero });
		first.Begin();
		await AnimationTestHelper.WaitForFrame(() => border.Opacity == 0.5, "the first animation should apply");
		DoubleAnimationUsingKeyFrames keyFrames = new() { KeyFrames = { new LinearDoubleKeyFrame { KeyTime = _long, Value = 0.2 } } };
		var second = CreateStoryboard(border, "Opacity", keyFrames);

		second.Begin();
		first.Stop();

		await AnimationTestHelper.WaitForFrame(() => border.Opacity < 0.5, "the second animation should run");
		Assert.IsTrue(border.Opacity > 0.4, $"The second animation should start from 0.5, was {border.Opacity}");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(0.45, border.Opacity, 0.05, "The second animation should start from 0.5.");
		second.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24928")]
	[DataRow("To", false)]
	[DataRow("FromTo", false)]
	[DataRow("KeyFrames", false)]
	[DataRow("To", true)]
	[DataRow("FromTo", true)]
	public async Task When_TargetProperty_Is_Missing_Or_Has_Another_Type_Then_Begin_Throws(string kind, bool wrongType)
	{
		var border = await LoadBorder();
		CompositeTransform transform = new();
		border.RenderTransform = transform;
		Timeline animation = kind switch
		{
			"To" => new DoubleAnimation { To = 50, Duration = _short },
			"FromTo" => new DoubleAnimation { From = 0, To = 50, Duration = _short },
			_ => new DoubleAnimationUsingKeyFrames { KeyFrames = { new LinearDoubleKeyFrame { KeyTime = _short, Value = 50 } } },
		};

		// CompositeTransform has a TranslateY, but no Y. Visibility is not a double.
		var storyboard = wrongType ? CreateStoryboard(border, "Visibility", animation) : CreateStoryboard(transform, "Y", animation);

		Exception error = null;
		try
		{
			storyboard.Begin();
		}
		catch (Exception e)
		{
			error = e;
		}

		Assert.IsNotNull(error, "Begin should throw.");
		Assert.IsNotInstanceOfType<InvalidCastException>(error);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24534")]
	public async Task When_Storyboard_Has_BeginTime_Then_It_Starts_Later()
	{
		var border = await LoadBorder();
		var later = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 0.5, To = 0.5, Duration = _short });
		later.BeginTime = _long;
		later.Begin();
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(1, border.Opacity);
		later.Stop();

		var soon = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 0.5, To = 0.5, Duration = _short });
		soon.BeginTime = _short;
		soon.Begin();
		await AnimationTestHelper.WaitForFrame(() => border.Opacity == 0.5, "the storyboard should start after its BeginTime");
		soon.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24335")]
	public async Task When_Storyboard_Is_In_Resources_Then_Its_TargetName_Is_Found()
	{
		AnimationIssuesControl control = new();
		await Load(control);

		((Storyboard)control.Resources["OpacityStoryboard"]).Begin();

		await AnimationTestHelper.WaitForFrame(() => control.Target.Opacity == 0.5, "the target should be animated");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24335")]
	public async Task When_Storyboard_Is_In_Resources_Of_Loaded_Xaml_Then_Its_TargetName_Is_Found()
	{
		var root = (Grid)XamlReader.Load("""
			<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid.Resources>
					<Storyboard x:Key="Board">
						<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0:0:0.05" />
					</Storyboard>
				</Grid.Resources>
				<Border x:Name="Target" Width="50" Height="50" Background="Pink" />
			</Grid>
			""");
		await Load(root);

		((Storyboard)root.Resources["Board"]).Begin();

		await AnimationTestHelper.WaitForFrame(() => root.Children[0].Opacity == 0.5, "the target should be animated");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_FillBehavior_Is_Stop_Then_The_Value_Is_Reset_At_The_End(bool onStoryboard)
	{
		var border = await LoadBorder();
		DoubleAnimation animation = new() { From = 0.5, To = 0.2, Duration = _short };
		var storyboard = CreateStoryboard(border, "Opacity", animation);
		(onStoryboard ? storyboard : (Timeline)animation).FillBehavior = FillBehavior.Stop;
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");
		await AnimationTestHelper.WaitForFrame(() => border.Opacity == 1, "the value should be reset");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/17596")]
	public async Task When_Dependent_Animation_Is_Not_Enabled_Then_Storyboard_Still_Completes()
	{
		AnimationIssuesControl control = new();
		await Load(control);
		var storyboard = (Storyboard)control.Resources["WidthStoryboard"];
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");
		Assert.AreEqual(50, control.Target.Width);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/10629")]
	public async Task When_Storyboard_Has_AutoReverse_Then_It_Ends_Where_It_Started()
	{
		var border = await LoadBorder();
		var storyboard = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 0.8, To = 0.2, Duration = _short });
		storyboard.AutoReverse = true;
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");
		Assert.AreEqual(0.8, border.Opacity, 0.001);
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/10629")]
	public async Task When_Repeated_Storyboard_Has_AutoReverse_Then_The_Value_Moves_Back()
	{
		var border = await LoadBorder();
		var storyboard = CreateStoryboard(border, "Opacity", new DoubleAnimation { From = 1, To = 0, Duration = TimeSpan.FromSeconds(0.5) });
		storyboard.AutoReverse = true;
		storyboard.RepeatBehavior = RepeatBehavior.Forever;

		storyboard.Begin();

		await WaitForReverse(() => border.Opacity, 0, 1);
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3434")]
	public async Task When_Repeated_Storyboard_Has_Its_Own_Duration_Then_Every_Iteration_Is_Cut_There()
	{
		AnimationIssuesControl control = new();
		await Load(control);
		var storyboard = (Storyboard)control.Resources["RepeatedStoryboard"];
		var (previous, restarts, lowest) = (1d, 0, 1d);

		storyboard.Begin();

		// The animation has the default duration of a second, of which an iteration shows the first 0.2.
		await AnimationTestHelper.WaitForFrame(
			() =>
			{
				var value = control.Target.Opacity;
				restarts += value > previous ? 1 : 0;
				(previous, lowest) = (value, Math.Min(value, lowest));
				return restarts == 3;
			},
			"the storyboard should repeat");
		Assert.IsTrue(lowest is >= 0.79 and < 1, $"The lowest value was {lowest}");
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/182")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Size_Is_Animated_Forever_Then_It_Repeats(bool autoReverse)
	{
		var border = await LoadBorder();
		var storyboard = CreateStoryboard(
			border,
			"Height",
			new DoubleAnimation { From = 0, To = 50, Duration = TimeSpan.FromSeconds(0.5), EnableDependentAnimation = true, AutoReverse = autoReverse, RepeatBehavior = RepeatBehavior.Forever });

		storyboard.Begin();

		if (autoReverse)
		{
			await WaitForReverse(() => border.Height, 0, 50);
		}
		else
		{
			var (previous, restarts) = (0d, 0);
			await AnimationTestHelper.WaitForFrame(
				() =>
				{
					var value = border.ActualHeight;
					restarts += value < previous ? 1 : 0;
					previous = value;
					return restarts == 3;
				},
				"the height should start again");
		}

		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/2948")]
	public async Task When_ColorAnimation_Has_EasingFunction_Then_It_Is_Used()
	{
		SolidColorBrush brush = new(Colors.Red);
		var border = await LoadBorder();
		border.Background = brush;

		// x^0 is 1: the final value from the start.
		var storyboard = CreateStoryboard(brush, "Color", new ColorAnimation { To = Colors.Blue, Duration = _long, EasingFunction = new PowerEase { Power = 0, EasingMode = EasingMode.EaseIn } });
		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => brush.Color == Colors.Blue, "the color should be eased");
		storyboard.Stop();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27171")]
	public async Task When_Bound_From_And_To_Change_Then_The_Running_Iteration_Uses_Them()
	{
		var (control, part) = await LoadStates();
		var transform = (CompositeTransform)part.RenderTransform;
		control.Tag = 0d;
		VisualStateManager.GoToState(control, "Bound", false);
		await AnimationTestHelper.WaitForFrames();

		control.Tag = 100d;

		await AnimationTestHelper.WaitForFrame(() => Math.Abs(transform.TranslateX - 100) < 0.01, "the new values should be used");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/5789")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Gradient_Stops_Are_Animated_Then_The_Gradient_Is_Redrawn(bool byName)
	{
		AnimationIssuesControl control = new();
		await Load(control);
		GradientStopCollection GetStops() => ((LinearGradientBrush)control.GradientTarget.Background).GradientStops;
		Storyboard storyboard = new();
		for (var i = 0; i < 2; i++)
		{
			ColorAnimation animation = new() { To = Colors.Blue, Duration = _short, EnableDependentAnimation = true };
			Storyboard.SetTarget(animation, byName ? GetStops()[i] : control.GradientTarget);
			Storyboard.SetTargetProperty(animation, byName ? "Color" : $"(Border.Background).(GradientBrush.GradientStops)[{i}].(GradientStop.Color)");
			storyboard.Children.Add(animation);
		}

		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => GetStops().All(stop => stop.Color == Colors.Blue), "both stops should be animated");
		await TestServices.WindowHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(control.GradientTarget);
		ImageAssert.HasColorAt(screenshot, screenshot.Width / 2f, screenshot.Height / 2f, Colors.Blue, tolerance: 5);
	}

	/// <summary>Waits until the value moved gradually from one end to the other and back.</summary>
	private static async Task WaitForReverse(Func<double> getValue, double from, double to)
	{
		var (previous, gradualUp, gradualDown) = (getValue(), 0, 0);
		var range = to - from;
		await AnimationTestHelper.WaitForFrame(
			() =>
			{
				var value = getValue();

				// A jump from one end to the other is a restart, not a step.
				if (Math.Abs(value - previous) < range * 0.4)
				{
					gradualUp += value > previous ? 1 : 0;
					gradualDown += value < previous ? 1 : 0;
				}

				previous = value;
				return gradualUp > 2 && gradualDown > 2;
			},
			$"the value should move in both directions, moved up {gradualUp} and down {gradualDown} times");
	}

	private static async Task<(ContentControl Control, Border Part)> LoadStates()
	{
		AnimationIssuesControl control = new();
		await Load(control);
		return (control.Templated, (Border)((FrameworkElement)VisualTreeHelper.GetChild(control.Templated, 0)).FindName("Part"));
	}

	private static async Task<Border> LoadBorder()
	{
		Border border = new() { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Pink) };
		await Load(border);
		return border;
	}

	private static async Task Load(FrameworkElement element)
	{
		TestServices.WindowHelper.WindowContent = element;
		await TestServices.WindowHelper.WaitForLoaded(element);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static Storyboard CreateStoryboard(DependencyObject target, string property, Timeline animation)
	{
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		return new() { Children = { animation } };
	}
}
