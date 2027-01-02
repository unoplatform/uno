using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;
using Colors = Microsoft.UI.Colors;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media_Animation;

/// <summary>
/// How WinUI resolves the target of an animation, whether it may run without EnableDependentAnimation, and what happens to
/// brushes and transforms that several elements share.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_AnimationTarget
{
	private const string Namespaces = """xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Transform_Is_In_A_TransformGroup_Then_It_Is_Animated(bool usePropertyPath)
	{
		var border = await LoadBorder();
		ScaleTransform scale = new();
		border.RenderTransform = new TransformGroup { Children = { scale, new RotateTransform() } };

		var storyboard = usePropertyPath
			? CreateAnimation(border, "(UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleX)", 3, 100)
			: CreateAnimation(scale, nameof(ScaleTransform.ScaleX), 3, 100);
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => ScaleX() == 3, message: "the transform of the group should be animated");
		storyboard.Stop();

		double ScaleX() => ((ScaleTransform)((TransformGroup)border.RenderTransform).Children[0]).ScaleX;
	}

	[TestMethod]
	public async Task When_Transform_Is_Removed_From_Its_TransformGroup_Then_It_Is_Not_Animated()
	{
		var border = await LoadBorder();
		ScaleTransform scale = new();
		TransformGroup group = new() { Children = { scale } };
		border.RenderTransform = group;
		group.Children.Remove(scale);

		var completed = false;
		var storyboard = CreateAnimation(scale, nameof(ScaleTransform.ScaleX), 3, 100);
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => completed, message: "the storyboard should complete");
		Assert.AreEqual(1, scale.ScaleX);
		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Foreground_Is_Inherited_By_Inlines_Then_Its_Color_Is_Animated()
	{
		TextBlock textBlock = new() { Foreground = new SolidColorBrush(Colors.Red), FontSize = 24 };
		textBlock.Inlines.Add(new Run { Text = "Run " });
		textBlock.Inlines.Add(new Bold { Inlines = { new Run { Text = "bold" } } });
		await Load(textBlock);

		await AssertForegroundIsAnimated(textBlock, "(TextBlock.Foreground).(SolidColorBrush.Color)", () => ((SolidColorBrush)textBlock.Foreground).Color);
	}

	[TestMethod]
	public async Task When_Foreground_Is_Inherited_By_Blocks_Then_Its_Color_Is_Animated()
	{
		RichTextBlock richTextBlock = new() { Foreground = new SolidColorBrush(Colors.Red) };
		richTextBlock.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Paragraph" } } });
		await Load(richTextBlock);

		await AssertForegroundIsAnimated(richTextBlock, "(RichTextBlock.Foreground).(SolidColorBrush.Color)", () => ((SolidColorBrush)richTextBlock.Foreground).Color);
	}

	[TestMethod]
	public async Task When_Foreground_Of_Control_Is_Inherited_By_Its_Text_Then_Its_Color_Is_Animated()
	{
		var control = (ContentControl)XamlReader.Load($"""
			<ContentControl {Namespaces} Foreground="Red"><TextBlock><Run Text="One" /><Run Text="Two" /></TextBlock></ContentControl>
			""");
		await Load(control);

		await AssertForegroundIsAnimated(control, "(Control.Foreground).(SolidColorBrush.Color)", () => ((SolidColorBrush)control.Foreground).Color);
	}

	private static async Task AssertForegroundIsAnimated(DependencyObject target, string path, Func<Windows.UI.Color> getColor)
	{
		var storyboard = CreateColorAnimation(target, path, Colors.Blue, 100);
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => getColor() == Colors.Blue, message: "the inherited brush should be animated");
		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Brush_Is_Also_A_KeyFrame_Value_Then_Its_Animation_Is_Dependent()
	{
		SolidColorBrush brush = new(Colors.Red);
		var border = await LoadBorder();
		border.Background = brush;
		DiscreteObjectKeyFrame keyFrame = new() { KeyTime = TimeSpan.Zero, Value = brush };

		// The key frame isn't an element, so the animation can't be independent and needs EnableDependentAnimation.
		var storyboard = CreateColorAnimation(brush, nameof(SolidColorBrush.Color), Colors.Blue, 50);
		var completed = false;
		storyboard.Completed += (s, e) => completed = true;
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrame(() => completed, "the storyboard should complete");
		Assert.AreEqual(Colors.Red, brush.Color);
		storyboard.Stop();

		((ColorAnimation)storyboard.Children[0]).EnableDependentAnimation = true;
		storyboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => brush.Color == Colors.Blue, "the dependent animation should run once it is allowed");
		storyboard.Stop();
		GC.KeepAlive(keyFrame);
	}

	[TestMethod]
	public async Task When_Shared_Brush_Is_Animated_Through_A_Path_Then_Other_Elements_Keep_It()
	{
		SolidColorBrush brush = new(Colors.Red);
		var (first, second) = await LoadTwoBorders();
		first.Background = brush;
		second.Background = brush;

		var storyboard = CreateColorAnimation(first, "(Border.Background).(SolidColorBrush.Color)", Colors.Blue, 100);
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => ((SolidColorBrush)first.Background).Color == Colors.Blue, message: "the first element should be animated");
		Assert.AreEqual(Colors.Red, ((SolidColorBrush)second.Background).Color);
		Assert.AreSame(brush, second.Background);
		storyboard.Stop();
	}

	[TestMethod]
	[DataRow("TranslateTransform")]
	[DataRow("CompositeTransform")]
	[DataRow("TransformGroup")]
	public async Task When_Shared_Transform_Is_Animated_Through_A_Path_Then_Other_Elements_Do_Not_Move(string type)
	{
		Transform shared = type switch
		{
			"TranslateTransform" => new TranslateTransform { X = 7 },
			"CompositeTransform" => new CompositeTransform { TranslateX = 7, Rotation = 30 },
			_ => new TransformGroup { Children = { new TranslateTransform { X = 7 } } },
		};
		var path = type switch
		{
			"TranslateTransform" => "(UIElement.RenderTransform).(TranslateTransform.X)",
			"CompositeTransform" => "(UIElement.RenderTransform).(CompositeTransform.TranslateX)",
			_ => "(UIElement.RenderTransform).(TransformGroup.Children)[0].(TranslateTransform.X)",
		};
		var (first, second) = await LoadTwoBorders();
		first.RenderTransform = shared;
		second.RenderTransform = shared;

		var storyboard = CreateAnimation(first, path, 40, 100);
		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => GetX(first) == 40, message: "the first element should be animated");
		Assert.AreEqual(7, GetX(second));
		Assert.AreSame(shared, second.RenderTransform);
		if (first.RenderTransform is CompositeTransform copy)
		{
			Assert.AreEqual(30, copy.Rotation, "the copy should keep the other values of the transform");
		}

		storyboard.Stop();
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(7, GetX(first));

		static double GetX(UIElement element) => element.RenderTransform switch
		{
			TranslateTransform translate => translate.X,
			CompositeTransform composite => composite.TranslateX,
			TransformGroup group => ((TranslateTransform)group.Children[0]).X,
			_ => throw new InvalidOperationException(),
		};
	}

	[TestMethod]
	public async Task When_Brush_Was_Animated_Through_A_Path_Then_Its_Copy_Is_The_Local_Value()
	{
		SolidColorBrush brush = new(Colors.Red);
		var border = await LoadBorder();
		border.Background = brush;

		var storyboard = CreateColorAnimation(border, "(Border.Background).(SolidColorBrush.Color)", Colors.Blue, 50);
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => ((SolidColorBrush)border.Background).Color == Colors.Blue, message: "the brush should be animated");
		storyboard.Stop();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreNotSame(brush, border.Background, "the element should keep the copy");
		Assert.AreSame(border.Background, border.ReadLocalValue(Border.BackgroundProperty), "the copy should be the local value");
		Assert.AreEqual(Colors.Red, ((SolidColorBrush)border.Background).Color);

		border.Background = brush;
		Assert.AreSame(brush, border.Background, "the original brush can be set again");

		storyboard.Begin();
		storyboard.Stop();
		border.ClearValue(Border.BackgroundProperty);
		Assert.IsNull(border.Background, "clearing the property should remove the copy");
	}

	[TestMethod]
	public async Task When_Animation_Replaces_A_Shared_Brush_Then_The_Brush_Is_Not_Copied()
	{
		SolidColorBrush brush = new(Colors.Red);
		var border = await LoadBorder();
		border.Background = brush;

		ObjectAnimationUsingKeyFrames animation = new() { BeginTime = TimeSpan.FromMinutes(1) };
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = new SolidColorBrush(Colors.Blue) });
		Storyboard.SetTarget(animation, border);
		Storyboard.SetTargetProperty(animation, "Background");
		Storyboard storyboard = new() { Children = { animation } };
		storyboard.Begin();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreSame(brush, border.Background);
		storyboard.Stop();
		Assert.AreSame(brush, border.Background);
	}

	[TestMethod]
	public async Task When_Transform_Is_Attached_After_Begin_Then_Its_Animation_Starts()
	{
		var border = await LoadBorder();
		TranslateTransform translate = new();
		DoubleAnimation animation = new() { From = 0, To = 100, Duration = TimeSpan.FromSeconds(20), RepeatBehavior = RepeatBehavior.Forever };
		Storyboard.SetTarget(animation, translate);
		Storyboard.SetTargetProperty(animation, "X");
		Storyboard storyboard = new() { Children = { animation } };
		storyboard.Begin();
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(0, translate.X, "nothing uses the transform yet");

		border.RenderTransform = translate;

#if HAS_UNO
		// Without asking for frames: attaching the transform has to be enough.
		await TestServices.WindowHelper.WaitFor(() => translate.X > 0, timeoutMS: 30_000, message: "the animation should run once its transform is used");
#else
		await AnimationTestHelper.WaitForFrame(() => translate.X > 0, "the animation should run once its transform is used");
#endif
		storyboard.Stop();
	}

	[TestMethod]
	public async Task When_Storyboard_Is_In_Nested_Resources_Then_TargetName_Is_Found_In_The_Whole_NameScope()
	{
		var root = (Grid)XamlReader.Load($"""
			<Grid {Namespaces}>
				<Grid x:Name="Holder">
					<Grid.Resources>
						<Storyboard x:Key="Board">
							<DoubleAnimation Storyboard.TargetName="Target" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0:0:0.05" />
							<DoubleAnimation Storyboard.TargetName="Shift" Storyboard.TargetProperty="X" To="20" Duration="0:0:0.05" />
						</Storyboard>
					</Grid.Resources>
				</Grid>
				<Border x:Name="Target" Width="50" Height="50" Background="Pink">
					<Border.RenderTransform><TranslateTransform x:Name="Shift" /></Border.RenderTransform>
				</Border>
			</Grid>
			""");
		await Load(root);
		var target = (Border)root.Children[1];

		((Storyboard)((Grid)root.Children[0]).Resources["Board"]).Begin();

		await TestServices.WindowHelper.WaitFor(() => target.Opacity == 0.5, message: "the element should be found by its name");
		await TestServices.WindowHelper.WaitFor(() => ((TranslateTransform)target.RenderTransform).X == 20, message: "the transform should be found by its name");
	}

	[TestMethod]
	public async Task When_Target_Is_Set_On_The_Storyboard_Then_It_Wins_Over_The_TargetName_Of_A_Child()
	{
		var root = (Grid)XamlReader.Load($"""
			<Grid {Namespaces}>
				<Grid.Resources>
					<Storyboard x:Key="Board">
						<DoubleAnimation Storyboard.TargetName="Named" Storyboard.TargetProperty="Opacity" To="0.5" Duration="0:0:0.05" />
					</Storyboard>
				</Grid.Resources>
				<Border x:Name="Named" Width="50" Height="50" Background="Pink" />
				<Border x:Name="Other" Width="50" Height="50" Background="Blue" />
			</Grid>
			""");
		await Load(root);
		var storyboard = (Storyboard)root.Resources["Board"];
		Storyboard.SetTarget(storyboard, root.Children[1]);

		storyboard.Begin();

		await TestServices.WindowHelper.WaitFor(() => root.Children[1].Opacity == 0.5, message: "the target of the storyboard should be animated");
		Assert.AreEqual(1, root.Children[0].Opacity);
	}

	[TestMethod]
	public async Task When_Nested_Storyboard_Is_Skipped_To_Fill_Then_It_Does_Not_Throw()
	{
		var border = await LoadBorder();
		var child = CreateAnimation(border, "Opacity", 0.5, 60_000);
		Storyboard parent = new() { Children = { child } };
		parent.Begin();
		await TestServices.WindowHelper.WaitForIdle();

		child.SkipToFill();

		parent.Stop();
	}

	[TestMethod]
	public async Task When_Completed_Handler_Is_Removed_By_An_Earlier_Handler_Then_It_Is_Not_Called()
	{
		var (first, second) = await LoadTwoBorders();
		var firstStoryboard = CreateAnimation(first, "Opacity", 0.5, 0);
		var secondStoryboard = CreateAnimation(second, "Opacity", 0.5, 0);
		var calls = 0;

		void OnCompleted(object sender, object e)
		{
			calls++;
			firstStoryboard.Completed -= OnCompleted;
			secondStoryboard.Completed -= OnCompleted;
		}

		firstStoryboard.Completed += OnCompleted;
		secondStoryboard.Completed += OnCompleted;
		firstStoryboard.Begin();
		secondStoryboard.Begin();

		await AnimationTestHelper.WaitForFrame(() => calls > 0, "one storyboard should complete");
		await AnimationTestHelper.WaitForFrames();
		Assert.AreEqual(1, calls);
	}

	[TestMethod]
	public async Task When_Theme_Animation_Runs_Again_Then_Completed_Is_Raised_Again()
	{
		var border = await LoadBorder();
		RepositionThemeAnimation animation = new() { FromHorizontalOffset = 20 };
		Storyboard.SetTarget(animation, border);
		var calls = 0;
		animation.Completed += (s, e) => calls++;
		Storyboard storyboard = new() { Children = { animation } };

		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => calls == 1, message: "the first run should complete");
		storyboard.Stop();
		storyboard.Begin();
		await TestServices.WindowHelper.WaitFor(() => calls == 2, message: "the second run should complete");
	}

	private static async Task<Border> LoadBorder()
	{
		Border border = new() { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Pink) };
		await Load(border);
		return border;
	}

	private static async Task<(Border First, Border Second)> LoadTwoBorders()
	{
		Border first = new() { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Pink) };
		Border second = new() { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Pink) };
		await Load(new StackPanel { Children = { first, second } });
		return (first, second);
	}

	private static async Task Load(FrameworkElement element)
	{
		TestServices.WindowHelper.WindowContent = element;
		await TestServices.WindowHelper.WaitForLoaded(element);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static Storyboard CreateAnimation(DependencyObject target, string property, double to, int durationMs)
	{
		DoubleAnimation animation = new() { To = to, Duration = TimeSpan.FromMilliseconds(durationMs) };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		return new() { Children = { animation } };
	}

	private static Storyboard CreateColorAnimation(DependencyObject target, string property, Windows.UI.Color to, int durationMs)
	{
		ColorAnimation animation = new() { To = to, Duration = TimeSpan.FromMilliseconds(durationMs) };
		Storyboard.SetTarget(animation, target);
		Storyboard.SetTargetProperty(animation, property);
		return new() { Children = { animation } };
	}
}
