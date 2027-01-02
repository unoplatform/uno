using System;
using System.Linq;
using System.Threading.Tasks;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI;
using Windows.UI;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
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
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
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
	public async Task When_Mouse_Pressed_On_Hyperlink_Then_Hyperlink_Focused()
	{
		var link = new Hyperlink();
		link.Inlines.Add(new Run { Text = "A fairly long hyperlink text" });
		var tb = new TextBlock { FontSize = 20 };
		tb.Inlines.Add(link);
		var root = new StackPanel { Padding = new Thickness(20) };
		root.Children.Add(new Button { Content = "Other" });
		root.Children.Add(tb);
		await UITestHelper.Load(root);

		var gotFocus = 0;
		link.GotFocus += (_, _) => gotFocus++;

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		var bounds = tb.GetAbsoluteBounds();
		mouse.MoveTo(new Point(bounds.X + 30, bounds.Y + bounds.Height / 2));
		mouse.Press();
		await WindowHelper.WaitForIdle();
		var focused = FocusManager.GetFocusedElement(WindowHelper.XamlRoot);
		mouse.Release();

		Assert.AreSame(link, focused);
		Assert.AreEqual(FocusState.Pointer, link.FocusState);
		Assert.AreEqual(1, gotFocus);
	}
#endif

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(true, false, "#FF0078D7")]
	[DataRow(false, false, "#FF0078D7")]
	[DataRow(true, true, "#FFA6D8FF")]
	[DataRow(false, true, "#FF004275")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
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

	private static (Hyperlink link, RichTextBlock rtb) CreateLink()
	{
		var link = new Hyperlink();
		link.Inlines.Add(new Run { Text = "link" });
		var paragraph = new Paragraph();
		paragraph.Inlines.Add(link);
		var rtb = new RichTextBlock();
		rtb.Blocks.Add(paragraph);
		return (link, rtb);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24720")]
	public async Task When_Host_Collapsed_Focus_Moves_Off_Hyperlink()
	{
		var (link, rtb) = CreateLink();
		var host = new Border { Child = rtb };
		var after = new Button { Content = "after" };
		await UITestHelper.Load(new StackPanel { Children = { host, after } });

		Assert.IsTrue(link.Focus(FocusState.Keyboard));
		await WindowHelper.WaitForIdle();
		Assert.AreSame(link, FocusManager.GetFocusedElement(WindowHelper.XamlRoot!));

		host.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();

		Assert.IsNotNull(FocusManager.GetFocusedElement(WindowHelper.XamlRoot!), "Focus should move to another element when the host is collapsed");
		Assert.AreNotSame(link, FocusManager.GetFocusedElement(WindowHelper.XamlRoot!));
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24720")]
	public async Task When_Host_Disabled_Focus_Moves_Off_Hyperlink()
	{
		var (link, rtb) = CreateLink();
		var host = new ContentControl { Content = rtb, IsTabStop = false };
		var after = new Button { Content = "after" };
		await UITestHelper.Load(new StackPanel { Children = { host, after } });

		Assert.IsTrue(link.Focus(FocusState.Keyboard));
		await WindowHelper.WaitForIdle();

		host.IsEnabled = false;
		await WindowHelper.WaitForIdle();

		Assert.AreSame(after, FocusManager.GetFocusedElement(WindowHelper.XamlRoot!));
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24720")]
	public async Task When_Host_FocusEngaged_With_Focused_Hyperlink()
	{
		var (link, rtb) = CreateLink();
		var host = new ContentControl { Content = rtb, IsFocusEngagementEnabled = true };
		await UITestHelper.Load(host);

		Assert.IsTrue(link.Focus(FocusState.Keyboard));
		await WindowHelper.WaitForIdle();

		host.IsFocusEngaged = true;
		Assert.IsTrue(host.IsFocusEngaged);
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
