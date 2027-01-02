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
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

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
		await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)border.Background).Color == Microsoft.UI.Colors.Red, "the state should set the color");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(Microsoft.UI.Colors.Red, ((SolidColorBrush)border.Background).Color);

		VisualStateManager.GoToState(control, "Green", true);
		await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)border.Background).Color == Microsoft.UI.Colors.Green, "the state should set the color");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(Microsoft.UI.Colors.Green, ((SolidColorBrush)border.Background).Color);

		VisualStateManager.GoToState(control, "Red", true);
		await AnimationTestHelper.WaitForFrame(() => ((SolidColorBrush)border.Background).Color == Microsoft.UI.Colors.Red, "the state should set the color");
		await AnimationTestHelper.WaitForFrames();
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
	public async Task When_GoToState_Current_State_Without_Transitions_Setter_Wins_Over_Animation()
	{
		var (control, bar) = await LoadStatesControl();
		VisualStateManager.GoToState(control, "SetterAndAnimation", false);

		// WinUI applies the setter one tick after the animation, whose value only shows until then.
		await UITestHelper.WaitFor(() => bar.Width == 10, message: "the setter should take the property over from the animation of the state");

		VisualStateManager.GoToState(control, "SetterAndAnimation", false);
		await AnimationTestHelper.WaitForFrames();

		Assert.AreEqual(10, bar.Width);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	public async Task When_GoToState_Current_State_Without_Transitions_During_Transition()
	{
		AnimationTestHelper.RequireSystemAnimations();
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
	public async Task When_GoToState_Current_State_Without_Transitions_Completes_Transition_Into_Another_State()
	{
		AnimationTestHelper.RequireSystemAnimations();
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
			await AnimationTestHelper.WaitForFrames();
			Assert.AreEqual(5, bar.Width);
		}
	}

	[TestMethod]
	public async Task When_Setters_Target_Nested_Theme_Colors_Then_Each_Follows_The_Theme()
	{
		var (control, target) = await LoadSetterStates();

		VisualStateManager.GoToState(control, "On", false);
		await AnimationTestHelper.WaitForFrames();
		AssertColors(0xFF000001, 0xFF000002, "light");

		// A theme change only applies the setters again on the next tick (RefreshAllAppliedPropertySetters).
		control.RequestedTheme = ElementTheme.Dark;
		await AnimationTestHelper.WaitForFrames();
		AssertColors(0xFF000003, 0xFF000004, "dark");

		VisualStateManager.GoToState(control, "Off", false);
		await AnimationTestHelper.WaitForFrames();
		AssertColors(0xFFFF0000, 0xFF0000FF, "state left");

		control.RequestedTheme = ElementTheme.Light;
		await AnimationTestHelper.WaitForFrames();
		AssertColors(0xFFFF0000, 0xFF0000FF, "theme changed after the state was left");

		void AssertColors(uint fill, uint stroke, string step)
			=> Assert.AreEqual(
				$"#{fill:X8} #{stroke:X8}",
				$"{((SolidColorBrush)target.Fill).Color} {((SolidColorBrush)target.Stroke).Color}".ToUpperInvariant(),
				step);
	}

	[TestMethod]
	// WinUI applies the UnsetValue object: Tag returns it, Width becomes 1.4E-45, and a brush property crashes the app.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Setter_Value_Is_Unset_And_State_Is_Reentered_Then_Nothing_Is_Set()
	{
		var (control, target) = await LoadSetterStates();
		target.Tag = "local";
		var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(control, 0))[0];
		group.States[2].Setters.Add(new Setter
		{
			Target = new TargetPropertyPath { Target = target, Path = new PropertyPath("Tag") },
			Value = DependencyProperty.UnsetValue,
		});

		VisualStateManager.GoToState(control, "Unset", false);
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual("local", target.Tag);

		VisualStateManager.GoToState(control, "Unset", false);
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual("local", target.Tag);
	}

	private static async Task<(ContentControl Control, Rectangle Target)> LoadSetterStates()
	{
		var control = (ContentControl)XamlReader.Load(
			"""
			<ContentControl
				xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<ContentControl.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="Light">
								<Color x:Key="TestFill">#FF000001</Color>
								<Color x:Key="TestStroke">#FF000002</Color>
							</ResourceDictionary>
							<ResourceDictionary x:Key="Dark">
								<Color x:Key="TestFill">#FF000003</Color>
								<Color x:Key="TestStroke">#FF000004</Color>
							</ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
					</ResourceDictionary>
				</ContentControl.Resources>
				<ContentControl.Template>
					<ControlTemplate TargetType="ContentControl">
						<Grid>
							<VisualStateManager.VisualStateGroups>
								<VisualStateGroup x:Name="TestStates">
									<VisualState x:Name="Off" />
									<VisualState x:Name="On">
										<VisualState.Setters>
											<Setter Target="Target.(Shape.Fill).(SolidColorBrush.Color)" Value="{ThemeResource TestFill}" />
											<Setter Target="Target.(Shape.Stroke).(SolidColorBrush.Color)" Value="{ThemeResource TestStroke}" />
										</VisualState.Setters>
									</VisualState>
									<VisualState x:Name="Unset" />
								</VisualStateGroup>
							</VisualStateManager.VisualStateGroups>
							<Rectangle x:Name="Target" Width="50" Height="50">
								<Rectangle.Fill>
									<SolidColorBrush Color="Red" />
								</Rectangle.Fill>
								<Rectangle.Stroke>
									<SolidColorBrush Color="Blue" />
								</Rectangle.Stroke>
							</Rectangle>
						</Grid>
					</ControlTemplate>
				</ContentControl.Template>
			</ContentControl>
			""");
		control.RequestedTheme = ElementTheme.Light;
		await UITestHelper.Load(control);

		return (control, control.FindFirstDescendant<Rectangle>());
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
