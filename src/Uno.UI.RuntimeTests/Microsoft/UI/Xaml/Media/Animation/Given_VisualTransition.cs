using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>Which visual transition a state change picks, and what it does with the setters and storyboards of both states.</summary>
[TestClass]
[RunsOnUIThread]
public class Given_VisualTransition
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24485")]
	public async Task When_Transition_Has_No_From_And_To_Then_It_Is_The_Default()
	{
		var (control, target) = await LoadControl("""<VisualTransition GeneratedDuration="0:1:0" />""");

		await AssertTransitions(control, target, "Animated", from: 1, to: 0.2);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24485")]
	public async Task When_Transition_Names_An_Unknown_State_Then_That_Name_Is_Ignored()
	{
		var (control, target) = await LoadControl("""<VisualTransition From="Typo" To="Animated" GeneratedDuration="0:1:0" />""");

		await AssertTransitions(control, target, "Animated", from: 1, to: 0.2);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24484")]
	[DataRow("""<VisualTransition From="First" GeneratedDuration="0:1:0" />""", true, DisplayName = "From only")]
	[DataRow("""<VisualTransition To="Animated" GeneratedDuration="0:1:0" />""", true, DisplayName = "To only")]
	[DataRow("""<VisualTransition From="First" To="Second" GeneratedDuration="0:1:0" />""", false, DisplayName = "Other To")]
	[DataRow("""<VisualTransition From="Second" To="Animated" GeneratedDuration="0:1:0" />""", false, DisplayName = "Other From")]
	[DataRow("""<VisualTransition From="First" /><VisualTransition To="Animated" GeneratedDuration="0:1:0" />""", true, DisplayName = "To beats From")]
	[DataRow("""<VisualTransition From="First" GeneratedDuration="0:1:0" /><VisualTransition To="Animated" />""", false, DisplayName = "To without a duration beats From")]
	[DataRow("""<VisualTransition From="First" /><VisualTransition To="Animated" /><VisualTransition From="First" To="Animated" GeneratedDuration="0:1:0" />""", true, DisplayName = "Both beat one")]
	[DataRow("""<VisualTransition From="First" GeneratedDuration="0:1:0" /><VisualTransition To="Animated" GeneratedDuration="0:1:0" /><VisualTransition From="First" To="Animated" />""", false, DisplayName = "Both without a duration beat one")]
	public async Task When_Several_Transitions_Match_Then_The_Best_One_Runs(string transitions, bool isLongTransitionExpected)
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (control, _) = await LoadControl(transitions);
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "First", false);

		VisualStateManager.GoToState(control, "Animated", true);

		// The group stays in the previous state for as long as the transition runs.
		Assert.AreEqual(isLongTransitionExpected ? "First" : "Animated", group.CurrentState?.Name);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24903")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26166")]
	public async Task When_Transition_Runs_Then_CurrentState_Is_Still_The_Previous_State()
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (control, target) = await LoadControl("""<VisualTransition GeneratedDuration="0:1:0" />""");
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrames();
		List<string> events = new();
		group.CurrentStateChanging += (s, e) => events.Add($"changing {e.OldState?.Name} > {e.NewState?.Name}");
		group.CurrentStateChanged += (s, e) => events.Add($"changed {e.OldState?.Name} > {e.NewState?.Name}");

		VisualStateManager.GoToState(control, "Second", true);
		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 0.6, "the transition should run");
		Assert.AreEqual("First", group.CurrentState.Name, "during the transition");

		// Interrupts the transition: Second was never reached.
		VisualStateManager.GoToState(control, "Animated", false);
		await AnimationTestHelper.WaitForFrame(() => group.CurrentState.Name == "Animated" && events.Count >= 3, "the state should change");

		CollectionAssert.AreEqual(new[] { "changing First > Second", "changing First > Animated", "changed First > Animated" }, events);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24484")]
	public async Task When_One_Transition_Matches_From_And_One_Matches_To_Then_To_Wins()
	{
		var (control, target) = await LoadControl("""
			<VisualTransition From="First" GeneratedDuration="0:0:0" />
			<VisualTransition To="Animated" GeneratedDuration="0:1:0" />
			""");
		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.6), "the first state should apply");

		await AssertTransitions(control, target, "Animated", from: 0.6, to: 0.2);
	}

	[TestMethod]
	public async Task When_Both_States_Set_The_Property_Then_It_Is_Interpolated_Between_The_Setters()
	{
		var (control, target) = await LoadControl("""<VisualTransition To="Second" GeneratedDuration="0:1:0" />""");
		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.6), "the first state should apply");

		await AssertTransitions(control, target, "Second", from: 0.6, to: 0.3);
	}

	[TestMethod]
	public async Task When_Both_States_Set_The_Property_Then_The_Base_Value_Never_Shows()
	{
		var (control, target) = await LoadControl("""<VisualTransition To="Second" GeneratedDuration="0:0:0.3" />""");
		VisualStateManager.GoToState(control, "First", false);
		await TestServices.WindowHelper.WaitFor(() => target.Tag is "first", message: "the first state should apply");

		List<object> tags = new();
		void OnRendering(object sender, object e) => tags.Add(target.Tag);
		CompositionTarget.Rendering += OnRendering;
		VisualStateManager.GoToState(control, "Second", true);
		tags.Add(target.Tag);
		await TestServices.WindowHelper.WaitFor(() => target.Tag is "second", message: "the second state should apply");
		CompositionTarget.Rendering -= OnRendering;

		Assert.IsFalse(tags.Contains("base"), string.Join(", ", tags.Distinct()));
	}

	[TestMethod]
	public async Task When_Next_State_Does_Not_Set_The_Property_Then_It_Is_Interpolated_To_The_Base_Value()
	{
		var (control, target) = await LoadControl("""<VisualTransition To="Normal" GeneratedDuration="0:1:0" />""");
		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.6), "the first state should apply");

		await AssertTransitions(control, target, "Normal", from: 0.6, to: 1);
	}

	[TestMethod]
	public async Task When_Storyboard_Of_Transition_Has_Unknown_Target_Then_State_Can_Still_Be_Reached()
	{
		var (control, target) = await LoadControl("""
			<VisualTransition To="Second">
				<Storyboard>
					<DoubleAnimation Storyboard.TargetName="Missing" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.1" />
				</Storyboard>
			</VisualTransition>
			""");
		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.6), "the first state should apply");

		try
		{
			VisualStateManager.GoToState(control, "Second", true);
		}
		catch (Exception)
		{
			// Whether the broken transition throws is not what matters here.
		}

		await AnimationTestHelper.WaitForFrames();
		VisualStateManager.GoToState(control, "Second", false);

		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.3), "the state should apply without the transition");
	}

	[TestMethod]
	public async Task When_CurrentStateChanged_Changes_The_State_Back_Then_That_State_Is_Kept()
	{
		var (control, target) = await LoadControl("");
		VisualStateManager.GoToState(control, "AlsoAnimated", false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.8), "the first state should apply");
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		var changes = 0;
		group.CurrentStateChanged += (s, e) =>
		{
			if (e.NewState.Name == "Animated" && changes++ == 0)
			{
				VisualStateManager.GoToState(control, "AlsoAnimated", false);
			}
		};

		VisualStateManager.GoToState(control, "Animated", false);
		await AnimationTestHelper.WaitForFrame(() => changes == 1, "the event should be raised");
		await AnimationTestHelper.WaitForFrames();

		Assert.AreEqual("AlsoAnimated", group.CurrentState.Name);
		Assert.AreEqual(0.8, target.Opacity, 0.001);
	}

	[TestMethod]
	public async Task When_State_Changes_Then_The_Events_Are_Raised_After_GoToState_Returned()
	{
		var (control, _) = await LoadControl("");
		var root = (FrameworkElement)VisualTreeHelper.GetChild(control, 0);
		var group = VisualStateManager.GetVisualStateGroups(root)[0];
		List<string> events = new();
		void Log(string name, object sender, VisualStateChangedEventArgs args)
		{
			events.Add($"{name} {args.OldState?.Name ?? "none"} > {args.NewState?.Name}, now {group.CurrentState?.Name}");
			Assert.AreSame(root, sender);
			Assert.AreSame(control, args.Control);
		}

		group.CurrentStateChanging += (s, e) => Log("changing", s, e);
		group.CurrentStateChanged += (s, e) => Log("changed", s, e);

		VisualStateManager.GoToState(control, "First", false);
		VisualStateManager.GoToState(control, "Second", false);

		Assert.AreEqual(0, events.Count, "The events should not be raised synchronously.");
		Assert.AreEqual("Second", group.CurrentState.Name);
		await AnimationTestHelper.WaitForFrame(() => events.Count >= 4, "the events should be raised");
		await AnimationTestHelper.WaitForFrames();
		CollectionAssert.AreEqual(
			new[] { "changing none > First, now Second", "changed none > First, now Second", "changing First > Second, now Second", "changed First > Second, now Second" },
			events);
	}

	[TestMethod]
	public async Task When_Transition_Is_Skipped_Then_The_Setters_Apply_On_The_Next_Tick()
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (control, target) = await LoadControl("""<VisualTransition GeneratedDuration="0:1:0" />""");
		VisualStateManager.GoToState(control, "Second", true);
		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 1, "the transition should run");

		VisualStateManager.GoToState(control, "Second", false);

		Assert.IsTrue(target.Opacity > 0.5, $"The setters should be deferred, the value is {target.Opacity}");
		Assert.AreEqual("base", target.Tag, "The setters should be deferred.");
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, 0.3) && target.Tag is "second", "the setters should apply");
	}

	[TestMethod]
	public void When_VisualTransition_Is_Created_Then_GeneratedDuration_Is_Automatic()
		=> Assert.AreEqual(Duration.Automatic, new VisualTransition().GeneratedDuration);

	[TestMethod]
	public async Task When_GeneratedDuration_Is_Not_Set_Then_Uncovered_Properties_Still_Transition()
	{
		var (control, target) = await LoadControl("""
			<VisualTransition To="Animated">
				<Storyboard>
					<DoubleAnimation Storyboard.TargetName="Other" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0:1:0" />
				</Storyboard>
			</VisualTransition>
			""");

		await AssertTransitions(control, target, "Animated", from: 1, to: 0.2);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25285")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Fade_Theme_Animation_Runs_Then_It_Takes_167_Milliseconds(bool fadeIn)
	{
		Border border = new() { Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Pink) };
		await Load(border);
		Timeline animation = fadeIn ? new FadeInThemeAnimation() : new FadeOutThemeAnimation();
		Storyboard.SetTarget(animation, border);
		Storyboard storyboard = new() { Children = { animation } };

		storyboard.Begin();
		storyboard.Pause();
		storyboard.SeekAlignedToLastTick(TimeSpan.FromSeconds(10));

		Assert.AreEqual(167, storyboard.GetCurrentTime().TotalMilliseconds, 1);
		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_CommandBar_With_Light_Dismiss_Overlay_Opens_Then_It_Does_Not_Throw()
	{
		CommandBar commandBar = new()
		{
			LightDismissOverlayMode = LightDismissOverlayMode.On,
			PrimaryCommands = { new AppBarButton { Label = "One" } },
			SecondaryCommands = { new AppBarButton { Label = "Two" } },
		};
		await Load(commandBar);

		var (opened, closed) = (false, false);
		commandBar.Opened += (s, e) => opened = true;
		commandBar.Closed += (s, e) => closed = true;
		commandBar.IsOpen = true;
		await TestServices.WindowHelper.WaitFor(() => opened, message: "the command bar should open");
		commandBar.IsOpen = false;
		await TestServices.WindowHelper.WaitFor(() => closed, message: "the command bar should close");
	}

	[TestMethod]
	public async Task When_State_Trigger_Is_Active_In_Parsed_Xaml_Then_Its_Setters_Apply()
	{
		var (_, target) = await LoadTriggers("");

		Assert.AreEqual(0.6, target.Opacity, 0.001);
	}

	[TestMethod]
	public async Task When_State_Trigger_Sets_The_Initial_State_Then_The_Transition_Runs()
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (group, target) = await LoadTriggers("""<VisualTransition GeneratedDuration="0:1:0" />""");

		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 1, "the value should move towards that of the state");

		Assert.IsTrue(target.Opacity > 0.7, $"The transition should still be running, the value is {target.Opacity}");
		Assert.IsNull(group.CurrentState);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22055")]
	public async Task When_State_Trigger_Changes_The_State_Then_The_Transition_Runs()
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (group, target) = await LoadTriggers("""<VisualTransition To="Off" GeneratedDuration="0:1:0" />""");
		Assert.AreEqual(0.6, target.Opacity, 0.001);
		List<string> events = new();
		group.CurrentStateChanging += (s, e) => events.Add($"changing {e.OldState?.Name} > {e.NewState?.Name}");
		group.CurrentStateChanged += (s, e) => events.Add($"changed {e.OldState?.Name} > {e.NewState?.Name}");

		((StateTrigger)group.States[1].StateTriggers[0]).IsActive = true;
		((StateTrigger)group.States[0].StateTriggers[0]).IsActive = false;

		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 0.6 && events.Count > 0, "the value should move towards that of the new state");
		Assert.IsTrue(target.Opacity > 0.3, $"The transition should still be running, the value is {target.Opacity}");
		Assert.AreEqual("changing On > Off", string.Join(", ", events), "The state is only reached at the end of the transition");
	}

	[TestMethod]
	public async Task When_Control_Leaves_The_Tree_Then_Its_Transition_Ends_Without_Reaching_The_State()
	{
		AnimationTestHelper.RequireSystemAnimations();
		var (control, target) = await LoadControl("""<VisualTransition GeneratedDuration="0:1:0" />""");
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "First", false);
		VisualStateManager.GoToState(control, "Second", true);
		await AnimationTestHelper.WaitForFrame(() => target.Opacity < 0.6, "the transition should run");

		await Load(new Border { Width = 50, Height = 50 });

		// The generated animation skips to its end, the setters that waited for it are dropped.
		Assert.AreEqual(0.3, target.Opacity, 0.001);
		Assert.AreEqual("first", target.Tag);
		Assert.AreEqual("First", group.CurrentState.Name);

		await Load(control);
		VisualStateManager.GoToState(control, "Second", true);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("first", target.Tag, "It is already going to that state");

		VisualStateManager.GoToState(control, "Second", false);
		await AnimationTestHelper.WaitForFrame(() => target.Tag is "second", "the setters should apply again");
		Assert.AreEqual("First", group.CurrentState.Name);

		VisualStateManager.GoToState(control, "First", false);
		await AnimationTestHelper.WaitForFrame(() => target.Tag is "first" && IsClose(target.Opacity, 0.6), "the state should change as usual");
	}

	[TestMethod]
	public async Task When_Transition_Has_No_Duration_Then_Its_Storyboard_Outlives_The_State()
	{
		var (control, target) = await LoadControl("""
			<VisualTransition From="First" To="Second">
				<Storyboard>
					<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Width" To="100" Duration="0" EnableDependentAnimation="True" />
				</Storyboard>
			</VisualTransition>
			""");
		VisualStateManager.GoToState(control, "First", false);
		VisualStateManager.GoToState(control, "Second", true);
		await AnimationTestHelper.WaitForFrame(() => target.Width == 100, "the storyboard should run");
		Assert.AreEqual("second", target.Tag);

		VisualStateManager.GoToState(control, "Normal", false);
		await AnimationTestHelper.WaitForFrames(3);
		Assert.AreEqual("base", target.Tag);
		Assert.AreEqual(100, target.Width);
	}

	private static bool IsClose(double actual, double expected) => Math.Abs(actual - expected) < 0.001;

	/// <summary>
	/// Goes to the state with a transition of a minute, so that the test sees it running however slow the machine is, then
	/// again without transitions, which completes it.
	/// </summary>
	private static async Task AssertTransitions(Control control, UIElement target, string state, double from, double to)
	{
		AnimationTestHelper.RequireSystemAnimations();

		VisualStateManager.GoToState(control, state, true);
		Assert.AreEqual(from, target.Opacity, 0.001, "right after the state change");

		await AnimationTestHelper.WaitForFrame(() => Math.Sign(target.Opacity - from) == Math.Sign(to - from), $"the value should move from {from} towards {to}");
		Assert.IsTrue(Math.Abs(target.Opacity - from) < Math.Abs(to - from) * 0.75, $"The transition should still be running, the value is {target.Opacity}");

		VisualStateManager.GoToState(control, state, false);
		await AnimationTestHelper.WaitForFrame(() => IsClose(target.Opacity, to), $"the final value should be {to}");
	}

	private static async Task Load(FrameworkElement element)
	{
		TestServices.WindowHelper.WindowContent = element;
		await TestServices.WindowHelper.WaitForLoaded(element);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static async Task<(VisualStateGroup Group, FrameworkElement Target)> LoadTriggers(string transitions)
	{
		var control = (UserControl)XamlReader.Load($"""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup>
							<VisualStateGroup.Transitions>{transitions}</VisualStateGroup.Transitions>
							<VisualState x:Name="On">
								<VisualState.StateTriggers><StateTrigger IsActive="True" /></VisualState.StateTriggers>
								<VisualState.Setters><Setter Target="Target.Opacity" Value="0.6" /></VisualState.Setters>
							</VisualState>
							<VisualState x:Name="Off">
								<VisualState.StateTriggers><StateTrigger IsActive="False" /></VisualState.StateTriggers>
								<VisualState.Setters><Setter Target="Target.Opacity" Value="0.2" /></VisualState.Setters>
							</VisualState>
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<Border x:Name="Target" Width="50" Height="50" Background="Pink" />
				</Grid>
			</UserControl>
			""");
		await Load(control);
		var root = (Grid)control.Content;
		return (VisualStateManager.GetVisualStateGroups(root)[0], (FrameworkElement)root.Children[0]);
	}

	private static async Task<(ContentControl Control, FrameworkElement Target)> LoadControl(string transitions)
	{
		var control = (ContentControl)XamlReader.Load($"""
			<ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
							xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentControl.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="States">
									<VisualStateGroup.Transitions>{transitions}</VisualStateGroup.Transitions>
									<VisualState x:Name="Normal" />
									<VisualState x:Name="First">
										<VisualState.Setters>
											<Setter Target="Target.Opacity" Value="0.6" />
											<Setter Target="Target.Tag" Value="first" />
										</VisualState.Setters>
									</VisualState>
									<VisualState x:Name="Second">
										<VisualState.Setters>
											<Setter Target="Target.Opacity" Value="0.3" />
											<Setter Target="Target.Tag" Value="second" />
										</VisualState.Setters>
									</VisualState>
									<VisualState x:Name="Animated">
										<Storyboard>
											<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" To="0.2" Duration="0" />
										</Storyboard>
									</VisualState>
									<VisualState x:Name="AlsoAnimated">
										<Storyboard>
											<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" To="0.8" Duration="0" />
										</Storyboard>
									</VisualState>
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<Border x:Name="Target" Width="50" Height="50" Background="Pink" Tag="base" />
							<Border x:Name="Other" Width="20" Height="20" Background="Blue" />
						</Grid>
					</ControlTemplate>
				</ContentControl.Template>
			</ContentControl>
			""");
		await Load(control);
		return (control, (FrameworkElement)((FrameworkElement)VisualTreeHelper.GetChild(control, 0)).FindName("Target"));
	}
}
