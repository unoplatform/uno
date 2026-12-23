#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// A storyboard nested in the storyboard of a visual state, when the state changes.
[TestClass]
[RunsOnUIThread]
public class Given_VisualStateManager_Nested_Storyboard
{
	private const double BaseValue = 0.3;

	[TestMethod]
	[DataRow(1, false)]
	[DataRow(1, true)]
	[DataRow(2, false)]
	public async Task When_Next_State_Animates_Another_Property(int depth, bool isForever)
	{
		var (control, target) = await Load(depth, isForever ? """RepeatBehavior="Forever" """ : "", nextAnimatesOpacity: false);

		VisualStateManager.GoToState(control, "A", false);
		await WaitFor(() => target.Opacity is > 0.6 and < 0.95);
		VisualStateManager.GoToState(control, "B", false);
		await Task.Delay(300);

		// Nothing animates the first state's property any more, so it is released, and stays so while the next state runs.
		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
		await WaitFor(() => Math.Abs(target.Height - 40) < 0.5);
		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
	}

	[TestMethod]
	[DataRow(1, true)]
	[DataRow(2, true)]
	[DataRow(0, true)]
	[DataRow(1, false)]
	public async Task When_Next_State_Animates_The_Same_Property(int depth, bool isNextNested)
	{
		var (control, target) = await Load(depth, "", nextAnimatesOpacity: true, isNextNested: isNextNested);

		VisualStateManager.GoToState(control, "A", false);
		await WaitFor(() => target.Opacity is > 0.6 and < 0.95);
		var held = target.Opacity;
		VisualStateManager.GoToState(control, "B", false);
		await Task.Delay(200);

		// The next state starts from the current value, and goes down from there to 0.5.
		Assert.IsTrue(target.Opacity is >= 0.49 && target.Opacity <= held + 0.01, $"Expected between 0.5 and {held}, but was {target.Opacity}.");
		await WaitFor(() => Math.Abs(target.Opacity - 0.5) < 0.001);
	}

	[TestMethod]
	[DataRow("Path")]
	[DataRow("Target")]
	[DataRow("TransitionNotUsed")]
	public async Task When_Next_State_Names_The_Same_Property_Differently(string how)
	{
		// The hand-over goes by target and property, however the next storyboard names them.
		var nextPath = how == "Path" ? "(UIElement.Opacity)" : "Opacity";
		var transitions = how == "TransitionNotUsed"
			? """<VisualStateGroup.Transitions><VisualTransition From="A" To="B"><Storyboard><Storyboard><DoubleAnimation From="10" To="40" Duration="0:0:0.4" EnableDependentAnimation="True" Storyboard.TargetName="T" Storyboard.TargetProperty="Height" /></Storyboard></Storyboard></VisualTransition></VisualStateGroup.Transitions>"""
			: "";
		var control = (UserControl)XamlReader.Load($$"""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup x:Name="Group">
							{{transitions}}
							<VisualState x:Name="A"><Storyboard><Storyboard><DoubleAnimation From="1" To="0" Duration="0:0:1.6" Storyboard.TargetName="T" Storyboard.TargetProperty="Opacity" /></Storyboard></Storyboard></VisualState>
							<VisualState x:Name="B"><Storyboard><Storyboard><DoubleAnimation To="0.5" Duration="0:0:1.6" Storyboard.TargetName="T" Storyboard.TargetProperty="{{nextPath}}" /></Storyboard></Storyboard></VisualState>
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<Border x:Name="T" Width="30" Height="20" Opacity="0.3" Background="Red" />
				</Grid>
			</UserControl>
			""");
		await UITestHelper.Load(control);
		var target = (Border)((Grid)control.Content).Children[0];
		if (how == "Target")
		{
			var next = (Timeline)((Storyboard)VisualStateManager.GetVisualStateGroups((Grid)control.Content)[0].States[1].Storyboard.Children[0]).Children[0];
			next.ClearValue(Storyboard.TargetNameProperty);
			Storyboard.SetTarget(next, target);
		}

		VisualStateManager.GoToState(control, "A", false);
		await WaitFor(() => target.Opacity is > 0.6 and < 0.95);
		var held = target.Opacity;
		VisualStateManager.GoToState(control, "B", false);
		await Task.Delay(200);

		Assert.IsTrue(target.Opacity is >= 0.49 && target.Opacity <= held + 0.01, $"Expected between 0.5 and {held}, but was {target.Opacity}.");
		await WaitFor(() => Math.Abs(target.Opacity - 0.5) < 0.001);
	}

