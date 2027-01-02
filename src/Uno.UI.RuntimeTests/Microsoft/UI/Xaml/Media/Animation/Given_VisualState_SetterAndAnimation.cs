using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation.TestPages;
using Windows.UI;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// Visual state setters and animations of the same property: the setter takes the property over from the animation that
/// controls it (VisualStateSetterHelper::PerformSetterOperation). Also the theme that visual state storyboards resolve in.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_VisualState_SetterAndAnimation
{
	private static readonly Color _light = Color.FromArgb(255, 0x11, 0x11, 0x11);
	private static readonly Color _dark = Color.FromArgb(255, 0xEE, 0xEE, 0xEE);

	[TestMethod]
	public async Task When_State_With_Setter_Follows_State_With_Animation_Then_Setter_Applies_At_Once()
	{
		var control = await LoadControl();
		VisualStateManager.GoToState(control, "AnimatesOpacity", false);
		await TestServices.WindowHelper.WaitFor(() => control.Target.Opacity == 0.5, message: "the animation should apply");

		VisualStateManager.GoToState(control, "SetsOpacity", false);

		Assert.AreEqual(0.2, control.Target.Opacity, 0.001, "right after the state change");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(0.2, control.Target.Opacity, 0.001, "after a few frames");
	}

	[TestMethod]
	public async Task When_State_With_Setter_Follows_State_With_Animation_Of_Custom_Property_Then_Setter_Is_Kept()
	{
		var control = await LoadControl();
		VisualStateManager.GoToState(control, "AnimatesProgress", false);
		await TestServices.WindowHelper.WaitFor(() => control.Target.Progress == 0.5, message: "the animation should apply");

		VisualStateManager.GoToState(control, "SetsProgress", false);

		await TestServices.WindowHelper.WaitFor(() => Math.Abs(control.Target.Progress - 0.2) < 0.001, message: "the setter should apply");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(0.2, control.Target.Progress, 0.001);

		VisualStateManager.GoToState(control, "Normal", false);
		await TestServices.WindowHelper.WaitFor(() => control.Target.Progress == 0, message: "the base value should come back");
	}

	[TestMethod]
	public async Task When_Property_Is_Animated_Forever_Then_Setter_Takes_It_Over()
	{
		var control = await LoadControl();
		var storyboard = CreateOpacityStoryboard(control.Target, 0.7, TimeSpan.FromSeconds(0.2));
		((DoubleAnimation)storyboard.Children[0]).From = 0.7;
		storyboard.Children[0].RepeatBehavior = RepeatBehavior.Forever;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => Math.Abs(control.Target.Opacity - 0.7) < 0.001, "the animation should run");

		VisualStateManager.GoToState(control, "SetsOpacity", false);
		await AnimationTestHelper.WaitForFrames();

		Assert.AreEqual(0.2, control.Target.Opacity, 0.001);
		storyboard.Stop();
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(0.2, control.Target.Opacity, 0.001, "stopping the animation should not clear the setter");

		VisualStateManager.GoToState(control, "Normal", false);
		await TestServices.WindowHelper.WaitFor(() => control.Target.Opacity == 1, message: "the base value should come back");
	}

	[TestMethod]
	public async Task When_Filling_Animation_Stops_After_Setter_Then_Setter_Is_Kept()
	{
		var control = await LoadControl();
		var storyboard = CreateOpacityStoryboard(control.Target, 0.7, TimeSpan.Zero);
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => Math.Abs(control.Target.Opacity - 0.7) < 0.001, message: "the animation should fill");

		VisualStateManager.GoToState(control, "SetsOpacity", false);
		await TestServices.WindowHelper.WaitFor(() => Math.Abs(control.Target.Opacity - 0.2) < 0.001, message: "the setter should win");
		storyboard.Stop();
		await AnimationTestHelper.WaitForFrames();

		Assert.AreEqual(0.2, control.Target.Opacity, 0.001);
	}

	[TestMethod]
	public async Task When_Animation_Begins_After_Setter_Then_Animation_Wins_Until_It_Stops()
	{
		var control = await LoadControl();
		VisualStateManager.GoToState(control, "SetsOpacity", false);
		await TestServices.WindowHelper.WaitForIdle();

		var storyboard = CreateOpacityStoryboard(control.Target, 0.7, TimeSpan.Zero);
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => Math.Abs(control.Target.Opacity - 0.7) < 0.001, message: "the later animation should win");

		storyboard.Stop();
		await TestServices.WindowHelper.WaitFor(() => control.Target.Opacity == 1, message: "stopping clears the only animated value");
	}

	[TestMethod]
	public async Task When_Target_Has_Another_Theme_Then_KeyFrame_Resolves_In_The_Theme_Of_The_Storyboard()
	{
		var control = await LoadControl(ElementTheme.Dark);
		control.ThemedTarget.RequestedTheme = ElementTheme.Light;

		VisualStateManager.GoToState(control, "ThemedBackground", false);

		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.Background is not null, message: "the background should be set");
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(_dark, ((SolidColorBrush)control.ThemedTarget.Background).Color);
	}

	[TestMethod]
	public async Task When_Previous_State_Changed_The_Theme_Of_The_Target_Then_KeyFrame_Resolves_In_The_Theme_Of_The_Storyboard()
	{
		var control = await LoadControl(ElementTheme.Dark);
		VisualStateManager.GoToState(control, "LightTarget", false);
		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.ActualTheme == ElementTheme.Light, message: "the first state should change the theme");

		VisualStateManager.GoToState(control, "ThemedBackground", false);

		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.Background is not null, message: "the background should be set");
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(ElementTheme.Dark, control.ThemedTarget.ActualTheme);
		Assert.AreEqual(_dark, ((SolidColorBrush)control.ThemedTarget.Background).Color);
	}

	[TestMethod]
	public async Task When_Theme_Changes_While_Filling_Then_Object_KeyFrame_Is_Updated()
	{
		var control = await LoadControl(ElementTheme.Dark);
		VisualStateManager.GoToState(control, "ThemedBackground", false);
		await TestServices.WindowHelper.WaitFor(() => (control.ThemedTarget.Background as SolidColorBrush)?.Color == _dark, message: "the dark value should apply");

		control.RequestedTheme = ElementTheme.Light;

		await TestServices.WindowHelper.WaitFor(() => ((SolidColorBrush)control.ThemedTarget.Background).Color == _light, message: "the light value should apply");
	}

	[TestMethod]
	public async Task When_Theme_Changes_While_Filling_Then_Double_KeyFrame_Is_Updated()
	{
		var control = await LoadControl(ElementTheme.Dark);
		VisualStateManager.GoToState(control, "ThemedOpacityState", false);
		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.Opacity == 0.75, message: "the dark value should apply");

		control.RequestedTheme = ElementTheme.Light;

		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.Opacity == 0.25, message: "the light value should apply");
	}

	// Both directions, as one of them starts in the theme of the app.
	[TestMethod]
	[DataRow(ElementTheme.Dark, ElementTheme.Light)]
	[DataRow(ElementTheme.Light, ElementTheme.Dark)]
	public async Task When_Theme_Changes_Between_Runs_Then_Storyboard_In_Resources_Uses_The_New_Theme(ElementTheme first, ElementTheme second)
	{
		var control = await LoadControl(first);
		var storyboard = (Storyboard)control.Resources["ThemedStoryboard"];
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => control.ColorBrush.Color == GetColor(first), message: "the first run should use the color of the first theme");
		storyboard.Stop();

		control.RequestedTheme = second;
		await TestServices.WindowHelper.WaitForIdle();
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => control.ColorBrush.Color == GetColor(second), message: "the second run should use the color of the second theme");
	}

	[TestMethod]
	[DataRow(ElementTheme.Dark, ElementTheme.Light)]
	[DataRow(ElementTheme.Light, ElementTheme.Dark)]
	public async Task When_Target_Has_Another_Theme_Then_Storyboard_In_Resources_Uses_The_Theme_Of_The_Resources(ElementTheme theme, ElementTheme targetTheme)
	{
		var control = await LoadControl(theme);
		control.ThemedTarget.RequestedTheme = targetTheme;

		((Storyboard)control.Resources["ThemedBrushStoryboard"]).Begin();

		await TestServices.WindowHelper.WaitFor(() => control.ThemedTarget.Background is not null, message: "the background should be set");
		Assert.AreEqual(GetColor(theme), ((SolidColorBrush)control.ThemedTarget.Background).Color);
	}

