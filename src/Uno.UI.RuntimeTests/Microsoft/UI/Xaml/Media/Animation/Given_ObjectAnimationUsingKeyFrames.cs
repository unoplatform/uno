using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_ObjectAnimationUsingKeyFrames
	{

		[TestMethod]
		public async Task When_Theme_Changed_Animated_Value()
		{
			var checkBox = new MyCheckBox() { Content = "CheckBox", IsEnabled = false, RequestedTheme = ElementTheme.Light };
			await UITestHelper.Load(checkBox);
			await TestServices.WindowHelper.WaitFor(() => checkBox.ContentPresenter is not null);

			var lightThemeForeground = TestsColorHelper.ToColor("#5C000000");
			var darkThemeForeground = TestsColorHelper.ToColor("#5DFFFFFF");

			await WaitForForeground(lightThemeForeground);

			checkBox.RequestedTheme = ElementTheme.Dark;
			await WaitForForeground(darkThemeForeground);

			Task WaitForForeground(Windows.UI.Color expected) => TestServices.WindowHelper.WaitFor(
				() => checkBox.ContentPresenter.Foreground is SolidColorBrush brush && brush.Color == expected,
				message: $"The foreground should be {expected}");
		}

		[TestMethod]
		public async Task When_Theme_Changes_While_Inherited_Foreground_Is_Animated()
		{
			TextBlock animated = new() { Text = "Animated" };
			TextBlock reference = new() { Text = "Reference" };
			StackPanel panel = new() { RequestedTheme = ElementTheme.Light, Children = { animated, reference } };
			await UITestHelper.Load(panel, p => p.IsLoaded);
			var storyboard = new ObjectAnimationUsingKeyFrames
			{
				KeyFrames = { new DiscreteObjectKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = new SolidColorBrush(Microsoft.UI.Colors.SeaGreen) } },
			}.BindTo(animated, nameof(TextBlock.Foreground)).ToStoryboard();
			var lightColor = ColorOf(reference);

			storyboard.Begin();
			await TestServices.WindowHelper.WaitFor(() => ColorOf(animated) == Microsoft.UI.Colors.SeaGreen);
			panel.RequestedTheme = ElementTheme.Dark;
			await TestServices.WindowHelper.WaitFor(() => ColorOf(reference) != lightColor);
			Assert.AreEqual(Microsoft.UI.Colors.SeaGreen, ColorOf(animated));

			storyboard.Stop();
			await TestServices.WindowHelper.WaitFor(() => ColorOf(animated) != Microsoft.UI.Colors.SeaGreen);
			Assert.AreEqual(ColorOf(reference), ColorOf(animated));

			static Windows.UI.Color ColorOf(TextBlock text) => ((SolidColorBrush)text.Foreground).Color;
		}

#if HAS_UNO
		// A brush written as text is converted once, not on every tick of the time manager.
		[TestMethod]
		public async Task When_KeyFrame_Value_Is_Text_Then_Target_Keeps_The_Same_Brush()
		{
			TranslateTransform transform = new();
			Border border = new() { Width = 50, Height = 50, RenderTransform = transform };
			await UITestHelper.Load(border);
			DiscreteObjectKeyFrame keyFrame = new() { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = "Red" };
			Storyboard storyboard = new()
			{
				Duration = TimeSpan.FromMinutes(1),
				Children =
				{
					new ObjectAnimationUsingKeyFrames { KeyFrames = { keyFrame } }.BindTo(border, nameof(Border.Background)),
					// Ticks the storyboard on every frame.
					new DoubleAnimation { To = 100, Duration = TimeSpan.FromMinutes(1) }.BindTo(transform, nameof(TranslateTransform.X)),
				},
			};

			try
			{
				storyboard.Begin();
				await TestServices.WindowHelper.WaitFor(() => ColorOf(border) == Microsoft.UI.Colors.Red);
				var brush = border.Background;
				var x = transform.X;
				await TestServices.WindowHelper.WaitFor(() => transform.X > x);

				Assert.AreSame(brush, border.Background);

				keyFrame.Value = "Blue";
				await TestServices.WindowHelper.WaitFor(() => ColorOf(border) == Microsoft.UI.Colors.Blue, message: "a new key frame value should still be used");
			}
			finally
			{
				storyboard.Stop();
			}

			static Windows.UI.Color? ColorOf(Border border) => (border.Background as SolidColorBrush)?.Color;
		}
#endif

		public partial class MyCheckBox : CheckBox
		{
			public ContentPresenter ContentPresenter { get; set; }
			protected override void OnApplyTemplate()
			{
				base.OnApplyTemplate();
				ContentPresenter = GetTemplateChild("ContentPresenter") as ContentPresenter; // This is a ContentPresenter
			}
		}
	}
}
