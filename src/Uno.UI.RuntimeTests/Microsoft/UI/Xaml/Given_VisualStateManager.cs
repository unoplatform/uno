using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using SamplesApp.UITests;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls;
using Private.Infrastructure;
namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

[TestClass]
[RunsOnUIThread]
public partial class Given_VisualStateManager
{
	[TestMethod]
	public async Task When_Transition_Modifies_SubProperty_Of_Property_Set_By_Previous_State()
	{
		var root = new When_Transition_Modifies_SubProperty();
		await UITestHelper.Load(root);
		var control = (Control)root.FindName("control");
		var border = (Border)root.FindName("SUT_BackgroundBorder");
		Assert.AreEqual(Microsoft.UI.Colors.Green, ((SolidColorBrush)border.Background).Color);

		VisualStateManager.GoToState(control, "Red", true);
		await Task.Delay(1000);
		Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)border.Background).Color);

		VisualStateManager.GoToState(control, "Green", true);
		await Task.Delay(1000);
		Assert.AreEqual(Microsoft.UI.Colors.Green, ((SolidColorBrush)border.Background).Color);

		VisualStateManager.GoToState(control, "Red", true);
		await Task.Delay(1000);
		Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)border.Background).Color);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24600")]
	public async Task When_Setter_Value_Equals_Inherited_Value_Setter_Still_Wins()
	{
		// The setter's value is the very brush the target already inherits.
		var host = (UserControl)XamlReader.Load(
			"""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<UserControl.Resources>
					<SolidColorBrush x:Key="SharedBrush" Color="Red" />
				</UserControl.Resources>
				<UserControl.Foreground>
					<StaticResource ResourceKey="SharedBrush" />
				</UserControl.Foreground>
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup>
							<VisualState x:Name="Active">
								<VisualState.StateTriggers>
									<StateTrigger IsActive="False" />
								</VisualState.StateTriggers>
								<VisualState.Setters>
									<Setter Target="target.Foreground" Value="{StaticResource SharedBrush}" />
								</VisualState.Setters>
							</VisualState>
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<ContentControl x:Name="target" Content="Target" />
				</Grid>
			</UserControl>
			""");

		await UITestHelper.Load(host);

		var target = (ContentControl)host.FindName("target");
		var group = VisualStateManager.GetVisualStateGroups((Grid)host.Content)[0];
		var trigger = (StateTrigger)group.States[0].StateTriggers[0];
		var sharedBrush = host.Resources["SharedBrush"];
		Assert.AreSame(sharedBrush, target.Foreground);

		trigger.IsActive = true;
		await TestServices.WindowHelper.WaitForIdle();

		host.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Blue);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreSame(sharedBrush, target.Foreground, "The active setter should keep its value over the inherited one.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	public async Task When_GoToState_Current_State_Without_Transitions_Setter_Binding_Is_Reevaluated()
	{
		var (control, bar) = await LoadStatesControl();
		control.Tag = 30d;
		VisualStateManager.GoToState(control, "BoundSetter", false);
		await UITestHelper.WaitFor(() => bar.Width == 30);

		control.Tag = 60d;
		VisualStateManager.GoToState(control, "BoundSetter", false);

		await UITestHelper.WaitFor(() => bar.Width == 60, message: "The setter should pick up the new bound value.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	public async Task When_GoToState_Current_State_Without_Transitions_Storyboard_Completes_With_New_Values()
	{
		var (control, bar) = await LoadStatesControl();
		control.Tag = 30d;
		VisualStateManager.GoToState(control, "BoundAnimation", false);
		await UITestHelper.WaitFor(() => bar.Width == 30);

		control.Tag = 60d;
		VisualStateManager.GoToState(control, "BoundAnimation", false);

		await UITestHelper.WaitFor(() => bar.Width == 60, message: "The filling animation should be completed again with its new To value.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	public async Task When_GoToState_Current_State_Without_Transitions_Animation_Keeps_Precedence_Over_Setter()
	{
		var (control, bar) = await LoadStatesControl();
		VisualStateManager.GoToState(control, "SetterAndAnimation", false);
		await UITestHelper.WaitFor(() => bar.Width == 40);

		VisualStateManager.GoToState(control, "SetterAndAnimation", false);
		await UITestHelper.WaitForIdle();

		Assert.AreEqual(40, bar.Width, "The state's animation should keep precedence over its setter on the same property.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI ends transitions at once when the system turns animations off, as on CI agents.
	public async Task When_GoToState_Current_State_Without_Transitions_During_Transition()
	{
		var (control, bar) = await LoadStatesControl();
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "Idle", false);
		var transitionCompleted = false;
		group.CurrentStateChanged += (s, e) => transitionCompleted |= e.NewState?.Name == "AfterTransition";

		VisualStateManager.GoToState(control, "AfterTransition", true);
		await UITestHelper.WaitForIdle();
		Assert.IsFalse(transitionCompleted, "The 10s transition should still be running.");

		VisualStateManager.GoToState(control, "AfterTransition", false);

		await UITestHelper.WaitFor(() => transitionCompleted && bar.Width == 40, message: "Going to the state without transitions should complete the running transition.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI ends transitions at once when the system turns animations off, as on CI agents.
	public async Task When_GoToState_Current_State_Without_Transitions_Completes_Transition_Into_Another_State()
	{
		var (control, bar) = await LoadStatesControl();
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "Idle", false);
		group.CurrentStateChanged += (s, e) =>
		{
			if (e.NewState?.Name == "AfterTransition")
			{
				VisualStateManager.GoToState(control, "Idle", false);
			}
		};

		VisualStateManager.GoToState(control, "AfterTransition", true);
		await UITestHelper.WaitForIdle();
		VisualStateManager.GoToState(control, "AfterTransition", false);

		await UITestHelper.WaitFor(() => group.CurrentState?.Name == "Idle", message: "The handler should move on to the next state.");
		await UITestHelper.WaitForIdle();
		Assert.IsTrue(double.IsNaN(bar.Height), $"The setter of the state left from the handler should stay removed, but Height is {bar.Height}.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_GoToState_Current_State_Forever_Storyboard(bool useTransitions)
	{
		var (control, bar) = await LoadStatesControl();
		VisualStateManager.GoToState(control, "Forever", false);
		await UITestHelper.WaitFor(() => bar.Width > 10);

		VisualStateManager.GoToState(control, "Forever", useTransitions);
		await UITestHelper.WaitForIdle();

		if (useTransitions)
		{
			var width = bar.Width;
			await UITestHelper.WaitFor(() => bar.Width != width, message: "Going to the current state with transitions should leave the animation running.");
		}
		else
		{
			// Like WinUI, completing a storyboard that never ends stops it.
			await UITestHelper.WaitFor(() => bar.Width == 5, message: "The never-ending animation should be stopped.");
			await Task.Delay(200);
			Assert.AreEqual(5, bar.Width);
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Transition_Finished_Its_Values_Do_Not_Come_Back(bool leaveTree)
	{
		var (page, control, part) = await LoadTransitionsControl();
		await GoToStateAndWait(control, "Shown");
		Assert.AreEqual(Visibility.Visible, part.Visibility);

		// The second round runs a transition that already finished once.
		for (var i = 0; i < 2; i++)
		{
			await GoToStateAndWait(control, "Hidden");
			AssertHidden("after the transition");

			await ChangeThemeOrLeaveTree(page, control, leaveTree);
			AssertHidden("afterwards");

			await GoToStateAndWait(control, "Shown");
			Assert.AreEqual(Visibility.Visible, part.Visibility);
			Assert.AreEqual(1, part.Opacity);
		}

		void AssertHidden(string when)
		{
			Assert.AreEqual(Visibility.Collapsed, part.Visibility, when);
			Assert.AreEqual(1, part.Opacity, when);
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Transition_Finished_State_Storyboard_Keeps_Its_Values(bool leaveTree)
	{
		var (page, control, part) = await LoadTransitionsControl();
		await GoToStateAndWait(control, "Held");
		AssertHeld("after the transition");

		await ChangeThemeOrLeaveTree(page, control, leaveTree);
		AssertHeld("afterwards");

		void AssertHeld(string when)
		{
			// Width is animated by the transition and the state, Height and Opacity by the transition only.
			Assert.AreEqual(30, part.Width, when);
			Assert.AreEqual(10, part.Height, when);
			Assert.AreEqual(1, part.Opacity, when);
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Transition_Interrupted_Its_Values_Do_Not_Come_Back(bool leaveTree)
	{
		var (page, control, part) = await LoadTransitionsControl();
		await GoToStateAndWait(control, "Shown");

		// The transition to Slow takes 10s.
		VisualStateManager.GoToState(control, "Slow", true);
		await UITestHelper.WaitForIdle();
		await GoToStateAndWait(control, "Held");
		AssertHeld("after the second transition");

		await ChangeThemeOrLeaveTree(page, control, leaveTree);
		AssertHeld("afterwards");

		void AssertHeld(string when)
		{
			Assert.AreEqual(30, part.Width, when);
			Assert.AreEqual(10, part.Height, when);
			Assert.AreEqual(Visibility.Collapsed, part.Visibility, when);
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_State_Changed_Without_Transitions_Values_Stay(bool leaveTree)
	{
		var (page, control, part) = await LoadTransitionsControl();
		await GoToStateAndWait(control, "Shown", useTransitions: false);
		await GoToStateAndWait(control, "Hidden", useTransitions: false);
		Assert.AreEqual(Visibility.Collapsed, part.Visibility);
		await ChangeThemeOrLeaveTree(page, control, leaveTree);
		Assert.AreEqual(Visibility.Collapsed, part.Visibility);
		Assert.AreEqual(1, part.Opacity);

		await GoToStateAndWait(control, "Held", useTransitions: false);
		Assert.AreEqual(30, part.Width);
		await ChangeThemeOrLeaveTree(page, control, leaveTree);
		Assert.AreEqual(30, part.Width);
		Assert.AreEqual(10, part.Height);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Transition_Has_Only_A_GeneratedDuration_State_Keeps_Its_Values(bool leaveTree)
	{
		var (page, control, part) = await LoadTransitionsControl();
		await GoToStateAndWait(control, "Generated");
		await UITestHelper.WaitFor(() => part.Width == 40);

		await ChangeThemeOrLeaveTree(page, control, leaveTree);
		Assert.AreEqual(40, part.Width);
	}

	[TestMethod]
	[DataRow(1)]
	[DataRow(3)]
	public async Task When_Interrupted_Transition_Runs_Again_For_Another_State(int interruptions)
	{
		var (_, control, part) = await LoadTransitionsControl(
			"""
			<VisualTransition From="A">
				<Storyboard>
					<DoubleAnimation Storyboard.TargetName="Part" Storyboard.TargetProperty="Opacity" To="0.2" Duration="0:0:0.3" />
				</Storyboard>
			</VisualTransition>
			""",
			"""
			<VisualState x:Name="A" />
			<VisualState x:Name="B">
				<VisualState.Setters>
					<Setter Target="Part.Height" Value="20" />
				</VisualState.Setters>
			</VisualState>
			<VisualState x:Name="C">
				<VisualState.Setters>
					<Setter Target="Part.Width" Value="30" />
				</VisualState.Setters>
			</VisualState>
			""");
		VisualStateManager.GoToState(control, "A", false);
		for (var i = 0; i < interruptions; i++)
		{
			VisualStateManager.GoToState(control, "B", true);
			await UITestHelper.WaitForIdle();
			VisualStateManager.GoToState(control, "A", false);
			await UITestHelper.WaitForIdle();
		}

		var changes = new List<string>();
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		group.CurrentStateChanged += (s, e) => changes.Add($"{e.OldState?.Name}>{e.NewState?.Name}");
		await GoToStateAndWait(control, "C");

		CollectionAssert.AreEqual(new[] { "A>C" }, changes, string.Join(", ", changes));
		Assert.AreEqual(30, part.Width);
		Assert.AreEqual(10, part.Height, "The state of the interrupted transitions was applied.");
	}

	private static async Task GoToStateAndWait(Control control, string state, bool useTransitions = true)
	{
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		var changed = false;
		void OnChanged(object sender, VisualStateChangedEventArgs args) => changed |= args.NewState?.Name == state;
		group.CurrentStateChanged += OnChanged;
		Assert.IsTrue(VisualStateManager.GoToState(control, state, useTransitions));
		await UITestHelper.WaitFor(() => changed, timeoutMS: 3000, message: $"The change to {state} never finished.");
		group.CurrentStateChanged -= OnChanged;
		await UITestHelper.WaitForIdle();
	}

	private static async Task ChangeThemeOrLeaveTree(Grid page, Control control, bool leaveTree)
	{
		if (leaveTree)
		{
			page.Children.Remove(control);
			await UITestHelper.WaitForIdle();
			page.Children.Add(control);
			await UITestHelper.WaitFor(() => control.IsLoaded);
		}
		else
		{
			page.RequestedTheme = page.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
		}

		// Animations restarted by either would show their values within a few frames.
		await Task.Delay(200);
		await UITestHelper.WaitForIdle();
	}

	private static Task<(Grid page, Control control, FrameworkElement part)> LoadTransitionsControl()
		=> LoadTransitionsControl(
			"""
			<VisualTransition To="Hidden">
				<Storyboard>
					<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Part" Storyboard.TargetProperty="Visibility">
						<DiscreteObjectKeyFrame KeyTime="0:0:0" Value="Visible" />
					</ObjectAnimationUsingKeyFrames>
					<DoubleAnimation Storyboard.TargetName="Part" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.1" />
				</Storyboard>
			</VisualTransition>
			<VisualTransition To="Held">
				<Storyboard>
					<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Part" Storyboard.TargetProperty="Width">
						<DiscreteObjectKeyFrame KeyTime="0:0:0" Value="20" />
					</ObjectAnimationUsingKeyFrames>
					<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Part" Storyboard.TargetProperty="Height">
						<DiscreteObjectKeyFrame KeyTime="0:0:0" Value="20" />
					</ObjectAnimationUsingKeyFrames>
					<DoubleAnimation Storyboard.TargetName="Part" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.1" />
				</Storyboard>
			</VisualTransition>
			<VisualTransition To="Slow">
				<Storyboard>
					<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Part" Storyboard.TargetProperty="Visibility">
						<DiscreteObjectKeyFrame KeyTime="0:0:0" Value="Visible" />
					</ObjectAnimationUsingKeyFrames>
					<DoubleAnimation Storyboard.TargetName="Part" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:10" />
				</Storyboard>
			</VisualTransition>
			<VisualTransition To="Generated" GeneratedDuration="0:0:0.1" />
			""",
			"""
			<VisualState x:Name="Hidden" />
			<VisualState x:Name="Slow" />
			<VisualState x:Name="Shown">
				<VisualState.Setters>
					<Setter Target="Part.Visibility" Value="Visible" />
				</VisualState.Setters>
			</VisualState>
			<VisualState x:Name="Held">
				<Storyboard>
					<ObjectAnimationUsingKeyFrames Storyboard.TargetName="Part" Storyboard.TargetProperty="Width">
						<DiscreteObjectKeyFrame KeyTime="0:0:0" Value="30" />
					</ObjectAnimationUsingKeyFrames>
				</Storyboard>
			</VisualState>
			<VisualState x:Name="Generated">
				<VisualState.Setters>
					<Setter Target="Part.Width" Value="40" />
				</VisualState.Setters>
			</VisualState>
			""",
			partVisibility: Visibility.Collapsed);

	private static async Task<(Grid page, Control control, FrameworkElement part)> LoadTransitionsControl(string transitions, string states, Visibility partVisibility = Visibility.Visible)
	{
		var control = (ContentControl)XamlReader.Load(
			$"""
			<ContentControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
							xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentControl.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup>
									<VisualStateGroup.Transitions>
										{transitions}
									</VisualStateGroup.Transitions>
									{states}
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<Border x:Name="Part" Width="10" Height="10" Visibility="{partVisibility}" />
						</Grid>
					</ControlTemplate>
				</ContentControl.Template>
			</ContentControl>
			""");
		var page = new Grid { Width = 100, Height = 100, Children = { control } };
		await UITestHelper.Load(page);
		return (page, control, (FrameworkElement)VisualTreeHelper.GetChild(VisualTreeHelper.GetChild(control, 0), 0));
	}

	private static async Task<(Control control, FrameworkElement bar)> LoadStatesControl()
	{
		var root = new When_GoToState_Current_State();
		await UITestHelper.Load(root);

		return (root.Host, root.Host.FindFirstDescendant<Rectangle>());
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task SelectorItem_SelectedState()
	{
		var items = Enumerable.Range(0, 3).ToArray();
		var setup = new GridView
		{
			ItemContainerStyle = VisualStateGridViewItemStyle,
			ItemsSource = items,
			SelectedItem = items.Last(),
		};
		await UITestHelper.Load(setup);

		var container2 = setup.ContainerFromIndex(2) as GridViewItem ?? throw new Exception("Failed to retrieve container at index 2");

		// check if the visual-state is set
		var states = VisualStateHelper.GetCurrentVisualStateName(container2).ToArray();
		Assert.IsTrue(states.Contains("Selected"), $"container2 is not in 'Selected' state: states={states.JoinBy(",")}");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public Task SelectorItem_MultiSelectState_GV() => SelectorItem_MultiSelectState_Impl<GridView>(VisualStateGridViewItemStyle);

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public Task SelectorItem_MultiSelectState_LV() => SelectorItem_MultiSelectState_Impl<ListView>((Style)Application.Current.Resources["ListViewItemExpanded"]);

	// The default GridViewItem style roots on ListViewItemPresenter, which has no template visual states to inspect.
	private static Style VisualStateGridViewItemStyle => (Style)XamlReader.Load(
		"""
		<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
			xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
			TargetType="GridViewItem">
			<Setter Property="Template">
				<Setter.Value>
					<ControlTemplate TargetType="GridViewItem">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="CommonStates">
									<VisualState x:Name="Normal" />
									<VisualState x:Name="PointerOver" />
									<VisualState x:Name="Pressed" />
									<VisualState x:Name="Selected" />
									<VisualState x:Name="PointerOverSelected" />
									<VisualState x:Name="PressedSelected" />
								</VisualStateGroup>
								<VisualStateGroup x:Name="MultiSelectStates">
									<VisualState x:Name="MultiSelectDisabled" />
									<VisualState x:Name="MultiSelectEnabled" />
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<ContentPresenter />
						</Grid>
					</ControlTemplate>
				</Setter.Value>
			</Setter>
		</Style>
		""");

	public async Task SelectorItem_MultiSelectState_Impl<T>(Style itemStyle) where T : ListViewBase, new()
	{
		var items = Enumerable.Range(0, 3).ToArray();
		var setup = new T
		{
			ItemContainerStyle = itemStyle,
			ItemsSource = items,
			SelectionMode = ListViewSelectionMode.Multiple,
		};
		await UITestHelper.Load(setup);

		var container2 = setup.ContainerFromIndex(2) as SelectorItem ?? throw new Exception("Failed to retrieve container at index 2");

		// check if the visual-state is set
		var states = VisualStateHelper.GetCurrentVisualStateName(container2).ToArray();
		Assert.IsTrue(states.Contains("MultiSelectEnabled"), $"container2 is not in 'MultiSelectEnabled' state: states={states.JoinBy(",")}");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/339")]
	public async Task When_VisualState_In_UserControl_No_Trigger()
	{
		var SUT = new VisualStateUserControlWithoutTrigger
		{
			Mode = ButtonMode.Task
		};

		Assert.IsTrue(SUT.IsTaskState);

		await UITestHelper.Load(SUT);

		Assert.IsTrue(SUT.IsTaskState);
		Assert.IsTrue(SUT.IsTaskTextVisible);
		Assert.IsFalse(SUT.IsMessageTextVisible);
		Assert.IsTrue(SUT.LastGoToStateResult);

		SUT.Mode = ButtonMode.Message;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(SUT.IsMessageState);
		Assert.IsTrue(SUT.IsMessageTextVisible);
		Assert.IsFalse(SUT.IsTaskTextVisible);
		Assert.IsTrue(SUT.LastGoToStateResult);

		SUT = new VisualStateUserControlWithoutTrigger
		{
			Mode = ButtonMode.Message
		};

		Assert.IsTrue(SUT.IsMessageState);

		await UITestHelper.Load(SUT);

		SUT.Mode = ButtonMode.Message;
		Assert.IsTrue(SUT.IsMessageState);
		Assert.IsTrue(SUT.IsMessageTextVisible);
		Assert.IsFalse(SUT.IsTaskTextVisible);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/339")]
	public async Task When_VisualState_In_UserControl_With_Trigger_Min()
	{
		var SUT = new VisualStateUserControlWithTrigger
		{
			Mode = ButtonMode.Task
		};

		Assert.IsTrue(SUT.IsTaskState);

		await UITestHelper.Load(SUT);

		// By default, the trigger activates for window width >= 1 == always

		Assert.IsTrue(SUT.IsTriggerState);

		// We can override the trigger

		SUT.Mode = ButtonMode.Message;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(SUT.IsMessageState);
		Assert.IsTrue(SUT.IsMessageTextVisible);
		Assert.IsFalse(SUT.IsTriggerState);
		Assert.IsTrue(SUT.LastGoToStateResult);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/339")]
	public async Task When_VisualState_In_UserControl_With_Trigger_Max()
	{
		var SUT = new VisualStateUserControlWithTrigger
		{
			Mode = ButtonMode.Task
		};

		Assert.IsTrue(SUT.IsTaskState);

		SUT.SetTriggerSize(100000); // Too large window size, so the trigger won't be active

		await UITestHelper.Load(SUT);

		Assert.IsTrue(SUT.IsTaskState);
		Assert.IsFalse(SUT.IsTriggerState);

		// We can still set another state

		SUT.Mode = ButtonMode.Message;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(SUT.IsMessageState);
		Assert.IsTrue(SUT.IsMessageTextVisible);
		Assert.IsFalse(SUT.IsTriggerState);
		Assert.IsTrue(SUT.LastGoToStateResult);
	}

#if HAS_UNO
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19364")]
	public async Task When_StateTriggers_Evaluated_Before_First_Layout()
	{
		MyUserControl uc = new MyUserControl();
		VisualStateManager.SetVisualStateGroups(uc, new List<VisualStateGroup>
		{
			new VisualStateGroup()
			{
				States =
				{
					new VisualState
					{
						Name = "MyVisualState1",
					},
					new VisualState
					{
						Name = "MyVisualState2",
						StateTriggers =
						{
							new AdaptiveTrigger()
							{
								MinWindowWidth = 1
							}
						}
					}
				}
			}
		});

		var contentControl = new ContentControl
		{
			Content = "0",
			ContentTemplate = new DataTemplate(null, (_, _) =>
			{
				return uc;
			})
		};

		await UITestHelper.Load(contentControl, control => control.IsLoaded);
		Assert.AreEqual("MyVisualState2", uc.VisualStateOnFirstMeasure?.Name);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/20708")]
	public async Task When_Custom_StateTriggers_Initial_State()
	{
		var SUT = new When_Custom_StateTriggers_Initial_State();
		await UITestHelper.Load(SUT);
		Assert.AreEqual(50, ((Rectangle)SUT.FindName("rect")).Height);
	}

	private partial class MyUserControl : UserControl
	{
		private bool _firstMeasure = true;
		public VisualState VisualStateOnFirstMeasure { get; set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			if (_firstMeasure)
			{
				_firstMeasure = false;
				VisualStateOnFirstMeasure = VisualStateManager.GetVisualStateGroups(this)[0].CurrentState;
			}
			return base.MeasureOverride(availableSize);
		}
	}
#endif
}
