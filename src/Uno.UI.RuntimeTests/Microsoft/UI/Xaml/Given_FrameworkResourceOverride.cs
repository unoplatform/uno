using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	/// <summary>
	/// Which framework resources an application's resources override, measured on WinUI. Framework resources are built
	/// once per process and keep the value they were built with, so each test reads one that nothing else in the tests
	/// reads afterwards: FlyoutPickerTitleTextBlockStyle is used only by the ListPickerFlyout template, and
	/// SystemControlBackgroundChromeBlackLowBrush only through a Generic.xaml alias that XamlControlsResources redefines.
	/// </summary>
	[TestClass]
	[RunsOnUIThread]
	public class Given_FrameworkResourceOverride
	{
		private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Page_Defines_Key_Read_By_Implicit_Framework_Style()
		{
			// The built-in RepeatButton style reads {StaticResource ButtonPadding}: the application's value, never the page's.
			var root = (Grid)XamlReader.Load($"""
				<Grid {Ns}>
					<Grid.Resources>
						<Thickness x:Key="ButtonPadding">20</Thickness>
					</Grid.Resources>
					<RepeatButton x:Name="SUT" Content="a">
						<RepeatButton.Style>
							<Style TargetType="RepeatButton" />
						</RepeatButton.Style>
					</RepeatButton>
				</Grid>
				""");

			await UITestHelper.Load(root);

			Assert.AreEqual(Application.Current.Resources["ButtonPadding"], ((RepeatButton)root.FindName("SUT")).Padding);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_App_Defines_Theme_Key_Read_By_Keyed_Framework_Style()
		{
			// FlyoutPickerTitleTextBlockStyle reads TextStyleLargeFontSize, which the framework has in its theme dictionaries.
			var app = Application.Current.Resources;
			app["TextStyleLargeFontSize"] = 41.0;
			try
			{
				var SUT = (TextBlock)XamlReader.Load($"""<TextBlock {Ns} Text="b" Style="{"{"}StaticResource FlyoutPickerTitleTextBlockStyle{"}"}" />""");

				await UITestHelper.Load(SUT);

				Assert.AreEqual(41.0, SUT.FontSize);
			}
			finally
			{
				app.Remove("TextStyleLargeFontSize");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Page_Defines_Theme_Key_Read_By_Keyed_Framework_Style()
		{
			var root = (Grid)XamlReader.Load($"""
				<Grid {Ns}>
					<Grid.Resources>
						<x:Boolean x:Key="UseSystemFocusVisuals">False</x:Boolean>
					</Grid.Resources>
					<Button x:Name="SUT" Content="b" Style="{"{"}StaticResource TextBlockButtonStyle{"}"}" />
				</Grid>
				""");

			await UITestHelper.Load(root);

			Assert.IsTrue(((Button)root.FindName("SUT")).UseSystemFocusVisuals);
		}

		[TestMethod]
		// WinUI applies the override only while nothing in the process has built this brush yet (measured: built before, it
		// keeps #33000000), and earlier tests on the WinAppSDK lane may build it.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_App_Defines_Theme_Key_Read_By_Framework_Theme_Value()
		{
			// SystemControlBackgroundChromeBlackLowBrush, in the framework's theme dictionaries, reads {StaticResource SystemChromeBlackLowColor}.
			var color = ColorHelper.FromArgb(255, 0x10, 0x20, 0x30);
			var app = Application.Current.Resources;
			app["SystemChromeBlackLowColor"] = color;
			try
			{
				var SUT = (Border)XamlReader.Load($"""<Border {Ns} Width="10" Height="10" Background="{"{"}StaticResource SystemControlBackgroundChromeBlackLowBrush{"}"}" />""");

				await UITestHelper.Load(SUT);

				Assert.AreEqual(color, ((SolidColorBrush)SUT.Background).Color);
			}
			finally
			{
				app.Remove("SystemChromeBlackLowColor");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Page_Defines_Theme_Key_Read_By_Framework_Theme_Value()
		{
			var root = (Grid)XamlReader.Load($"""
				<Grid {Ns}>
					<Grid.Resources>
						<Color x:Key="SystemChromeBlackMediumLowColor">#FF405060</Color>
					</Grid.Resources>
					<Border x:Name="SUT" Width="10" Height="10" Background="{"{"}StaticResource SystemControlForegroundChromeBlackMediumLowBrush{"}"}" />
				</Grid>
				""");

			await UITestHelper.Load(root);

			Assert.AreEqual(ColorHelper.FromArgb(0x66, 0, 0, 0), ((SolidColorBrush)((Border)root.FindName("SUT")).Background).Color);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_App_Defines_Key_Read_By_Keyed_Framework_Style()
		{
			// HeaderTextBlockStyle is BasedOn="{StaticResource BaseTextBlockStyle}", a top-level framework key: the framework's own.
			var app = Application.Current.Resources;
			var hadOwnValue = app.Keys.Contains("BaseTextBlockStyle");
			var original = hadOwnValue ? app["BaseTextBlockStyle"] : null;
			var style = new Style(typeof(TextBlock));
			style.Setters.Add(new Setter(TextBlock.CharacterSpacingProperty, 123));
			app["BaseTextBlockStyle"] = style;
			try
			{
				var SUT = (TextBlock)XamlReader.Load($"""<TextBlock {Ns} Text="e" Style="{"{"}StaticResource HeaderTextBlockStyle{"}"}" />""");

				await UITestHelper.Load(SUT);

				Assert.AreEqual(0, SUT.CharacterSpacing);
			}
			finally
			{
				app.Remove("BaseTextBlockStyle");
				if (hadOwnValue)
				{
					app["BaseTextBlockStyle"] = original;
				}
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Page_Defines_Key_Read_By_Keyed_Framework_Style()
		{
			var root = (Grid)XamlReader.Load($"""
				<Grid {Ns}>
					<Grid.Resources>
						<Style x:Key="BaseTextBlockStyle" TargetType="TextBlock">
							<Setter Property="CharacterSpacing" Value="321" />
						</Style>
					</Grid.Resources>
					<TextBlock x:Name="SUT" Text="e" Style="{"{"}StaticResource SubheaderTextBlockStyle{"}"}" />
				</Grid>
				""");

			await UITestHelper.Load(root);

			Assert.AreEqual(0, ((TextBlock)root.FindName("SUT")).CharacterSpacing);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Keyed_Framework_Style_Is_Based_On_A_Key_Fluent_Defines()
		{
			// SubheaderTextBlockStyle is BasedOn="{StaticResource BaseTextBlockStyle}", which XamlControlsResources also defines
			// (with CharacterEllipsis trimming): a keyed framework style keeps the framework's own.
			var SUT = (TextBlock)XamlReader.Load($"""<TextBlock {Ns} Text="m" Style="{"{"}StaticResource SubheaderTextBlockStyle{"}"}" />""");

			await UITestHelper.Load(SUT);

			Assert.AreEqual(TextTrimming.None, SUT.TextTrimming);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_App_Defines_Lightweight_Styling_Key()
		{
			var color = ColorHelper.FromArgb(255, 0x0A, 0x0B, 0x0C);
			var app = Application.Current.Resources;
			app["ButtonBackground"] = new SolidColorBrush(color);
			try
			{
				var SUT = new Button { Content = "d" };

				await UITestHelper.Load(SUT);

				Assert.AreEqual(color, ((SolidColorBrush)SUT.Background).Color);
			}
			finally
			{
				app.Remove("ButtonBackground");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26831")]
		public async Task When_Page_Defines_Lightweight_Styling_Key()
		{
			var root = (Grid)XamlReader.Load($"""
				<Grid {Ns}>
					<Grid.Resources>
						<SolidColorBrush x:Key="ButtonBackground" Color="#FF0D0E0F" />
					</Grid.Resources>
					<Button x:Name="SUT" Content="d" />
				</Grid>
				""");

			await UITestHelper.Load(root);

			Assert.AreEqual(ColorHelper.FromArgb(255, 0x0D, 0x0E, 0x0F), ((SolidColorBrush)((Button)root.FindName("SUT")).Background).Color);
		}
	}
}
