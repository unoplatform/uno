using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Private.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

[TestClass]
[RunsOnUIThread]
public class Given_Storyboard
{
	// For the waits that span a whole animation, which takes longer than its duration on a busy machine.
	private const int AnimationTimeoutMS = 5000;

	// TODO Uno: paths set from code need the namespaces that the XAML compiler adds, or the cloned brush is not animated (#23002).
#if HAS_UNO
	private const string BackgroundColorPath = "(Microsoft.UI.Xaml.Controls:Border.Background).(Microsoft.UI.Xaml.Media:SolidColorBrush.Color)";
#else
	private const string BackgroundColorPath = "(Border.Background).(SolidColorBrush.Color)";
#endif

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
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(target.Foreground, red));

			// A local value set after the animation wins while it is filling.
			target.Foreground = blue;
			Assert.AreSame(blue, target.Foreground);

			// Restarting re-applies the very value the animated slot already holds, which must retake precedence.
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(target.Foreground, red), message: "The restarted animation should win over the older local value.");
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

			await TestServices.WindowHelper.WaitFor(() => completed, message: "Skipping a running storyboard to its fill should complete it.");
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
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_Storyboard_FillBehavior(FillBehavior fillBehavior)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(fillBehavior);
		var inCompleted = new List<(double Width, double Opacity, ClockState State)>();
		storyboard.Completed += (s, e) => inCompleted.Add((target.Width, target.Opacity, storyboard.GetCurrentState()));

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => inCompleted.Count > 0, AnimationTimeoutMS);

			// The values are already released, or held, when Completed is raised.
			AssertEndState(inCompleted[0], fillBehavior);

			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), fillBehavior);
			Assert.HasCount(1, inCompleted);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_Storyboard_FillBehavior_Stop_Repeats()
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(FillBehavior.Stop);
		storyboard.RepeatBehavior = new RepeatBehavior(3);
		var completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;
		var animated = false;
		var releasedWhileRunning = false;
		target.RegisterPropertyChangedCallback(FrameworkElement.WidthProperty, (s, e) =>
		{
			animated |= Math.Abs(target.Width - 154) < 0.001;
			releasedWhileRunning |= double.IsNaN(target.Width) && storyboard.GetCurrentState() == ClockState.Active && completedCount == 0;
		});

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => completedCount > 0, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, completedCount);
			Assert.IsTrue(animated);
			Assert.IsFalse(releasedWhileRunning, "The values should only be released after the last iteration.");
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), FillBehavior.Stop);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.Stop, FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.HoldEnd, FillBehavior.Stop)]
	public async Task When_Nested_Storyboard_FillBehavior_Stop(FillBehavior outerFillBehavior, FillBehavior innerFillBehavior)
	{
		var (target, inner) = await CreateFillingChildrenStoryboard(innerFillBehavior);
		var outer = new Storyboard { FillBehavior = outerFillBehavior, Children = { inner } };
		var completed = false;
		outer.Completed += (s, e) => completed = true;

		try
		{
			outer.Begin();
			await TestServices.WindowHelper.WaitFor(() => completed, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(double.NaN, target.Width);
			Assert.AreEqual(1, target.Opacity);

			// The state only depends on the storyboard's own FillBehavior, even when no child holds a value.
			Assert.AreEqual(outerFillBehavior == FillBehavior.Stop ? ClockState.Stopped : ClockState.Filling, outer.GetCurrentState());
		}
		finally
		{
			outer.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Storyboard_FillBehavior_Stop_SkipToFill(bool runningChildFirst)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(FillBehavior.Stop, TimeSpan.FromSeconds(30));
		if (runningChildFirst)
		{
			var endedChild = storyboard.Children[0];
			storyboard.Children.RemoveAt(0);
			storyboard.Children.Add(endedChild);
		}

		var completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 154) < 0.001);

			storyboard.SkipToFill();
			await TestServices.WindowHelper.WaitFor(() => completedCount > 0);
			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), FillBehavior.Stop);

			// There is no fill to skip to once the storyboard has stopped.
			storyboard.SkipToFill();
			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), FillBehavior.Stop);
			Assert.AreEqual(1, completedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_Paused_Storyboard_SkipToFill(FillBehavior fillBehavior)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(fillBehavior, TimeSpan.FromSeconds(3));
		var completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 154) < 0.001 && target.Opacity < 0.99, AnimationTimeoutMS);
			storyboard.Pause();
			await TestServices.WindowHelper.WaitForIdle();

			// The values move to the end, but the storyboard stays paused and doesn't end yet.
			storyboard.SkipToFill();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual((154d, 0.5d, ClockState.Active, 0), (target.Width, target.Opacity, storyboard.GetCurrentState(), completedCount));

			storyboard.Resume();
			await TestServices.WindowHelper.WaitFor(() => completedCount > 0, 10000);
			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), fillBehavior);
			Assert.AreEqual(1, completedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_Paused_Storyboard_SkipToFill_Paused_Again_After_Resume(FillBehavior fillBehavior)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(fillBehavior, TimeSpan.FromSeconds(3));
		var completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 154) < 0.001 && target.Opacity < 0.99, AnimationTimeoutMS);
			storyboard.Pause();
			await TestServices.WindowHelper.WaitForIdle();
			storyboard.SkipToFill();
			await TestServices.WindowHelper.WaitForIdle();

			// Paused again before it ends: it stays paused until the next Resume.
			storyboard.Resume();
			storyboard.Pause();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual((154d, 0.5d, ClockState.Active, 0), (target.Width, target.Opacity, storyboard.GetCurrentState(), completedCount));

			storyboard.Resume();
			await TestServices.WindowHelper.WaitFor(() => completedCount > 0, 10000);
			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), fillBehavior);
			Assert.AreEqual(1, completedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_Ended_Storyboard_Paused_And_Resumed(FillBehavior fillBehavior)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(fillBehavior);
		var completedCount = 0;
		storyboard.Completed += (s, e) => completedCount++;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => completedCount > 0, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();

			storyboard.Pause();
			await TestServices.WindowHelper.WaitForIdle();
			storyboard.Resume();
			await TestServices.WindowHelper.WaitForIdle();
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), fillBehavior);
			Assert.AreEqual(1, completedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_Storyboard_FillBehavior_Stop_Restarted_From_Completed()
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(FillBehavior.Stop);
		var completedCount = 0;
		var animatedCount = 0;
		var restartedState = ClockState.Stopped;
		target.RegisterPropertyChangedCallback(FrameworkElement.WidthProperty, (s, e) => animatedCount += Math.Abs(target.Width - 154) < 0.001 ? 1 : 0);
		storyboard.Completed += (s, e) =>
		{
			if (++completedCount == 1)
			{
				storyboard.Begin();
				restartedState = storyboard.GetCurrentState();
			}
		};

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => completedCount == 2, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(ClockState.Active, restartedState);
			Assert.AreEqual(2, animatedCount, "The restarted storyboard should animate again.");
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), FillBehavior.Stop);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(FillBehavior.HoldEnd)]
	[DataRow(FillBehavior.Stop)]
	public async Task When_Storyboard_Restarted_From_Child_Completed(FillBehavior fillBehavior)
	{
		var (target, storyboard) = await CreateFillingChildrenStoryboard(fillBehavior, TimeSpan.FromSeconds(1));
		var opacity = storyboard.Children[1];
		var childCompletedCount = 0;
		opacity.Completed += (s, e) =>
		{
			if (++childCompletedCount == 1)
			{
				storyboard.Begin();
			}
		};

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => childCompletedCount > 0, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitFor(() => target.Opacity is > 0.5 and < 1, message: "The restarted storyboard should animate again.");
			Assert.AreEqual(ClockState.Active, storyboard.GetCurrentState());

			await TestServices.WindowHelper.WaitFor(() => childCompletedCount > 1, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(2, childCompletedCount);
			AssertEndState((target.Width, target.Opacity, storyboard.GetCurrentState()), fillBehavior);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Property_Taken_Over_Ended_Storyboard_Keeps_New_Value(bool stopExplicitly)
	{
		var (target, first) = await CreateFillingChildrenStoryboard(FillBehavior.Stop, TimeSpan.FromSeconds(1));
		var second = CreateAnimationStoryboard(target, "Width", CreateObjectAnimation(77d));
		var completed = false;
		first.Completed += (s, e) => completed = true;

		try
		{
			first.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 154) < 0.001);

			second.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 77) < 0.001);

			if (stopExplicitly)
			{
				first.Stop();
			}
			else
			{
				await TestServices.WindowHelper.WaitFor(() => completed, AnimationTimeoutMS);
			}

			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(77, target.Width, "Only the storyboard that controls the property may clear it.");
			Assert.AreEqual(1, target.Opacity, "The property that was not taken over should be released.");

			second.Stop();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(double.NaN, target.Width);
		}
		finally
		{
			first.Stop();
			second.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(false, "Opacity")]
	[DataRow(true, "Opacity")]
	[DataRow(false, "(UIElement.Opacity)")]
	public async Task When_Property_Taken_Over_Running_Double_Animation_Stops_Writing(bool useKeyFrames, string secondPath)
	{
		var target = new Border { Width = 20, Height = 20 };
		await UITestHelper.Load(target);

		Timeline running = useKeyFrames
			? new DoubleAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new LinearDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0.4 },
					new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(30), Value = 0.1 },
				},
			}
			: new DoubleAnimation { From = 0.4, To = 0.1, Duration = TimeSpan.FromSeconds(30) };
		var first = CreateAnimationStoryboard(target, "Opacity", running);
		var second = CreateAnimationStoryboard(target, secondPath, CreateObjectAnimation(0.75));

		try
		{
			first.Begin();
			await TestServices.WindowHelper.WaitFor(() => target.Opacity < 0.41);

			second.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Opacity - 0.75) < 0.001);
			// Let the first animation tick, which it would write on if it still controlled the property.
			await UITestHelper.WaitForRender(frameCount: 10);
			Assert.AreEqual(0.75, target.Opacity, "The first animation no longer controls the property.");

			first.Stop();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0.75, target.Opacity);

			second.Stop();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(1, target.Opacity);
		}
		finally
		{
			first.Stop();
			second.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Property_Taken_Over_Running_Color_Animation_Stops_Writing(bool useKeyFrames)
	{
		var target = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		await UITestHelper.Load(target);

		Timeline CreateColorAnimation(Windows.UI.Color color, TimeSpan duration) => useKeyFrames
			? new ColorAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new LinearColorKeyFrame { KeyTime = TimeSpan.Zero, Value = color },
					new LinearColorKeyFrame { KeyTime = duration, Value = color },
				},
			}
			: new ColorAnimation { From = color, To = color, Duration = duration };

		var first = CreateAnimationStoryboard(target, BackgroundColorPath, CreateColorAnimation(Microsoft.UI.Colors.Green, TimeSpan.FromSeconds(30)));
		var second = CreateAnimationStoryboard(target, BackgroundColorPath, CreateColorAnimation(Microsoft.UI.Colors.Blue, TimeSpan.FromMilliseconds(50)));
		Windows.UI.Color GetColor() => ((SolidColorBrush)target.Background).Color;

		try
		{
			first.Begin();
			await TestServices.WindowHelper.WaitFor(() => GetColor() == Microsoft.UI.Colors.Green);

			second.Begin();
			await TestServices.WindowHelper.WaitFor(() => second.GetCurrentState() == ClockState.Filling);
			// Let the first animation tick, which it would write on if it still controlled the property.
			await UITestHelper.WaitForRender(frameCount: 10);
			Assert.AreEqual(Microsoft.UI.Colors.Blue, GetColor(), "The first animation no longer controls the color.");

			first.Stop();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(Microsoft.UI.Colors.Blue, GetColor());

			second.Stop();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(Microsoft.UI.Colors.Red, GetColor());
		}
		finally
		{
			first.Stop();
			second.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_Color_KeyFrames_Share_Brush_Both_Animate()
	{
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		var first = new Border { Width = 20, Height = 20, Background = brush };
		var second = new Border { Width = 20, Height = 20, Background = brush };
		await UITestHelper.Load(new StackPanel { Children = { first, second } });

		Storyboard CreateColorStoryboard(Border target, Windows.UI.Color color) => CreateAnimationStoryboard(
			target,
			BackgroundColorPath,
			new ColorAnimationUsingKeyFrames { KeyFrames = { new DiscreteColorKeyFrame { KeyTime = TimeSpan.Zero, Value = color } } });
		var firstStoryboard = CreateColorStoryboard(first, Microsoft.UI.Colors.Green);
		var secondStoryboard = CreateColorStoryboard(second, Microsoft.UI.Colors.Blue);

		try
		{
			firstStoryboard.Begin();
			secondStoryboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => ((SolidColorBrush)second.Background).Color == Microsoft.UI.Colors.Blue);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(Microsoft.UI.Colors.Green, ((SolidColorBrush)first.Background).Color);
		}
		finally
		{
			firstStoryboard.Stop();
			secondStoryboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Stopped_Right_After_Taking_Over_Value_Is_Released(bool isColor)
	{
		var target = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		await UITestHelper.Load(target);

		Storyboard Create(double opacity, Windows.UI.Color color) => isColor
			? CreateAnimationStoryboard(target, BackgroundColorPath, new ColorAnimationUsingKeyFrames { KeyFrames = { new DiscreteColorKeyFrame { KeyTime = TimeSpan.Zero, Value = color } } })
			: CreateAnimationStoryboard(target, "Opacity", new DoubleAnimationUsingKeyFrames { KeyFrames = { new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = opacity } } });
		(double, Windows.UI.Color) GetValues() => (target.Opacity, ((SolidColorBrush)target.Background).Color);
		var initial = GetValues();
		var first = Create(0.5, Microsoft.UI.Colors.Green);
		var second = Create(0.25, Microsoft.UI.Colors.Blue);

		try
		{
			first.Begin();
			await TestServices.WindowHelper.WaitFor(() => GetValues() != initial);
			await TestServices.WindowHelper.WaitForIdle();

			second.Begin();
			second.Stop();
			first.Stop();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(initial, GetValues());
		}
		finally
		{
			first.Stop();
			second.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_State_Setter_Applied_During_Storyboard_Setter_Value_Is_Kept()
	{
		var control = (ContentControl)XamlReader.Load(
			"""
			<ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentControl.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="TestStates">
									<VisualState x:Name="First" />
									<VisualState x:Name="Second">
										<VisualState.Setters>
											<Setter Target="Target.Width" Value="77" />
										</VisualState.Setters>
									</VisualState>
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<Border x:Name="Target" Height="20" />
						</Grid>
					</ControlTemplate>
				</ContentControl.Template>
			</ContentControl>
			""");
		await UITestHelper.Load(control, x => x.IsLoaded);
		var target = (Border)control.FindVisualChildByName("Target");
		VisualStateManager.GoToState(control, "First", useTransitions: false);

		var width = CreateObjectAnimation(154d);
		var opacity = new DoubleAnimation { From = 1, To = 0.5, Duration = TimeSpan.FromSeconds(1) };
		var storyboard = CreateAnimationStoryboard(target, "Width", width);
		Storyboard.SetTarget(opacity, target);
		Storyboard.SetTargetProperty(opacity, "Opacity");
		storyboard.Children.Add(opacity);
		storyboard.FillBehavior = FillBehavior.Stop;
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;

		try
		{
			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 154) < 0.001);

			VisualStateManager.GoToState(control, "Second", useTransitions: false);
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Width - 77) < 0.001);

			await TestServices.WindowHelper.WaitFor(() => completed, AnimationTimeoutMS);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(77, target.Width, "The ended storyboard no longer controls the property.");

			VisualStateManager.GoToState(control, "First", useTransitions: false);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(double.NaN, target.Width);
		}
		finally
		{
			storyboard.Stop();
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private static ObjectAnimationUsingKeyFrames CreateObjectAnimation(object value)
		=> new() { KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = value } } };

	private static Storyboard CreateAnimationStoryboard(DependencyObject target, string path, Timeline animation)
	{
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, path);
		return new Storyboard { Children = { animation } };
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_Transition_Storyboard_FillBehavior_Stop_Hands_Over_To_State()
	{
		var (control, target) = await LoadControlWithStopTransition("0:0:1");
		var transitionApplied = RecordWidth(target, 154);

		try
		{
			VisualStateManager.GoToState(control, "Second", useTransitions: true);
			await TestServices.WindowHelper.WaitFor(() => transitionApplied() && double.IsNaN(target.Width), AnimationTimeoutMS, "The transition should release its values.");
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Opacity - 0.25) < 0.001, message: "The state's own value should apply after the transition.");

			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0.25, target.Opacity, 0.001);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22633")]
	public async Task When_Same_State_Requested_During_FillBehavior_Stop_Transition()
	{
		var (control, target) = await LoadControlWithStopTransition("0:0:30");
		var transitionApplied = RecordWidth(target, 154);

		try
		{
			VisualStateManager.GoToState(control, "Second", useTransitions: true);
			await TestServices.WindowHelper.WaitFor(transitionApplied);

			// Without transitions, going to the state again completes the running transition.
			VisualStateManager.GoToState(control, "Second", useTransitions: false);
			await TestServices.WindowHelper.WaitFor(() => Math.Abs(target.Opacity - 0.25) < 0.001, message: "The state's own value should apply after the transition.");
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(double.NaN, target.Width);
			Assert.AreEqual(0.25, target.Opacity, 0.001);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	// With animations turned off, as on some CI agents, WinUI skips transitions to their end right away,
	// so the transition's values may be gone before a wait can see them.
	private static Func<bool> RecordWidth(FrameworkElement target, double width)
	{
		var seen = false;
		target.RegisterPropertyChangedCallback(FrameworkElement.WidthProperty, (s, e) => seen |= Math.Abs(target.Width - width) < 0.001);
		return () => seen;
	}

	private static async Task<(ContentControl Control, Border Target)> LoadControlWithStopTransition(string duration)
	{
		var control = (ContentControl)XamlReader.Load(
			$$"""
			<ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentControl.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="TestStates">
									<VisualStateGroup.Transitions>
										<VisualTransition From="First" To="Second">
											<Storyboard FillBehavior="Stop">
												<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" From="0.5" To="0.25" Duration="{{duration}}" />
												<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Target" Storyboard.TargetProperty="Width">
													<DiscreteObjectKeyFrame KeyTime="0" Value="154" />
												</ObjectAnimationUsingKeyFrames>
											</Storyboard>
										</VisualTransition>
									</VisualStateGroup.Transitions>
									<VisualState x:Name="First" />
									<VisualState x:Name="Second">
										<Storyboard>
											<DoubleAnimationUsingKeyFrames Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity">
												<DiscreteDoubleKeyFrame KeyTime="0" Value="0.25" />
											</DoubleAnimationUsingKeyFrames>
										</Storyboard>
									</VisualState>
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<Border x:Name="Target" Height="20" Background="Red" />
						</Grid>
					</ControlTemplate>
				</ContentControl.Template>
			</ContentControl>
			""");
		await UITestHelper.Load(control, x => x.IsLoaded);
		var target = (Border)control.FindVisualChildByName("Target");
		VisualStateManager.GoToState(control, "First", useTransitions: false);

		return (control, target);
	}

	private static async Task<(Border Target, Storyboard Storyboard)> CreateFillingChildrenStoryboard(FillBehavior fillBehavior, TimeSpan? duration = null)
	{
		var target = new Border { Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		await UITestHelper.Load(target, x => x.IsLoaded);

		var width = new ObjectAnimationUsingKeyFrames
		{
			KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = 154d } },
		};
		Storyboard.SetTarget(width, target);
		Storyboard.SetTargetProperty(width, "Width");

		var opacity = new DoubleAnimation { From = 1, To = 0.5, Duration = duration ?? TimeSpan.FromMilliseconds(200) };
		Storyboard.SetTarget(opacity, target);
		Storyboard.SetTargetProperty(opacity, "Opacity");

		return (target, new Storyboard { FillBehavior = fillBehavior, Children = { width, opacity } });
	}

	private static void AssertEndState((double Width, double Opacity, ClockState State) actual, FillBehavior fillBehavior)
	{
		var expected = fillBehavior == FillBehavior.Stop
			? (double.NaN, 1d, ClockState.Stopped)
			: (154d, 0.5d, ClockState.Filling);
		Assert.AreEqual(expected, actual);
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Completes()
	{
		var storyboard = new Storyboard();
		bool completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => completed);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23409")]
	[DataRow(FillBehavior.HoldEnd, ClockState.Filling)]
	[DataRow(FillBehavior.Stop, ClockState.Stopped)]
	public async Task When_UsingCompletedCallback(FillBehavior fillBehavior, ClockState expectedState)
	{
		var completedCount = 0;
		void OnCompleted(object sender, object e) => completedCount++;

		var sut = new Storyboard { FillBehavior = fillBehavior };
		sut.Completed += OnCompleted;

		Assert.AreEqual(0, completedCount);
		sut.Begin();

		await TestServices.WindowHelper.WaitFor(() => completedCount == 1);
		Assert.AreEqual(expectedState, sut.GetCurrentState());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23409")]
	public async Task When_Empty_Storyboard_Begun_Twice_Completes_Once()
	{
		var completedCount = 0;
		var storyboard = new Storyboard();
		storyboard.Completed += (s, e) => completedCount++;

		storyboard.Begin();
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => completedCount > 0);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(1, completedCount);
		Assert.AreEqual(ClockState.Filling, storyboard.GetCurrentState());
	}

	[TestMethod]
	public async Task When_Empty_Storyboard_Completed_Attached_After()
	{
		var storyboard = new Storyboard();
		bool completed = false;
		storyboard.Begin();
		storyboard.Completed += (s, e) => completed = true;
		await TestServices.WindowHelper.WaitFor(() => completed);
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
		await TestServices.WindowHelper.WaitFor(() => completed);
	}
}