	[TestMethod]
	public async Task When_Next_State_Has_No_Nested_Storyboard()
	{
		var (control, target) = await Load(1, "", nextAnimatesOpacity: false);

		VisualStateManager.GoToState(control, "A", false);
		await WaitFor(() => target.Opacity is > 0.6 and < 0.95);
		VisualStateManager.GoToState(control, "C", false);
		await Task.Delay(300);

		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Transition_Hands_Over_To_State(bool nextAnimatesOpacity)
	{
		var (control, target) = await Load(1, "", nextAnimatesOpacity, isTransition: true);
		var transition = VisualStateManager.GetVisualStateGroups((FrameworkElement)control.Content)[0].Transitions[0].Storyboard;
		var transitionCompleted = false;
		transition.Completed += (s, e) => transitionCompleted = true;

		VisualStateManager.GoToState(control, "A", false);
		VisualStateManager.GoToState(control, "B", true);
		await WaitFor(() => transitionCompleted);
		await Task.Delay(150);

		if (nextAnimatesOpacity)
		{
			// The state's animation starts from where the transition ended (0), not from the base value.
			Assert.IsTrue(target.Opacity < 0.25, $"Expected below 0.25, but was {target.Opacity}.");
			await WaitFor(() => Math.Abs(target.Opacity - 0.5) < 0.001);
		}
		else
		{
			await WaitFor(() => Math.Abs(target.Height - 40) < 0.5);
			Assert.AreEqual(BaseValue, target.Opacity, 0.001);
		}
	}

	[TestMethod]
	[DataRow("C")]
	[DataRow("D")]
	public async Task When_Transition_Hands_Over_To_State_Not_Animating_Its_Property(string state)
	{
		var (control, target) = await Load(1, "", nextAnimatesOpacity: false, isTransition: true, transitionTo: state);
		var transition = VisualStateManager.GetVisualStateGroups((FrameworkElement)control.Content)[0].Transitions[0].Storyboard;
		var transitionCompleted = false;
		transition.Completed += (s, e) => transitionCompleted = true;

		VisualStateManager.GoToState(control, "A", false);
		VisualStateManager.GoToState(control, state, true);
		await WaitFor(() => transitionCompleted);
		await Task.Delay(150);
		await WaitFor(() => Math.Abs(target.Height - (state == "D" ? 40 : 20)) < 0.5);

		// The transition's value is released once it has handed over to a state that does not animate the property.
		Assert.AreEqual(BaseValue, target.Opacity, 0.001);
	}

#if HAS_UNO
	// RepositionThemeAnimation ends at once, as it is not implemented: nothing a state change asks of it afterwards may fail.
	[TestMethod]
	[DataRow("D", false)]
	[DataRow("B", true)]
	[DataRow("C", true)]
	public async Task When_Transition_Has_Reposition_Animation(string state, bool isInterrupted)
	{
		var wasFailing = global::Uno.UI.FeatureConfiguration.ApiInformation.IsFailWhenNotImplemented;
		global::Uno.UI.FeatureConfiguration.ApiInformation.IsFailWhenNotImplemented = true;
		try
		{
			var (control, target) = await Load(
				1,
				"",
				nextAnimatesOpacity: false,
				isTransition: true,
				transitionTo: "D",
				transitionExtra: """<RepositionThemeAnimation TargetName="T" FromHorizontalOffset="10" />""");
			var group = VisualStateManager.GetVisualStateGroups((FrameworkElement)control.Content)[0];
			string? current = null;
			group.CurrentStateChanged += (s, e) => current = e.NewState?.Name;

			VisualStateManager.GoToState(control, "A", false);
			VisualStateManager.GoToState(control, "D", true);
			if (isInterrupted)
			{
				VisualStateManager.GoToState(control, state, false);
			}

			await WaitFor(() => current == state);
			await WaitFor(() => Math.Abs(target.Height - (state == "C" ? 20 : 40)) < 0.5);
		}
		finally
		{
			global::Uno.UI.FeatureConfiguration.ApiInformation.IsFailWhenNotImplemented = wasFailing;
		}
	}
#endif

	// State A fades Opacity from 1 to 0, in a storyboard nested `depth` times; B animates Opacity or Height, nested once
	// or not; C animates nothing; D animates Height. With a transition, A is empty and the transition does the fade.
	// Height is animated rather than a transform, whose animated value WinUI does not report.
	private static async Task<(UserControl Control, Border Target)> Load(
		int depth,
		string nestedAttributes,
		bool nextAnimatesOpacity,
		bool isTransition = false,
		bool isNextNested = true,
		string transitionTo = "B",
		string transitionExtra = "")
	{
		static string Nest(string content, int depth, string attributes)
		{
			if (depth == 0)
			{
				return content;
			}

			content = $"<Storyboard {attributes}>{content}</Storyboard>";
			for (var i = 1; i < depth; i++)
			{
				content = $"<Storyboard>{content}</Storyboard>";
			}

			return content;
		}

		var fade = $"""<DoubleAnimation From="1" To="0" Duration="{(isTransition ? "0:0:0.3" : "0:0:1.6")}" Storyboard.TargetName="T" Storyboard.TargetProperty="Opacity" />""";
		var height = """<DoubleAnimation From="10" To="40" Duration="0:0:0.4" EnableDependentAnimation="True" Storyboard.TargetName="T" Storyboard.TargetProperty="Height" />""";
		var next = nextAnimatesOpacity
			? """<DoubleAnimation To="0.5" Duration="0:0:1.6" Storyboard.TargetName="T" Storyboard.TargetProperty="Opacity" />"""
			: height;
		var second = isNextNested ? $"<Storyboard>{next}</Storyboard>" : next;
		var first = isTransition ? "" : $"<Storyboard>{Nest(fade, depth, nestedAttributes)}</Storyboard>";
		var transitions = isTransition
			? $"""<VisualStateGroup.Transitions><VisualTransition From="A" To="{transitionTo}"><Storyboard>{transitionExtra}{Nest(fade, depth, nestedAttributes)}</Storyboard></VisualTransition></VisualStateGroup.Transitions>"""
			: "";

		var control = (UserControl)XamlReader.Load($$"""
			<UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid>
					<VisualStateManager.VisualStateGroups>
						<VisualStateGroup x:Name="Group">
							{{transitions}}
							<VisualState x:Name="A">{{first}}</VisualState>
							<VisualState x:Name="B"><Storyboard>{{second}}</Storyboard></VisualState>
							<VisualState x:Name="C" />
							<VisualState x:Name="D"><Storyboard>{{height}}</Storyboard></VisualState>
						</VisualStateGroup>
					</VisualStateManager.VisualStateGroups>
					<Border x:Name="T" Width="30" Height="20" Opacity="0.3" Background="Red" />
				</Grid>
			</UserControl>
			""");
		await UITestHelper.Load(control);

		return (control, (Border)((Grid)control.Content).Children[0]);
	}

	private static Task WaitFor(Func<bool> condition) => WindowHelper.WaitFor(condition, timeoutMS: 5000);
}
