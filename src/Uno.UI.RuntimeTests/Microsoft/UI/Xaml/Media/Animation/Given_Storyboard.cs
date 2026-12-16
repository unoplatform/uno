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
			if (outerFillBehavior == FillBehavior.Stop)
			{
				// TODO Uno: a HoldEnd storyboard whose children all stopped ends as Stopped, and as Filling on WinUI.
				Assert.AreEqual(ClockState.Stopped, outer.GetCurrentState());
			}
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

	// An empty Storyboard completes to ClockState.Stopped in Uno, whereas native WinUI's default
	// FillBehavior.HoldEnd leaves the clock in ClockState.Filling, so the final-state assertion is Uno-only.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23409")]
	public async Task When_UsingCompletedCallback()
	{
		var completedCount = 0;
		void OnCompleted(object sender, object e) => completedCount++;

		var sut = new Storyboard();
		sut.Completed += OnCompleted;

		Assert.AreEqual(0, completedCount);
		sut.Begin();

		await TestServices.WindowHelper.WaitFor(() => completedCount == 1);
		Assert.AreEqual(ClockState.Stopped, sut.GetCurrentState());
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
