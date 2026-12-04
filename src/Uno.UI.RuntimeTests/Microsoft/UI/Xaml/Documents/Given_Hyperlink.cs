using System;
using System.Linq;
using System.Threading.Tasks;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;
using Uno.UI;
using static Private.Infrastructure.TestServices;
using Uno.Disposables;
using Uno.UI.DevTools.Input;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

[TestClass]
public class Given_Hyperlink
{
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(true, false, "#FF0078D7")]
	[DataRow(false, false, "#FF0078D7")]
	[DataRow(true, true, "#FFA6D8FF")]
	[DataRow(false, true, "#FF004275")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task TestSimpleHyperlink(bool useDark, bool useFluent, string expectedColorCode)
	{
		using var _ = new AccentColorOverride();
		var expectedColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedColorCode);
		using (useDark ? ThemeHelper.UseDarkTheme() : null)
		{
			using (useFluent ? Disposable.Empty : StyleHelper.UseUwpStyles())
			{
				var tb = (TextBlock)XamlReader.Load("""
				<TextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<Hyperlink>Hello</Hyperlink>
				</TextBlock>
				""");
				WindowHelper.WindowContent = tb;
				await WindowHelper.WaitForLoaded(tb);

				var run = (Run)((Hyperlink)tb.Inlines.Single()).Inlines.Single();
				Assert.AreEqual(expectedColor, ((SolidColorBrush)run.Foreground).Color);
			}
		}
	}

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow(true, false, "#FF0078D7", "#99FFFFFF")]
	[DataRow(false, false, "#FF0078D7", "#99000000")]
	[DataRow(true, true, "#FFA6D8FF", "#FFA6D8FF")]
	[DataRow(false, true, "#FF004275", "#FF002642")]
	public async Task TestHoveredHyperlink(bool useDark, bool useFluent, string expectedUnhoveredColorCode, string expectedHoveredColorCode)
	{
		using var _ = new AccentColorOverride();
		var expectedUnhoveredColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedUnhoveredColorCode);
		var expectedHoveredColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedHoveredColorCode);
		using (useDark ? ThemeHelper.UseDarkTheme() : null)
		{
			using (useFluent ? Disposable.Empty : StyleHelper.UseUwpStyles())
			{
				var stackPanel = (StackPanel)XamlReader.Load("""
				<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<TextBlock>
						<Hyperlink>Hello</Hyperlink>
					</TextBlock>
					<TextBlock Text="Bye" />
				</StackPanel>
				""");

				WindowHelper.WindowContent = stackPanel;
				await WindowHelper.WaitForLoaded(stackPanel);
				await WindowHelper.WaitForIdle();

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();

				var tb1 = (TextBlock)stackPanel.Children[0];
				var tb2 = (TextBlock)stackPanel.Children[1];

				mouse.MoveTo(tb1.GetAbsoluteBounds().GetCenter());

				var run = (Run)((Hyperlink)tb1.Inlines.Single()).Inlines.Single();
				Assert.AreEqual(expectedHoveredColor, ((SolidColorBrush)run.Foreground).Color);

				mouse.MoveTo(tb2.GetAbsoluteBounds().GetCenter());
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(expectedUnhoveredColor, ((SolidColorBrush)run.Foreground).Color);
			}
		}
	}
#endif

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow(true, false, "#FF0078D7", "#99FFFFFF", "#66FFFFFF")]
	[DataRow(false, false, "#FF0078D7", "#99000000", "#66000000")]
	[DataRow(true, true, "#FFA6D8FF", "#FFA6D8FF", "#FF76B9ED")]
	[DataRow(false, true, "#FF004275", "#FF002642", "#FF005A9E")]
	public async Task TestPressedHyperlink(bool useDark, bool useFluent, string expectedUnhoveredColorCode, string expectedHoveredColorCode, string expectedPressedColorCode)
	{
		using var _ = new AccentColorOverride();
		var expectedUnhoveredColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedUnhoveredColorCode);
		var expectedHoveredColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedHoveredColorCode);
		var expectedPressedColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedPressedColorCode);

		using (useDark ? ThemeHelper.UseDarkTheme() : null)
		{
			using (useFluent ? Disposable.Empty : StyleHelper.UseUwpStyles())
			{
				var stackPanel = (StackPanel)XamlReader.Load("""
					<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
						<TextBlock>
							<Hyperlink>Hello</Hyperlink>
						</TextBlock>
						<TextBlock Text="Bye" />
					</StackPanel>
					""");

				WindowHelper.WindowContent = stackPanel;
				await WindowHelper.WaitForLoaded(stackPanel);
				await WindowHelper.WaitForIdle();

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();

				var tb1 = (TextBlock)stackPanel.Children[0];
				var tb2 = (TextBlock)stackPanel.Children[1];

				mouse.MoveTo(tb1.GetAbsoluteBounds().GetCenter());

				var run = (Run)((Hyperlink)tb1.Inlines.Single()).Inlines.Single();
				Assert.AreEqual(expectedHoveredColor, ((SolidColorBrush)run.Foreground).Color);

				mouse.Press();
				Assert.AreEqual(expectedPressedColor, ((SolidColorBrush)run.Foreground).Color);

				mouse.MoveTo(tb2.GetAbsoluteBounds().GetCenter());
				Assert.AreEqual(expectedPressedColor, ((SolidColorBrush)run.Foreground).Color);

				mouse.Release();
				Assert.AreEqual(expectedUnhoveredColor, ((SolidColorBrush)run.Foreground).Color);
			}
		}
	}
#endif

