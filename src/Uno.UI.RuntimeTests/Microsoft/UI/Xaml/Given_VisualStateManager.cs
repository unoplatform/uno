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
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI ends transitions at once when the system turns animations off, as on CI agents.
	public async Task When_Transition_Interrupted_Then_Run_Again_State_Entered_Once()
	{
		var (control, _) = await LoadStatesControl();
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		VisualStateManager.GoToState(control, "Idle", false);
		var entered = 0;
		group.CurrentStateChanged += (s, e) => entered += e.NewState?.Name == "AfterTransition" ? 1 : 0;

		// The ScrollViewer's indicators run the same transition this way at each pointer move during its hold.
		for (var i = 0; i < 3; i++)
		{
			VisualStateManager.GoToState(control, "AfterTransition", true);
			await UITestHelper.WaitForIdle();
			VisualStateManager.GoToState(control, "Idle", true);
		}

		VisualStateManager.GoToState(control, "AfterTransition", true);
		await UITestHelper.WaitForIdle();
		VisualStateManager.GoToState(control, "AfterTransition", false); // Completes the running transition.

		await UITestHelper.WaitFor(() => entered > 0, message: "The transition should complete.");
		await UITestHelper.WaitForIdle();
		Assert.AreEqual(1, entered, "The interrupted transitions should not enter the state again when the transition completes.");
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