#if HAS_UNO
	[TestMethod]
	public async Task When_App_Theme_Changes_Then_Storyboard_In_App_Resources_Uses_The_New_Theme()
	{
		const string key = "AppThemedStoryboard";
		using var light = ThemeHelper.UseSystemThemeOverride(ApplicationTheme.Light);
		var storyboard = (Storyboard)XamlReader.Load(
			"""
			<Storyboard xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<ColorAnimationUsingKeyFrames>
					<LinearColorKeyFrame KeyTime="0" Value="{ThemeResource SystemBaseHighColor}" />
				</ColorAnimationUsingKeyFrames>
			</Storyboard>
			""");
		var keyFrame = ((ColorAnimationUsingKeyFrames)storyboard.Children[0]).KeyFrames[0];
		Application.Current.Resources[key] = storyboard;
		try
		{
			Assert.AreEqual(Colors.Black, keyFrame.Value);

			using var dark = ThemeHelper.UseSystemThemeOverride(ApplicationTheme.Dark);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(Colors.White, keyFrame.Value);
		}
		finally
		{
			Application.Current.Resources.Remove(key);
		}
	}
#endif

	private static Color GetColor(ElementTheme theme) => theme == ElementTheme.Dark ? _dark : _light;

	private static async Task<SetterAndAnimationControl> LoadControl(ElementTheme theme = ElementTheme.Default)
	{
		SetterAndAnimationControl control = new() { RequestedTheme = theme };
		TestServices.WindowHelper.WindowContent = control;
		await TestServices.WindowHelper.WaitForLoaded(control);
		await TestServices.WindowHelper.WaitForIdle();
		return control;
	}

	private static Storyboard CreateOpacityStoryboard(DependencyObject target, double to, TimeSpan duration)
	{
		DoubleAnimation animation = new() { To = to, Duration = duration };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, "Opacity");
		return new() { Children = { animation } };
	}
}
