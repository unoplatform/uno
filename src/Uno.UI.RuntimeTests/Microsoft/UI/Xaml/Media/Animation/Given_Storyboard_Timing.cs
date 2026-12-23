#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

// Times are only checked not to be too early, as a busy machine can always be late. Held values are exact at any speed.
[TestClass]
[RunsOnUIThread]
public class Given_Storyboard_Timing
{
	private const double BaseValue = 0.3;

	// Frame times and timers can differ from the test's clock by a few frames.
	private const double Tolerance = 0.06;

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Duration_Longer_Than_Child(bool isDependent)
	{
		var target = await LoadTarget();
		var animation = Fade(target, 0.2, isDependent);
		var run = new Run(new Storyboard { Duration = Seconds(0.6), Children = { animation } });
		ClockState? stateAtChildEnd = null;
		animation.Completed += (s, e) => stateAtChildEnd = run.Storyboard.GetCurrentState();

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(ClockState.Active, stateAtChildEnd, "The storyboard should still be active when its child ends.");
			run.AssertCompletedNotBefore(0.6);
			Assert.AreEqual(ClockState.Filling, run.Storyboard.GetCurrentState());
			Assert.AreEqual(0, Read(target, isDependent), 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Duration_Shorter_Than_Child(bool isDependent)
	{
		var target = await LoadTarget();
		var animation = Fade(target, 2, isDependent);
		var run = new Run(new Storyboard { Duration = Seconds(0.5), Children = { animation } });
		var childCompleted = 0;
		animation.Completed += (s, e) => childCompleted++;

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			run.AssertCompletedNotBefore(0.5);
			Assert.AreEqual(1, childCompleted);
			Assert.AreEqual(ClockState.Filling, run.Storyboard.GetCurrentState());
			Assert.AreEqual(0.75, Read(target, isDependent), 0.01, "The child should be cut off at the storyboard's end.");

			await Task.Delay(200);
			Assert.AreEqual(0.75, Read(target, isDependent), 0.01, "The value should be held.");
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Shorter_Than_Child_And_Storyboard_Stops()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(0.3), FillBehavior = FillBehavior.Stop, Children = { Fade(target, 2) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(ClockState.Stopped, run.Storyboard.GetCurrentState());
			Assert.AreEqual(BaseValue, target.Opacity, 0.001, "The storyboard should release the value.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Shorter_Than_Child_That_Stops()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 2);
		animation.FillBehavior = FillBehavior.Stop;
		var run = new Run(new Storyboard { Duration = Seconds(0.5), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(0.75, target.Opacity, 0.01, "The child never reached its own end, so it should not release its value.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Equals_Child()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(0.2), RepeatBehavior = new RepeatBehavior(2), Children = { Fade(target, 0.2) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			run.AssertCompletedNotBefore(0.4);
			Assert.AreEqual(0, target.Opacity, "The child should reach its exact end value.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3434")]
	public async Task When_Duration_In_VisualState_Repeats_Forever()
	{
		var control = (UserControl)XamlReader.Load("""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup>
							<VisualState x:Name="Flashing">
								<Storyboard RepeatBehavior="Forever" Duration="0:0:0.7">
									<DoubleAnimation From="1" To="0" Duration="0:0:0.3" Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" />
								</Storyboard>
							</VisualState>
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<Border x:Name="Target" Width="20" Height="20" />
				</Grid>
			</UserControl>
			""");
		await UITestHelper.Load(control);
		var grid = (Grid)control.Content;
		var target = (Border)grid.Children[0];

		try
		{
			var stopwatch = Stopwatch.StartNew();
			Assert.IsTrue(VisualStateManager.GoToState(control, "Flashing", false));

			await WaitFor(() => target.Opacity == 0, "The first iteration should end.");
			await WaitFor(() => target.Opacity > 0, "The second iteration should start.");
			AssertNotBefore(0.7, stopwatch.Elapsed);

			await WaitFor(() => target.Opacity == 0, "The second iteration should end.");
			await WaitFor(() => target.Opacity > 0, "The third iteration should start.");
			AssertNotBefore(1.4, stopwatch.Elapsed);
		}
		finally
		{
			VisualStateManager.GetVisualStateGroups(grid)[0].States[0].Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Repeats_Shorter_Than_Child()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(0.3), RepeatBehavior = new RepeatBehavior(2), Children = { Fade(target, 1.2) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			run.AssertCompletedNotBefore(0.6);
			Assert.AreEqual(0.75, target.Opacity, 0.01, "The second iteration should start the child again.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Cuts_Off_Repeating_Child()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 0.4);
		animation.RepeatBehavior = RepeatBehavior.Forever;
		var run = new Run(new Storyboard { Duration = Seconds(0.5), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(0.75, target.Opacity, 0.01);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Ends_Before_Child_Begins()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 0.2);
		animation.BeginTime = Seconds(0.6);
		var run = new Run(new Storyboard { Duration = Seconds(0.2), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();
			await Task.Delay(700);

			Assert.AreEqual(BaseValue, target.Opacity, 0.001);
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Cuts_Off_DoubleAnimationUsingKeyFrames()
	{
		var target = await LoadTarget();
		var animation = new DoubleAnimationUsingKeyFrames
		{
			KeyFrames =
			{
				new LinearDoubleKeyFrame { KeyTime = Seconds(0), Value = 1 },
				new LinearDoubleKeyFrame { KeyTime = Seconds(0.2), Value = 0.8 },
				new LinearDoubleKeyFrame { KeyTime = Seconds(1), Value = 0 },
			},
		};

		await RunCutOff(animation, target, "Opacity", 0.6);

		Assert.AreEqual(0.4, target.Opacity, 0.01);
	}

	[TestMethod]
	public async Task When_Duration_Cuts_Off_ObjectAnimationUsingKeyFrames()
	{
		var target = await LoadTarget();
		var animation = new ObjectAnimationUsingKeyFrames
		{
			KeyFrames =
			{
				new DiscreteObjectKeyFrame { KeyTime = Seconds(0), Value = 1.0 },
				new DiscreteObjectKeyFrame { KeyTime = Seconds(0.2), Value = 0.8 },
				new DiscreteObjectKeyFrame { KeyTime = Seconds(1), Value = 0.0 },
			},
		};

		await RunCutOff(animation, target, "Opacity", 0.4);

		Assert.AreEqual(0.8, target.Opacity, 0.001);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Duration_Cuts_Off_Color(bool useKeyFrames)
	{
		var target = await LoadTarget();
		var brush = new SolidColorBrush(Microsoft.UI.Colors.Red);
		target.Background = brush;
		var from = Color.FromArgb(255, 0, 0, 0);
		var to = Color.FromArgb(255, 200, 200, 200);
		Timeline animation = useKeyFrames
			? new ColorAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new LinearColorKeyFrame { KeyTime = Seconds(0), Value = from },
					new LinearColorKeyFrame { KeyTime = Seconds(1.2), Value = to },
				},
			}
			: new ColorAnimation { From = from, To = to, Duration = Seconds(1.2) };

		await RunCutOff(animation, brush, "Color", 0.3);

		Assert.AreEqual(50, brush.Color.R, 2.0);
	}

	[TestMethod]
	public async Task When_Duration_Cuts_Off_Nested_Storyboard()
	{
		var target = await LoadTarget();
		var nested = new Storyboard { BeginTime = Seconds(0.1), Children = { Fade(target, 1.2) } };
		var run = new Run(new Storyboard { Duration = Seconds(0.4), Children = { nested } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(0.75, target.Opacity, 0.01);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Is_Zero()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(0), RepeatBehavior = RepeatBehavior.Forever, Children = { Fade(target, 0.5) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(ClockState.Filling, run.Storyboard.GetCurrentState());
			Assert.AreEqual(1, target.Opacity, 0.001, "The child should hold its start value.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Is_Forever()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Duration.Forever, Children = { Fade(target, 0.2) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(0, target.Opacity, 0.001, "Duration=Forever should not keep a storyboard from ending with its children.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Duration_Without_Children()
	{
		var run = new Run(new Storyboard { Duration = Seconds(0.3) });

		run.Begin();
		await run.WaitForCompleted();

		run.AssertCompletedNotBefore(0.3);
		run.Storyboard.Stop();
	}

	[TestMethod]
	public async Task When_BeginTime_On_Storyboard()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { BeginTime = Seconds(1.5), RepeatBehavior = new RepeatBehavior(3), Children = { Fade(target, 0.1) } });

		try
		{
			run.Begin();
			Assert.AreEqual(ClockState.Active, run.Storyboard.GetCurrentState());

			await WaitFor(() => Math.Abs(target.Opacity - BaseValue) > 0.01, "The first iteration should start.");
			var startedAt = run.Elapsed;
			AssertNotBefore(1.5, startedAt);

			await run.WaitForCompleted();
			run.AssertCompletedNotBefore(1.8);
			Assert.IsTrue((run.CompletedAt - startedAt).TotalSeconds < 1.5, "Only the first iteration should wait for the BeginTime.");
			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Stopped_Before_BeginTime()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { BeginTime = Seconds(0.2), Children = { Fade(target, 0.1) } });

		run.Begin();
		run.Storyboard.Stop();
		await Task.Delay(500);

		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
		Assert.AreEqual(0, run.CompletedCount);
	}

	[TestMethod]
	public async Task When_Paused_After_Child_Ended()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 0.1);
		var run = new Run(new Storyboard { Duration = Seconds(0.8), Children = { animation } });
		var pausedAt = TimeSpan.Zero;
		animation.Completed += (s, e) =>
		{
			run.Storyboard.Pause();
			pausedAt = run.Elapsed;
		};

		try
		{
			run.Begin();
			await WaitFor(() => target.Opacity == 0);
			await Task.Delay(900);
			Assert.AreEqual(0, run.CompletedCount, "A paused storyboard should not end.");

			var resumedAt = run.Elapsed;
			run.Storyboard.Resume();
			await run.WaitForCompleted();
			run.AssertCompletedNotBefore(0.8 + (resumedAt - pausedAt).TotalSeconds);
			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Stopped_After_Child_Ended()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 0.1);
		var run = new Run(new Storyboard { Duration = Seconds(0.8), Children = { animation } });
		var stopped = false;
		animation.Completed += (s, e) =>
		{
			run.Storyboard.Stop();
			stopped = true;
		};

		run.Begin();
		await WaitFor(() => stopped);
		await Task.Delay(900);

		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
		Assert.AreEqual(0, run.CompletedCount, "A stopped storyboard should not complete.");
	}

	[TestMethod]
	public async Task When_SkipToFill_With_Duration_Shorter_Than_Child()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(5), Children = { Fade(target, 20) } });

		try
		{
			run.Begin();
			await WaitFor(() => target.Opacity > 0.9);
			run.Storyboard.SkipToFill();
			await run.WaitForCompleted();

			Assert.AreEqual(0.75, target.Opacity, 0.01, "The fill of the storyboard is its value at the end of its Duration.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_SkipToFill_While_Paused_With_Repeating_Child()
	{
		var target = await LoadTarget();
		var animation = Fade(target, 1);
		animation.RepeatBehavior = new RepeatBehavior(2);
		var run = new Run(new Storyboard { Duration = Seconds(5), Children = { animation } });

		try
		{
			run.Begin();
			await WaitFor(() => target.Opacity is < 1 and > 0.5);
			run.Storyboard.Pause();
			run.Storyboard.SkipToFill();
			await WaitFor(() => target.Opacity == 0);
			await Task.Delay(200);

			Assert.AreEqual(0, target.Opacity, "The child should not repeat after the end of the storyboard.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(0.0)]
	[DataRow(0.3)]
	public async Task When_Paused_After_Storyboard_Ended(double duration)
	{
		var target = await LoadTarget();
		var storyboard = new Storyboard { Children = { Fade(target, 0.1) } };
		if (duration > 0)
		{
			storyboard.Duration = Seconds(duration);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			storyboard.Pause();
			Assert.AreEqual(ClockState.Filling, storyboard.GetCurrentState());
			storyboard.Resume();
			Assert.AreEqual(ClockState.Filling, storyboard.GetCurrentState());
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Paused_Before_BeginTime()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { BeginTime = Seconds(3), Children = { Fade(target, 0.1) } });

		try
		{
			run.Begin();
			// WinUI never completes a storyboard paused right after Begin.
			await Task.Delay(300);
			run.Storyboard.Pause();
			var pausedAt = run.Elapsed;
			await Task.Delay(300);
			Assert.AreEqual(BaseValue, target.Opacity, 0.001);

			var resumedAt = run.Elapsed;
			run.Storyboard.Resume();
			await run.WaitForCompleted();
			run.AssertCompletedNotBefore((resumedAt - pausedAt).TotalSeconds + 3.1);
			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	// The kinds run at the same time, each on its own target: they only wait.
	[TestMethod]
	public async Task When_Begin_Again_Waits_For_BeginTime()
	{
		var panel = new StackPanel();
		var cases = new[] { "Animation", "Nested", "NestedWithDuration" }.Select(kind =>
		{
			var target = CreateTarget();
			panel.Children.Add(target);
			Timeline child = kind switch
			{
				"Nested" => new Storyboard { Children = { Fade(target, 1.6) } },
				"NestedWithDuration" => new Storyboard { Duration = Seconds(0.9), Children = { Fade(target, 1.6) } },
				_ => Fade(target, 1.6),
			};
			var childCompleted = 0;
			child.Completed += (s, e) => childCompleted++;
			var run = new Run(new Storyboard { BeginTime = Seconds(2), Children = { child } });
			return (Kind: kind, Target: target, Run: run, ChildCompleted: (Func<int>)(() => childCompleted));
		}).ToArray();
		await UITestHelper.Load(panel);

		try
		{
			foreach (var item in cases)
			{
				item.Run.Begin();
			}

			await WaitFor(() => cases.All(item => item.Target.Opacity is > 0.5 and < 0.95));

			var held = cases.Select(item => item.Target.Opacity).ToArray();
			foreach (var item in cases)
			{
				item.Run.Begin();
			}

			await Task.Delay(1000);

			for (var i = 0; i < cases.Length; i++)
			{
				var (kind, target, run, childCompleted) = cases[i];
				Assert.AreEqual(0, run.CompletedCount, $"{kind}: the first run should not end.");
				Assert.AreEqual(0, childCompleted(), $"{kind}: the child of the first run should not end.");
				Assert.AreEqual(held[i], target.Opacity, 0.05, $"{kind}: the children of the first run should not go on.");
			}
		}
		finally
		{
			foreach (var item in cases)
			{
				item.Run.Storyboard.Stop();
			}
		}
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_SkipToFill_Before_BeginTime_Never_Ends(bool hasDuration)
	{
		var target = await LoadTarget();
		var storyboard = new Storyboard { BeginTime = Seconds(0.8), RepeatBehavior = RepeatBehavior.Forever, Children = { Fade(target, 0.3) } };
		if (hasDuration)
		{
			storyboard.Duration = Seconds(0.4);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			storyboard.SkipToFill();

			await WaitFor(() => Math.Abs(target.Opacity - BaseValue) > 0.01, "The first iteration should start.");
			AssertNotBefore(0.8, run.Elapsed);
			Assert.AreEqual(0, run.CompletedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(0.0, 0.0)]
	[DataRow(0.3, 0.5)]
	public async Task When_SkipToFill_Before_BeginTime(double duration, double expected)
	{
		var target = await LoadTarget();
		var storyboard = new Storyboard { BeginTime = Seconds(20), Children = { Fade(target, 0.6) } };
		if (duration > 0)
		{
			storyboard.Duration = Seconds(duration);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			storyboard.SkipToFill();
			await run.WaitForCompleted();

			Assert.AreEqual(ClockState.Filling, storyboard.GetCurrentState());
			Assert.AreEqual(expected, target.Opacity, 0.01);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow("50.00:00:00", false)]
	[DataRow("50.00:00:00", true)]
	[DataRow("10675199.02:48:05.4775807", false)] // TimeSpan.MaxValue
	[DataRow("10675199.02:48:05.4775807", true)]
	public async Task When_Extremely_Long(string length, bool isBeginTime)
	{
		var target = await LoadTarget();
		var storyboard = new Storyboard { Children = { Fade(target, 0.1) } };
		if (isBeginTime)
		{
			storyboard.BeginTime = TimeSpan.Parse(length, CultureInfo.InvariantCulture);
		}
		else
		{
			storyboard.Duration = TimeSpan.Parse(length, CultureInfo.InvariantCulture);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			await Task.Delay(400);
			await WaitFor(() => isBeginTime || target.Opacity == 0);

			Assert.AreEqual(isBeginTime ? BaseValue : 0, target.Opacity, 0.001);
			Assert.AreEqual(ClockState.Active, storyboard.GetCurrentState());

			storyboard.Pause();
			storyboard.Resume();
			storyboard.SkipToFill();
			await run.WaitForCompleted();
			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(false, 1.0)]
	[DataRow(true, BaseValue)]
	public async Task When_Child_Extremely_Long(bool isBeginTime, double expected)
	{
		var target = await LoadTarget();
		var animation = Fade(target, isBeginTime ? 0.1 : TimeSpan.FromDays(50).TotalSeconds);
		if (isBeginTime)
		{
			animation.BeginTime = TimeSpan.FromDays(50);
		}

		var run = new Run(new Storyboard { Duration = Seconds(0.3), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(expected, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	// The last frame of a child and the end of its storyboard can come in any order.
	[TestMethod]
	public async Task When_Child_Ends_With_Storyboard()
	{
		var kinds = new[] { "By", "FromTo", "DoubleKeyFrames", "ObjectKeyFrames", "Color", "ColorKeyFrames" };
		var panel = new StackPanel();
		var cases = Enumerable.Range(0, 52).SelectMany(i => kinds.Select(kind =>
		{
			var target = CreateTarget();
			target.Height = 2;
			panel.Children.Add(target);

			var duration = 0.2 + i * 0.013;
			var (animation, read, expected) = Animate(kind, target, (i % 4) switch
			{
				1 => duration - 0.005,
				2 => duration / 2,
				_ => duration,
			});
			animation.RepeatBehavior = new RepeatBehavior(i % 4 == 2 ? 2 : 1);

			var storyboard = new Storyboard { Duration = Seconds(duration), RepeatBehavior = new RepeatBehavior(i % 4 == 3 ? 2 : 1), Children = { animation } };
			return (Name: $"{kind}#{i}", Run: new Run(storyboard), Read: read, Expected: expected);
		})).ToArray();
		await UITestHelper.Load(panel);

		try
		{
			for (var i = 0; i < cases.Length; i++)
			{
				cases[i].Run.Begin();
				if (i % kinds.Length == kinds.Length - 1)
				{
					await Task.Delay(5);
				}
			}

			foreach (var item in cases)
			{
				await item.Run.WaitForCompleted();
			}

			await Task.Delay(100);
			var wrong = cases.Select(item => (item.Name, Value: item.Read(), item.Expected)).Where(x => Math.Abs(x.Value - x.Expected) > 0.005).ToArray();
			Assert.AreEqual(0, wrong.Length, "Wrong values: " + string.Join(", ", wrong.Select(x => $"{x.Name} {x.Value:0.000}")));
		}
		finally
		{
			foreach (var item in cases)
			{
				item.Run.Storyboard.Stop();
			}
		}
	}

	[TestMethod]
	[DataRow(0.0)]
	[DataRow(2.0)]
	public async Task When_SkipToFill_By(double duration)
	{
		var target = await LoadTarget();
		var (animation, _, _) = Animate("By", target, 2);
		var storyboard = new Storyboard { Children = { animation } };
		if (duration > 0)
		{
			storyboard.Duration = Seconds(duration);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			await WaitFor(() => target.Opacity > BaseValue + 0.05);
			storyboard.SkipToFill();
			await run.WaitForCompleted();

			Assert.AreEqual(0.8, target.Opacity, 0.001, "By should be added once, to the value before the animation.");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Repeats_From_First_Value(bool useKeyFrames)
	{
		var target = await LoadTarget();
		Timeline animation = useKeyFrames
			? new DoubleAnimationUsingKeyFrames { KeyFrames = { new LinearDoubleKeyFrame { KeyTime = Seconds(0.8), Value = 1 } } }
			: new DoubleAnimation { To = 1, Duration = Seconds(0.8) };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		var run = new Run(new Storyboard { Duration = Seconds(0.4), RepeatBehavior = new RepeatBehavior(3), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();

			Assert.AreEqual(0.65, target.Opacity, 0.01, "Every iteration should start from the value before the storyboard.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Begin_Again_After_Base_Value_Changed(bool useKeyFrames)
	{
		var target = await LoadTarget();
		Timeline animation = useKeyFrames
			? new DoubleAnimationUsingKeyFrames { KeyFrames = { new LinearDoubleKeyFrame { KeyTime = Seconds(0.8), Value = 1 } } }
			: new DoubleAnimation { To = 1, Duration = Seconds(0.8) };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		var run = new Run(new Storyboard { Duration = Seconds(0.4), RepeatBehavior = new RepeatBehavior(2), Children = { animation } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();
			run.Storyboard.Stop();
			target.Opacity = 0.5;

			var second = new Run(run.Storyboard);
			var lowest = 1.0;
			second.Begin();
			await WaitFor(() =>
			{
				lowest = Math.Min(lowest, target.Opacity);
				return second.CompletedCount > 0;
			}, "The storyboard should complete again.");

			Assert.IsTrue(lowest >= 0.499, $"The first iteration should start from the new value, but went down to {lowest}.");
			Assert.AreEqual(0.75, target.Opacity, 0.01, "The second iteration should start from the new value.");
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow("FromTo")]
	[DataRow("DoubleKeyFrames")]
	[DataRow("ObjectKeyFrames")]
	[DataRow("Color")]
	[DataRow("ColorKeyFrames")]
	[DataRow("Nested")]
	public async Task When_SkipToFill_After_Child_Never_Began(string kind)
	{
		var target = await LoadTarget();
		var isNested = kind == "Nested";
		var (animation, read, _) = Animate(isNested ? "FromTo" : kind, target, 0.2);
		var before = read();
		Timeline child = isNested ? new Storyboard { Children = { animation } } : animation;
		child.BeginTime = Seconds(0.6);
		var childCompleted = 0;
		child.Completed += (s, e) => childCompleted++;
		var run = new Run(new Storyboard { Duration = Seconds(0.2), Children = { child } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();
			run.Storyboard.SkipToFill();
			await Task.Delay(200);

			Assert.AreEqual(before, read(), 0.001);
			Assert.AreEqual(1, childCompleted);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(FillBehavior.HoldEnd, 0.5)]
	[DataRow(FillBehavior.Stop, BaseValue)]
	public async Task When_SkipToFill_After_Cut_Off(FillBehavior fillBehavior, double expected)
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(0.3), FillBehavior = fillBehavior, Children = { Fade(target, 0.6) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();
			run.Storyboard.SkipToFill();
			await Task.Delay(200);

			Assert.AreEqual(expected, target.Opacity, 0.01);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_VisualState_Applied_Again_After_Child_Never_Began(bool changeTheme)
	{
		var control = LoadStates("""<DoubleAnimation From="1" To="0" BeginTime="0:0:0.6" Duration="0:0:0.2" Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" />""", """Duration="0:0:0.2" """);
		await UITestHelper.Load(control);
		var (target, storyboard) = GetStateParts(control);
		var run = new Run(storyboard);

		try
		{
			Assert.IsTrue(VisualStateManager.GoToState(control, "First", false));
			await run.WaitForCompleted();

			if (changeTheme)
			{
				control.RequestedTheme = control.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
			}
			else
			{
				VisualStateManager.GoToState(control, "First", false);
			}

			await Task.Delay(200);
			Assert.AreEqual(1, target.Opacity, 0.001);
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow("Second")]
	[DataRow("Empty")]
	public async Task When_VisualState_Left(string state)
	{
		var control = LoadStates("""<DoubleAnimation From="0.8" To="0.2" Duration="0:0:0.2" Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" />""", """Duration="0:0:0.5" RepeatBehavior="Forever" """);
		await UITestHelper.Load(control);
		var (target, storyboard) = GetStateParts(control);

		try
		{
			Assert.IsTrue(VisualStateManager.GoToState(control, "First", false));
			await WaitFor(() => target.Opacity < 0.7);
			Assert.IsTrue(VisualStateManager.GoToState(control, state, false));
			await Task.Delay(100);
			var expected = state == "Second" ? 0.9 : 1;
			Assert.AreEqual(expected, target.Opacity, 0.01);

			var changes = 0;
			target.RegisterPropertyChangedCallback(UIElement.OpacityProperty, (s, e) => changes++);
			await Task.Delay(800);

			Assert.AreEqual(ClockState.Stopped, storyboard.GetCurrentState());
			Assert.AreEqual(expected, target.Opacity, 0.01);
			Assert.AreEqual(0, changes, "The storyboard of the old state should not start another iteration.");
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	[DataRow("DoubleKeyFrames", 0.0, 0.0)]
	[DataRow("DoubleKeyFrames", 0.1, 0.9)]
	[DataRow("ColorKeyFrames", 0.0, 200.0)]
	[DataRow("ColorKeyFrames", 0.1, 50.0)]
	public async Task When_SkipToFill_Just_After_Begin(string kind, double duration, double expected)
	{
		var target = await LoadTarget();
		var (animation, read, _) = Animate(kind, target, 0.4);
		var childCompleted = 0;
		animation.Completed += (s, e) => childCompleted++;
		var storyboard = new Storyboard { Children = { animation } };
		if (duration > 0)
		{
			storyboard.Duration = Seconds(duration);
		}

		var run = new Run(storyboard);

		try
		{
			run.Begin();
			storyboard.SkipToFill();
			await run.WaitForCompleted();
			await Task.Delay(600);

			Assert.AreEqual(1, childCompleted, "The animation should not play after it was skipped.");
			Assert.AreEqual(expected, read(), kind == "ColorKeyFrames" ? 2 : 0.01);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_SkipToFill_After_Seek()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { Duration = Seconds(2), Children = { Fade(target, 2) } });

		try
		{
			run.Begin();
			await WaitFor(() => target.Opacity < 0.95 && target.Opacity != BaseValue && target.Opacity > 0.5);
			run.Storyboard.Seek(Seconds(1));
			run.Storyboard.SkipToFill();
			await run.WaitForCompleted();
			await Task.Delay(200);

			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Seek_Before_BeginTime()
	{
		var target = await LoadTarget();
		var run = new Run(new Storyboard { BeginTime = Seconds(3), Children = { Fade(target, 0.4) } });

		try
		{
			run.Begin();
			await Task.Delay(100);
			run.Storyboard.Seek(Seconds(2));
			var seekedAt = run.Elapsed;
			await run.WaitForCompleted();

			var completedAfter = (run.CompletedAt - seekedAt).TotalSeconds;
			AssertNotBefore(1.4, run.CompletedAt - seekedAt);
			Assert.IsTrue(completedAfter < 3, $"The seek should shorten the BeginTime, but the storyboard completed {completedAfter:0.000} s after it.");
			Assert.AreEqual(0, target.Opacity, 0.001);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Child_Completed_Stops_Storyboard()
	{
		var first = CreateTarget();
		var second = CreateTarget();
		await UITestHelper.Load(new StackPanel { Children = { first, second } });
		var animation = Fade(first, 1);
		var storyboard = new Storyboard { Duration = Seconds(0.2), Children = { animation, Fade(second, 1) } };
		var stopped = false;
		animation.Completed += (s, e) =>
		{
			storyboard.Stop();
			stopped = true;
		};

		storyboard.Begin();
		await WaitFor(() => stopped);
		await Task.Delay(200);

		Assert.AreEqual(BaseValue, first.Opacity, 0.001);
		Assert.AreEqual(BaseValue, second.Opacity, 0.001);
		Assert.AreEqual(ClockState.Stopped, storyboard.GetCurrentState());
	}

	// The kinds run at the same time, each on its own target, so that one busy frame is late for all of them.
	[TestMethod]
	public async Task When_Thread_Is_Busy_At_End()
	{
		var kinds = new (string Kind, double Expected)[]
		{
			("By", 0.55),
			("FromTo", 0.5),
			("DoubleKeyFrames", 0.8),
			("ObjectKeyFrames", 1.0),
			("Color", 100),
			("ColorKeyFrames", 100),
			("Repeating", 0.6),
			("Nested", 0.5),
			("NestedWithDuration", 0.5),
			("ObjectStartsLater", BaseValue),
			("FromToBeginsLater", BaseValue),
			("DoubleKeyFramesBeginsLater", BaseValue),
			("ObjectKeyFramesBeginsLater", BaseValue),
			("ColorKeyFramesBeginsLater", 255),
		};
		var panel = new StackPanel();
		var cases = kinds.Select(item =>
		{
			var (kind, expected) = item;
			var target = CreateTarget();
			panel.Children.Add(target);
			var (animation, read, _) = Animate(kind.Replace("BeginsLater", "") switch
			{
				"Repeating" or "Nested" or "NestedWithDuration" => "FromTo",
				"ObjectStartsLater" => "ObjectKeyFrames",
				var name => name,
			}, target, kind == "Repeating" ? 0.25 : 0.8);

			switch (kind)
			{
				case "Repeating":
					animation.RepeatBehavior = new RepeatBehavior(2);
					break;
				case "ObjectStartsLater":
					((ObjectAnimationUsingKeyFrames)animation).KeyFrames.RemoveAt(0);
					break;
			}

			if (kind.EndsWith("BeginsLater", StringComparison.Ordinal))
			{
				animation.BeginTime = Seconds(0.6);
			}

			Timeline child = kind switch
			{
				"Nested" => new Storyboard { Children = { animation } },
				"NestedWithDuration" => new Storyboard { Duration = Seconds(0.7), Children = { animation } },
				_ => animation,
			};
			var run = new Run(new Storyboard { Duration = Seconds(kind == "Repeating" ? 0.35 : 0.4), Children = { child } });
			return (Kind: kind, Run: run, Read: read, Expected: expected);
		}).ToArray();
		await UITestHelper.Load(panel);

		// Added before the animations' own handlers, so that a frame that starts in time reaches the animations when they,
		// and not only the storyboards, should have ended. No timer can fire in between.
		var isBusy = false;
		CompositionTarget.Rendering += OnRendering;

		try
		{
			foreach (var item in cases)
			{
				item.Run.Begin();
			}

			await Task.Delay(100);
			isBusy = true;

			foreach (var item in cases)
			{
				await item.Run.WaitForCompleted();
			}

			await Task.Delay(100);

			var wrong = cases
				.Where(item => Math.Abs(item.Read() - item.Expected) > (item.Expected > 1 ? 1 : 0.01)
					|| item.Run.CompletedCount != 1
					|| item.Run.Storyboard.GetCurrentState() != ClockState.Filling)
				.Select(item => $"{item.Kind}: {item.Read():0.000}, completed {item.Run.CompletedCount}x, {item.Run.Storyboard.GetCurrentState()}")
				.ToArray();
			Assert.AreEqual(0, wrong.Length, "Wrong: " + string.Join("; ", wrong));
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
			foreach (var item in cases)
			{
				item.Run.Storyboard.Stop();
			}
		}

		void OnRendering(object? sender, object e)
		{
			if (isBusy)
			{
				isBusy = false;
				var watch = Stopwatch.StartNew();
				while (watch.Elapsed < Seconds(1.5))
				{
				}
			}
		}
	}

	// The late frame comes in the middle of each child, before the storyboard's timer can fire, and must not be drawn
	// with a value from after the end of the storyboard.
	[TestMethod]
	public async Task When_Thread_Is_Busy_Before_Child_Ends()
	{
		var kinds = new (string Kind, double Expected)[]
		{
			("By", BaseValue + 0.5 * 0.4 / 3),
			("FromTo", 1 - 0.4 / 3),
			("DoubleKeyFrames", 1 - 0.2 * 0.4 / 1.5),
			("ObjectKeyFrames", 1.0),
			("Color", 200 * 0.4 / 3),
			("ColorKeyFrames", 200 * 0.4 / 3),
			("Nested", 1 - 0.4 / 3),
		};
		var panel = new StackPanel();
		var cases = kinds.Select(item =>
		{
			var (kind, expected) = item;
			var target = CreateTarget();
			panel.Children.Add(target);
			var (animation, read, _) = Animate(kind == "Nested" ? "FromTo" : kind, target, 3);
			if (animation is ObjectAnimationUsingKeyFrames objectAnimation)
			{
				objectAnimation.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = Seconds(1), Value = 0.5 });
			}

			Timeline child = kind == "Nested" ? new Storyboard { Children = { animation } } : animation;
			var run = new Run(new Storyboard { Duration = Seconds(0.4), Children = { child } });
			return (Kind: kind, Run: run, Read: read, Expected: expected, AfterBusy: double.NaN);
		}).ToArray();
		await UITestHelper.Load(panel);

		// Added before the animations' own handlers, so that the busy frame reaches them late.
		var isBusy = false;
		CompositionTarget.Rendering += OnRendering;
#if HAS_UNO
		var hasBeenBusy = false;
		var compositionTarget = (CompositionTarget)panel.Visual.CompositionTarget!;
		compositionTarget.FrameRendered += OnFrameRendered;
#endif

		try
		{
			foreach (var item in cases)
			{
				item.Run.Begin();
			}

			await Task.Delay(100);
			isBusy = true;

			foreach (var item in cases)
			{
				await item.Run.WaitForCompleted();
			}

			await Task.Delay(100);

			var wrong = cases
				.Where(item => (ChecksDrawnFrame && !(Math.Abs(item.AfterBusy - item.Expected) <= (item.Expected > 1 ? 1 : 0.01)))
					|| Math.Abs(item.Read() - item.Expected) > (item.Expected > 1 ? 1 : 0.01))
				.Select(item => $"{item.Kind}: {item.AfterBusy:0.000} drawn after the busy frame, {item.Read():0.000} at the end")
				.ToArray();
			Assert.AreEqual(0, wrong.Length, "Wrong: " + string.Join("; ", wrong));
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
#if HAS_UNO
			compositionTarget.FrameRendered -= OnFrameRendered;
#endif
			foreach (var item in cases)
			{
				item.Run.Storyboard.Stop();
			}
		}

		void OnRendering(object? sender, object e)
		{
			if (isBusy)
			{
				isBusy = false;
				var watch = Stopwatch.StartNew();
				while (watch.Elapsed < Seconds(1.5))
				{
				}

#if HAS_UNO
				hasBeenBusy = true;
#endif
			}
		}

#if HAS_UNO
		void OnFrameRendered()
		{
			if (hasBeenBusy)
			{
				hasBeenBusy = false;
				for (var i = 0; i < cases.Length; i++)
				{
					cases[i].AfterBusy = cases[i].Read();
				}
			}
		}
#endif
	}

	// The first child whose frame is late ends the storyboard, while the frame still has to reach the others.
	[TestMethod]
	[DataRow(FillBehavior.HoldEnd, 1)]
	[DataRow(FillBehavior.Stop, 1)]
	[DataRow(FillBehavior.HoldEnd, 2)]
	public async Task When_Thread_Is_Busy_With_Several_Children(FillBehavior fillBehavior, int repeatCount)
	{
		var kinds = new (string Kind, double Start, double Held, double Base)[]
		{
			("By", BaseValue, BaseValue + 0.5 * 0.4 / 3, BaseValue),
			("FromTo", 1, 1 - 0.4 / 3, BaseValue),
			("DoubleKeyFrames", 1, 1 - 0.2 * 0.4 / 1.5, BaseValue),
			("ObjectKeyFrames", 1, 1, BaseValue),
			("Color", 0, 200 * 0.4 / 3, 255),
			("ColorKeyFrames", 0, 200 * 0.4 / 3, 255),
			("Nested", 1, 1 - 0.4 / 3, BaseValue),
		};
		var panel = new StackPanel();
		var storyboard = new Storyboard { Duration = Seconds(0.4), FillBehavior = fillBehavior, RepeatBehavior = new RepeatBehavior(repeatCount) };
		var isStop = fillBehavior == FillBehavior.Stop;
		var cases = kinds.Select(item =>
		{
			var target = CreateTarget();
			panel.Children.Add(target);
			var (animation, read, _) = Animate(item.Kind == "Nested" ? "FromTo" : item.Kind, target, 3);
			storyboard.Children.Add(item.Kind == "Nested" ? new Storyboard { Children = { animation } } : animation);
			return (item.Kind, Read: read, Start: isStop ? item.Base : item.Start, Held: isStop ? item.Base : item.Held);
		}).ToArray();
		await UITestHelper.Load(panel);
		var run = new Run(storyboard);
		var drawn = new double[cases.Length];

		try
		{
			await RunWithBusyFrame(panel, run, () =>
			{
				for (var i = 0; i < cases.Length; i++)
				{
					drawn[i] = cases[i].Read();
				}
			});
			await Task.Delay(200);

			var wrong = cases
				.Select((item, i) => (item.Kind, item.Start, item.Held, Drawn: drawn[i], End: item.Read(), Tolerance: item.Held > 1 ? 1 : 0.01))
				.Where(item => (ChecksDrawnFrame && (item.Drawn < Math.Min(item.Start, item.Held) - item.Tolerance || item.Drawn > Math.Max(item.Start, item.Held) + item.Tolerance))
					|| Math.Abs(item.End - item.Held) > item.Tolerance)
				.Select(item => $"{item.Kind}: {item.Drawn:0.000} drawn after the busy frame, {item.End:0.000} at the end")
				.ToArray();
			Assert.AreEqual(0, wrong.Length, "Wrong: " + string.Join("; ", wrong));
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			storyboard.Stop();
		}
	}

	[TestMethod]
	public async Task When_Thread_Is_Busy_And_Several_Children_Repeat()
	{
		var panel = new StackPanel();
		var storyboard = new Storyboard { Duration = Seconds(0.4), RepeatBehavior = new RepeatBehavior(2) };
		var cases = new[] { "By", "FromTo", "DoubleKeyFrames", "Color", "ColorKeyFrames" }.Select(kind =>
		{
			var target = CreateTarget();
			panel.Children.Add(target);
			var (animation, read, end) = Animate(kind, target, 0.4);
			storyboard.Children.Add(animation);
			return (Kind: kind, Read: read, End: end, Start: kind.StartsWith("Color", StringComparison.Ordinal) ? 0 : kind == "By" ? BaseValue : 1);
		}).ToArray();
		await UITestHelper.Load(panel);
		var run = new Run(storyboard);
		var isRepeating = false;
		var hasMoved = new bool[cases.Length];
		CompositionTarget.Rendering += OnRendering;

		try
		{
			await RunWithBusyFrame(panel, run, () => isRepeating = true);
			await Task.Delay(100);

			var wrong = cases
				.Where((item, i) => (ChecksDrawnFrame && !hasMoved[i]) || Math.Abs(item.Read() - item.End) > (item.End > 1 ? 1 : 0.01))
				.Select(item => $"{item.Kind}: {item.Read():0.000}, moved {hasMoved[Array.IndexOf(cases, item)]}")
				.ToArray();
			Assert.AreEqual(0, wrong.Length, "Wrong: " + string.Join("; ", wrong));
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
			storyboard.Stop();
		}

		// Every child has to play in the second iteration too.
		void OnRendering(object? sender, object e)
		{
			for (var i = 0; isRepeating && i < cases.Length; i++)
			{
				var progress = (cases[i].Read() - cases[i].Start) / (cases[i].End - cases[i].Start);
				hasMoved[i] |= progress is > 0.05 and < 0.95;
			}
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Duration_Is_Zero_And_First_Child_Ends_At_Once(bool isObject)
	{
		var first = CreateTarget();
		var second = CreateTarget();
		await UITestHelper.Load(new StackPanel { Children = { first, second } });
		Timeline atOnce = isObject
			? new ObjectAnimationUsingKeyFrames { KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = Seconds(0), Value = 0.7 } } }
			: new DoubleAnimation { To = 0.7, Duration = Seconds(0) };
		Storyboard.SetTarget(atOnce, first);
		Storyboard.SetTargetProperty(atOnce, "Opacity");
		var run = new Run(new Storyboard { Duration = Seconds(0), Children = { atOnce, Fade(second, 0.6) } });

		try
		{
			run.Begin();
			await run.WaitForCompleted();
			await Task.Delay(300);

			Assert.AreEqual(0.7, first.Opacity, 0.001);
			Assert.AreEqual(1, second.Opacity, 0.001, "The second child should hold its first value.");
			Assert.AreEqual(1, run.CompletedCount);
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	// The timer of the frame at 0.3 s is late, and finds the one at 1 s due as well.
	[TestMethod]
	public async Task When_Thread_Is_Busy_Before_Object_Frames()
	{
		var target = await LoadTarget();
		var animation = new ObjectAnimationUsingKeyFrames
		{
			KeyFrames =
			{
				new DiscreteObjectKeyFrame { KeyTime = Seconds(0), Value = 1.0 },
				new DiscreteObjectKeyFrame { KeyTime = Seconds(0.3), Value = 0.9 },
				new DiscreteObjectKeyFrame { KeyTime = Seconds(1), Value = 0.5 },
				new DiscreteObjectKeyFrame { KeyTime = Seconds(3), Value = 0.0 },
			},
		};
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		var run = new Run(new Storyboard { Duration = Seconds(0.4), Children = { animation } });
		var seen = new System.Collections.Generic.List<double>();
		target.RegisterPropertyChangedCallback(UIElement.OpacityProperty, (s, e) => seen.Add(target.Opacity));

		try
		{
			await RunWithBusyFrame(target, run, () => { });
			await Task.Delay(100);

			Assert.AreEqual(0.9, target.Opacity, 0.001);
			Assert.IsFalse(seen.Contains(0.5), "Seen: " + string.Join(", ", seen));
		}
		finally
		{
			run.Storyboard.Stop();
		}
	}

	// Runs a storyboard with one frame, from 0.1 s on, that takes longer than the storyboard does. Rendering reaches the
	// animations after it, before any timer can fire.
	private static async Task RunWithBusyFrame(UIElement root, Run run, Action onBusyFrameDrawn)
	{
		var isBusy = false;
		CompositionTarget.Rendering += OnRendering;
#if HAS_UNO
		var hasBeenBusy = false;
		var compositionTarget = (CompositionTarget)root.Visual.CompositionTarget!;
		compositionTarget.FrameRendered += OnFrameRendered;
#endif

		try
		{
			run.Begin();
			await Task.Delay(100);
			isBusy = true;
			await run.WaitForCompleted();
		}
		finally
		{
			CompositionTarget.Rendering -= OnRendering;
#if HAS_UNO
			compositionTarget.FrameRendered -= OnFrameRendered;
#endif
		}

		void OnRendering(object? sender, object e)
		{
			if (isBusy)
			{
				isBusy = false;
				var watch = Stopwatch.StartNew();
				while (watch.Elapsed < Seconds(1.5))
				{
				}

#if HAS_UNO
				hasBeenBusy = true;
#endif
			}
		}

#if HAS_UNO
		void OnFrameRendered()
		{
			if (hasBeenBusy)
			{
				hasBeenBusy = false;
				onBusyFrameDrawn();
			}
		}
#endif
	}

#if HAS_UNO
	// The frame as drawn, after all the Rendering handlers, is only known on Uno.
	private const bool ChecksDrawnFrame = true;
#else
	private const bool ChecksDrawnFrame = false;
#endif

	private static async Task RunCutOff(Timeline animation, DependencyObject target, string property, double duration)
	{
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		var run = new Run(new Storyboard { Duration = Seconds(duration), Children = { animation } });

		// Left filling for the caller to check the held value: the target is not used after the test.
		run.Begin();
		await run.WaitForCompleted();
		run.AssertCompletedNotBefore(duration);
	}

	private static async Task<Border> LoadTarget()
	{
		var target = CreateTarget();
		await UITestHelper.Load(target);
		return target;
	}

	private static Border CreateTarget() => new()
	{
		Width = BaseValue * 100,
		Height = 20,
		Opacity = BaseValue,
		Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
	};

	// Creates an animation, with a way to read what it animates and the value it should end on.
	private static (Timeline Animation, Func<double> Read, double EndValue) Animate(string kind, Border target, double duration)
	{
		var brush = (SolidColorBrush)target.Background;
		var black = Color.FromArgb(255, 0, 0, 0);
		var gray = Color.FromArgb(255, 200, 200, 200);
		var end = Seconds(duration);
		Timeline animation = kind switch
		{
			"By" => new DoubleAnimation { By = 0.5, Duration = end },
			"FromTo" => new DoubleAnimation { From = 1, To = 0, Duration = end },
			"DoubleKeyFrames" => new DoubleAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new LinearDoubleKeyFrame { KeyTime = Seconds(0), Value = 1 },
					new LinearDoubleKeyFrame { KeyTime = end / 2, Value = 0.8 },
					new LinearDoubleKeyFrame { KeyTime = end, Value = 0 },
				},
			},
			"ObjectKeyFrames" => new ObjectAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new DiscreteObjectKeyFrame { KeyTime = Seconds(0), Value = 1.0 },
					new DiscreteObjectKeyFrame { KeyTime = end, Value = 0.0 },
				},
			},
			"Color" => new ColorAnimation { From = black, To = gray, Duration = end },
			"ColorKeyFrames" => new ColorAnimationUsingKeyFrames
			{
				KeyFrames =
				{
					new LinearColorKeyFrame { KeyTime = Seconds(0), Value = black },
					new LinearColorKeyFrame { KeyTime = end, Value = gray },
				},
			},
			_ => throw new ArgumentOutOfRangeException(nameof(kind)),
		};

		var isColor = kind.StartsWith("Color", StringComparison.Ordinal);
		Storyboard.SetTarget(animation, isColor ? brush : target);
		Storyboard.SetTargetProperty(animation, isColor ? "Color" : "Opacity");
		return (animation, isColor ? () => brush.Color.R : () => target.Opacity, isColor ? 200 : kind == "By" ? 0.8 : 0);
	}

	// Three visual states: one with the storyboard, one that animates the same property, and one without a storyboard.
	private static UserControl LoadStates(string animation, string storyboardAttributes)
		=> (UserControl)XamlReader.Load($"""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup>
							<VisualState x:Name="First">
								<Storyboard {storyboardAttributes}>
									{animation}
								</Storyboard>
							</VisualState>
							<VisualState x:Name="Second">
								<Storyboard>
									<DoubleAnimation To="0.9" Duration="0" Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" />
								</Storyboard>
							</VisualState>
							<VisualState x:Name="Empty" />
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<Border x:Name="Target" Width="20" Height="20" />
				</Grid>
			</UserControl>
			""");

	private static (Border Target, Storyboard Storyboard) GetStateParts(UserControl control)
	{
		var grid = (Grid)control.Content;
		return ((Border)grid.Children[0], VisualStateManager.GetVisualStateGroups(grid)[0].States[0].Storyboard);
	}

	// Animates Opacity, or Width for an animation that needs EnableDependentAnimation, from 1 to 0.
	private static DoubleAnimation Fade(Border target, double duration, bool isDependent = false)
	{
		var animation = new DoubleAnimation
		{
			From = isDependent ? 100 : 1,
			To = 0,
			Duration = Seconds(duration),
			EnableDependentAnimation = isDependent,
		};
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, isDependent ? "Width" : "Opacity");
		return animation;
	}

	private static Task WaitFor(Func<bool> condition, string? message = null) => WindowHelper.WaitFor(condition, timeoutMS: 5000, message: message);

	private static double Read(Border target, bool isDependent) => isDependent ? target.Width / 100 : target.Opacity;

	private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

	private static void AssertNotBefore(double expected, TimeSpan actual)
		=> Assert.IsTrue(actual.TotalSeconds >= expected - Tolerance, $"Expected not before {expected} s, but was {actual.TotalSeconds:0.000} s.");

	private sealed class Run
	{
		private readonly Stopwatch _stopwatch = new();
		private TimeSpan _completedAt;

		public Run(Storyboard storyboard)
		{
			Storyboard = storyboard;
			storyboard.Completed += (s, e) =>
			{
				CompletedCount++;
				_completedAt = _stopwatch.Elapsed;
			};
		}

		public Storyboard Storyboard { get; }

		public int CompletedCount { get; private set; }

		public TimeSpan CompletedAt => _completedAt;

		public TimeSpan Elapsed => _stopwatch.Elapsed;

		public void Begin()
		{
			_stopwatch.Start();
			Storyboard.Begin();
		}

		public Task WaitForCompleted() => WaitFor(() => CompletedCount > 0, "The storyboard should complete.");

		public void AssertCompletedNotBefore(double expected) => AssertNotBefore(expected, _completedAt);
	}
}