#if HAS_UNO
	[TestMethod]
	[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24677")]
	[DataRow("Single", "PointerOver=None Pressed=None Normal=Underline")]
	[DataRow("None", "PointerOver=None Pressed=None Normal=None")]
	public async Task When_PointerOver_And_Pressed_Then_Underline_Follows_HyperlinkUnderlineVisible(string underlineStyle, string expected)
	{
		var stackPanel = (StackPanel)XamlReader.Load($"""
			<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
				<TextBlock><Hyperlink UnderlineStyle="{underlineStyle}">Hello</Hyperlink></TextBlock>
				<TextBlock Text="Bye" />
			</StackPanel>
			""");

		WindowHelper.WindowContent = stackPanel;
		await WindowHelper.WaitForLoaded(stackPanel);
		await WindowHelper.WaitForIdle();

		var tb1 = (TextBlock)stackPanel.Children[0];
		var tb2 = (TextBlock)stackPanel.Children[1];
		var hyperlink = (Hyperlink)tb1.Inlines.Single();

		// The Fluent resources hide the underline outside the normal state.
		Assert.IsFalse((bool)Application.Current.Resources["HyperlinkUnderlineVisible"]);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		mouse.MoveTo(tb1.GetAbsoluteBounds().GetCenter());
		await WindowHelper.WaitForIdle();
		var pointerOver = hyperlink.TextDecorations;

		mouse.Press();
		await WindowHelper.WaitForIdle();
		var pressed = hyperlink.TextDecorations;

		mouse.Release();
		mouse.MoveTo(tb2.GetAbsoluteBounds().GetCenter());
		await WindowHelper.WaitForIdle();
		var normal = hyperlink.TextDecorations;

		Assert.AreEqual(expected, $"PointerOver={pointerOver} Pressed={pressed} Normal={normal}");
	}
#endif

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(true, false, "#FF0078D7")]
	[DataRow(false, false, "#FF0078D7")]
	[DataRow(true, true, "#FFA6D8FF")]
	[DataRow(false, true, "#FF004275")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task TestNotInheritedFromTextBlock(bool useDark, bool useFluent, string expectedColorCode)
	{
		using var _ = new AccentColorOverride();
		var expectedColor = (Color)XamlBindingHelper.ConvertValue(typeof(Color), expectedColorCode);
		using (useDark ? ThemeHelper.UseDarkTheme() : null)
		{
			using (useFluent ? Disposable.Empty : StyleHelper.UseUwpStyles())
			{
				var tb = (TextBlock)XamlReader.Load("""
					<TextBlock TextDecorations='Strikethrough' Foreground='Red' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
						<Hyperlink>Not red</Hyperlink><Run>Red</Run>
					</TextBlock>
					""");
				WindowHelper.WindowContent = tb;
				await WindowHelper.WaitForLoaded(tb);

				Assert.HasCount(2, tb.Inlines);
				var hyperlink = (Hyperlink)tb.Inlines[0];
				var hyperlinkRun = (Run)hyperlink.Inlines.Single();
				var redRun = (Run)tb.Inlines[1];

				Assert.AreEqual(Colors.Red, ((SolidColorBrush)redRun.Foreground).Color);
				Assert.AreEqual(TextDecorations.Strikethrough, redRun.TextDecorations);

				Assert.AreEqual(expectedColor, ((SolidColorBrush)hyperlinkRun.Foreground).Color);
				Assert.AreEqual(TextDecorations.Underline, hyperlinkRun.TextDecorations);
			}
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task TestRespectHyperlinkForeground()
	{
		const string HyperlinkForeground = nameof(HyperlinkForeground);

		var appLevelResources = new ResourceDictionary();
		appLevelResources[HyperlinkForeground] = new SolidColorBrush(Colors.Orange);
		using (StyleHelper.UseAppLevelResources(appLevelResources))
		{
			var tb = (TextBlock)XamlReader.Load("""
						<TextBlock TextDecorations='Strikethrough' Foreground='Red' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
							<Hyperlink>Not red</Hyperlink><Run>Red</Run>
						</TextBlock>
						""");
			WindowHelper.WindowContent = tb;
			await WindowHelper.WaitForLoaded(tb);

			Assert.HasCount(2, tb.Inlines);
			var hyperlink = (Hyperlink)tb.Inlines[0];
			var hyperlinkRun = (Run)hyperlink.Inlines.Single();
			var redRun = (Run)tb.Inlines[1];

			Assert.AreEqual(Colors.Red, ((SolidColorBrush)redRun.Foreground).Color);
			Assert.AreEqual(TextDecorations.Strikethrough, redRun.TextDecorations);

			Assert.AreEqual(Colors.Orange, ((SolidColorBrush)hyperlinkRun.Foreground).Color);
			Assert.AreEqual(TextDecorations.Underline, hyperlinkRun.TextDecorations);

		}
	}

#if HAS_UNO
	/// <summary>
	/// Installs the default accent palette for deterministic test results (like WinUI's test accent override,
	/// which returns fixed shades), restoring the previous override on dispose.
	/// </summary>
	internal struct AccentColorOverride : IDisposable
	{
		private readonly Color? _previous;

		public AccentColorOverride()
		{
			_previous = FeatureConfiguration.AccentColor.OverrideAccentColor;
			Uno.Helpers.Theming.AccentColorHelper.SetOverridePalette(Uno.Helpers.Theming.AccentColorPalette.Default);
		}

		public void Dispose()
		{
			FeatureConfiguration.AccentColor.OverrideAccentColor = _previous;
		}
	}
#else
	internal struct AccentColorOverride : IDisposable
	{
		public void Dispose() { }
	}
#endif
}
