using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml.Controls;
using Microsoft.UI;
using Windows.UI;
using Microsoft.UI.Xaml.Markup;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ThemeResource
	{
		[TestMethod]
#if WINAPPSDK
		[Ignore("Fails on UWP with 'The parameter is incorrect.'")]
#endif
		public async Task When_ThemeResource_Binding_In_Template()
		{
			using (StyleHelper.UseAppLevelResources(new App_Level_Resources()))
			{
				var userControl = new When_ThemeResource_Binding_In_Template_UserControl();

				WindowHelper.WindowContent = userControl;
				await WindowHelper.WaitForLoaded(userControl);

				Assert.AreEqual(Colors.Red, GetInnerBackgroundColor(userControl.Inner_ThemeResource_Control_No_Override));
				Assert.AreEqual(Colors.Blue, GetInnerBackgroundColor(userControl.Inner_ThemeResource_Control_With_Override));

				Color GetInnerBackgroundColor(Inner_ThemeResource_Control control)
				{
					var brush = control.ThemeBoundBorder?.Background as SolidColorBrush;
					Assert.IsNotNull(brush);
					return brush.Color;
				}
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Parent_Resource_Override_On_Loaded()
		{
			using var _ = ThemeHelper.UseApplicationLightTheme();
			using (StyleHelper.UseAppLevelResources(new App_Level_Resources()))
			{
				var userControl = new When_Parent_Resource_Override_On_Loaded();

				WindowHelper.WindowContent = userControl;
				await WindowHelper.WaitForLoaded(userControl);

				Assert.AreEqual(Colors.Yellow, (userControl.innerBorder.Background as SolidColorBrush).Color);
			}
		}

#if HAS_UNO // On UWP/WinUI, the Samples app is always in Fluent theme
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_DefaultForeground_Non_Fluent()
		{
			using var _ = StyleHelper.UseUwpStyles();
			await When_DefaultForeground(Colors.Black, Colors.White);
		}
#endif

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_DefaultForeground_Fluent()
		{
			await When_DefaultForeground(Color.FromArgb(228, 0, 0, 0), Colors.White);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_AppLevel_Resource_CheckBox_Override()
		{
			// Use fluent styles to rely on known Theme Resources
			var SUT = new When_AppLevel_Resource_CheckBox_Override();

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var normalRectangle = SUT.cb01.FindName("NormalRectangle") as Rectangle;

			Assert.IsNotNull(normalRectangle);

			// Validation for early ThemeResource resolution in Storyboard timeline
			Assert.AreEqual(Colors.Yellow, normalRectangle.Fill.GetValue(SolidColorBrush.ColorProperty));

			SUT.cb01.IsChecked = true;

			// Validation for late (OnLoaded) ThemeResource resolution in Storyboard timeline
			Assert.AreEqual(Colors.Red, normalRectangle.Fill.GetValue(SolidColorBrush.ColorProperty));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_AppLevel_Resource_SplitButton_Override()
		{
			// Use fluent styles to rely on known Theme Resources
			var SUT = new When_AppLevel_Resource_SplitButton_Override();

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var contentPresenter = SUT.sb01.FindName("ContentPresenter") as ContentPresenter;

			Assert.IsNotNull(contentPresenter);

			var color = contentPresenter.Foreground.GetValue(SolidColorBrush.ColorProperty);

			SUT.sb01.IsEnabled = false;

			// Validation for late (OnLoaded) ThemeResource resolution in Setter value
			Assert.AreEqual(Colors.Yellow, contentPresenter.Foreground.GetValue(SolidColorBrush.ColorProperty));
			Assert.AreNotEqual(color, contentPresenter.Foreground.GetValue(SolidColorBrush.ColorProperty));
		}

		[TestMethod]
		public async Task When_ThemeResource_Style_Switch()
		{
			var SUT = new When_ThemeResource_Style_Switch_Page();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var color = ((SolidColorBrush)SUT.TestButton.Background).Color;

			Assert.AreEqual(Colors.Blue, color);

			SUT.TestButton.Style = (Style)SUT.Resources["SecondButtonStyle"];

			await WindowHelper.WaitForIdle();

			color = ((SolidColorBrush)SUT.TestButton.Background).Color;

			Assert.AreEqual(Colors.Red, color);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[RequiresFullWindow]
		public async Task When_Theme_Changed()
		{
			using var _ = ThemeHelper.UseApplicationLightTheme();
			var control = new ThemeResource_Theme_Changing_Override();
			WindowHelper.WindowContent = control;

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(Colors.Red, (control.button01.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Red, (control.button02.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Red, (control.button03.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Red, (control.button04.Background as SolidColorBrush)?.Color);

			Assert.AreEqual(Colors.Green, (control.button01_override.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Green, (control.button02_override.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Green, (control.button03_override.Background as SolidColorBrush)?.Color);
			Assert.AreEqual(Colors.Green, (control.button04_override.Background as SolidColorBrush)?.Color);

			using (ThemeHelper.UseDarkTheme())
			{
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Colors.DarkRed, (control.button01.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkRed, (control.button02.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkRed, (control.button03.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkRed, (control.button04.Background as SolidColorBrush)?.Color);

				Assert.AreEqual(Colors.DarkGreen, (control.button01_override.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkGreen, (control.button02_override.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkGreen, (control.button03_override.Background as SolidColorBrush)?.Color);
				Assert.AreEqual(Colors.DarkGreen, (control.button04_override.Background as SolidColorBrush)?.Color);
			}
		}

		[TestMethod]
		public async Task When_Refresh_On_Loading()
		{
			var userControl = new ThemeResource_Refresh_On_Loading();
			WindowHelper.WindowContent = userControl;
			await WindowHelper.WaitForLoaded(userControl);

			var expected = new Thickness(40);

			var loaded = false;
			var datePicker = new DatePicker();
			datePicker.Loaded += (s, e) => loaded = true;
			userControl.SetContent(datePicker);

			await WindowHelper.WaitFor(() => loaded);

			var datePart = (TextBlock)datePicker.FindVisualChildByName("DayTextBlock");

			Assert.AreEqual(expected, datePart.Padding);
		}

#if HAS_UNO
		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ActualThemeChanged_Throws()
		{
			using var _ = ThemeHelper.UseApplicationLightTheme();
			using (StyleHelper.UseAppLevelResources(new App_Level_Resources()))
			{
				var border = (Border)XamlReader.Load(
				"""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" BorderBrush="{ThemeResource LoadedTestPrimaryBrush}" Width="100" Height="100" />
				""");
				var parent = new ContentControl() { Content = border };
				parent.ActualThemeChanged += (sender, args) => throw new Exception();

				await UITestHelper.Load(parent);

				Assert.AreEqual(Colors.MediumPurple, ((SolidColorBrush)border.BorderBrush).Color);

				using (ThemeHelper.UseDarkTheme())
				{
					await UITestHelper.WaitForIdle();
					Assert.AreEqual(Colors.MediumOrchid, ((SolidColorBrush)border.BorderBrush).Color);
				}

				await UITestHelper.WaitForIdle();
				Assert.AreEqual(Colors.MediumPurple, ((SolidColorBrush)border.BorderBrush).Color);
			}
		}

		// WinUI can't switch the application theme at runtime (ThemeHelper reports it inconclusive there), so the parity
		// check is the element theme variant below.
		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25716")]
		[DataRow(false, 0, ThemedTextElement.Run, DisplayName = "TextBlock, Run")]
		[DataRow(false, 1, ThemedTextElement.Run, DisplayName = "TextBlock, Run in a Span")]
		[DataRow(false, 2, ThemedTextElement.Run, DisplayName = "TextBlock, Run in nested Spans")]
		[DataRow(false, 0, ThemedTextElement.Hyperlink, DisplayName = "TextBlock, default Hyperlink color")]
		[DataRow(false, 1, ThemedTextElement.Hyperlink, DisplayName = "TextBlock, default Hyperlink color in a Span")]
		[DataRow(true, 1, ThemedTextElement.Run, DisplayName = "RichTextBlock, Run in a Span")]
		[DataRow(true, 0, ThemedTextElement.Hyperlink, DisplayName = "RichTextBlock, default Hyperlink color")]
		[DataRow(true, 0, ThemedTextElement.Paragraph, DisplayName = "RichTextBlock, Paragraph")]
		public Task When_Inline_Theme_Dependent_Foreground_And_Application_Theme_Toggled(bool useRichTextBlock, int spanDepth, ThemedTextElement themedElement)
			=> VerifyInlineForegroundAcrossThemeSwitches(useRichTextBlock, spanDepth, themedElement, HyperlinkState.Normal, switchElementTheme: false);

		// The link brush of a hovered or pressed Hyperlink is resolved in the new theme too (CHyperlink::NotifyThemeChangedCore
		// calls UpdateForegroundColor(theme, m_state)). The states are set directly, as WinUI has no API to set them.
		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25716")]
		[DataRow(HyperlinkState.PointerOver, false)]
		[DataRow(HyperlinkState.Pressed, false)]
		[DataRow(HyperlinkState.PointerOver, true)]
		[DataRow(HyperlinkState.Pressed, true)]
		public Task When_Hyperlink_In_State_And_Theme_Toggled(HyperlinkState hyperlinkState, bool switchElementTheme)
			=> VerifyInlineForegroundAcrossThemeSwitches(useRichTextBlock: false, spanDepth: 0, ThemedTextElement.Hyperlink, hyperlinkState, switchElementTheme);
#endif

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25716")]
		[DataRow(false, 0, ThemedTextElement.Run, DisplayName = "TextBlock, Run")]
		[DataRow(false, 1, ThemedTextElement.Run, DisplayName = "TextBlock, Run in a Span")]
		[DataRow(false, 2, ThemedTextElement.Run, DisplayName = "TextBlock, Run in nested Spans")]
		[DataRow(false, 0, ThemedTextElement.Hyperlink, DisplayName = "TextBlock, default Hyperlink color")]
		[DataRow(false, 1, ThemedTextElement.Hyperlink, DisplayName = "TextBlock, default Hyperlink color in a Span")]
		[DataRow(true, 1, ThemedTextElement.Run, DisplayName = "RichTextBlock, Run in a Span")]
		[DataRow(true, 0, ThemedTextElement.Hyperlink, DisplayName = "RichTextBlock, default Hyperlink color")]
		[DataRow(true, 0, ThemedTextElement.Paragraph, DisplayName = "RichTextBlock, Paragraph")]
		public Task When_Inline_Theme_Dependent_Foreground_And_Element_Theme_Toggled(bool useRichTextBlock, int spanDepth, ThemedTextElement themedElement)
			=> VerifyInlineForegroundAcrossThemeSwitches(useRichTextBlock, spanDepth, themedElement, HyperlinkState.Normal, switchElementTheme: true);

		private static async Task VerifyInlineForegroundAcrossThemeSwitches(
			bool useRichTextBlock,
			int spanDepth,
			ThemedTextElement themedElement,
			HyperlinkState hyperlinkState,
			bool switchElementTheme)
		{
			const string Xmlns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
			const string ThemedForeground = "Foreground=\"{ThemeResource RunThemeTestBrush}\"";

			var (linkKey, lightColor, darkColor) = hyperlinkState switch
			{
				HyperlinkState.PointerOver => ("HyperlinkForegroundPointerOver", Color.FromArgb(0xFF, 0x00, 0x00, 0x80), Color.FromArgb(0xFF, 0xFF, 0xA5, 0x00)),
				HyperlinkState.Pressed => ("HyperlinkForegroundPressed", Color.FromArgb(0xFF, 0x80, 0x00, 0x00), Color.FromArgb(0xFF, 0x00, 0xFF, 0xFF)),
				_ => ("HyperlinkForeground", Color.FromArgb(0xFF, 0x00, 0x80, 0x00), Color.FromArgb(0xFF, 0xFF, 0xFF, 0x00)),
			};

			// Overrides the link color of the state being checked, so the Hyperlink rows can check it.
			var appResources = new ResourceDictionary();
			appResources.ThemeDictionaries["Light"] = new ResourceDictionary
			{
				["RunThemeTestBrush"] = new SolidColorBrush(lightColor),
				[linkKey] = new SolidColorBrush(lightColor),
			};
			appResources.ThemeDictionaries["Dark"] = new ResourceDictionary
			{
				["RunThemeTestBrush"] = new SolidColorBrush(darkColor),
				[linkKey] = new SolidColorBrush(darkColor),
			};
			Application.Current.Resources.MergedDictionaries.Add(appResources);

			try
			{
				using var lightApp = switchElementTheme ? null : ThemeHelper.UseApplicationLightTheme();

				var themedInline = themedElement switch
				{
					ThemedTextElement.Run => $"""<Run Text="themed" {ThemedForeground} />""",
					ThemedTextElement.Hyperlink => """<Hyperlink><Run Text="themed" /></Hyperlink>""",
					ThemedTextElement.Paragraph => """<Run Text="themed" />""",
					_ => throw new ArgumentOutOfRangeException(nameof(themedElement)),
				};

				for (var i = 0; i < spanDepth; i++)
				{
					themedInline = $"<Span>{themedInline}</Span>";
				}

				var paragraphForeground = themedElement == ThemedTextElement.Paragraph ? $" {ThemedForeground}" : "";
				var inlines = $"""<Run Text="Plain " />{themedInline}""";
				var element = (FrameworkElement)XamlReader.Load(useRichTextBlock
					? $"""<RichTextBlock xmlns="{Xmlns}"><Paragraph{paragraphForeground}>{inlines}</Paragraph></RichTextBlock>"""
					: $"""<TextBlock xmlns="{Xmlns}">{inlines}</TextBlock>""");

				var topInlines = element is RichTextBlock richTextBlock ? ((Paragraph)richTextBlock.Blocks[0]).Inlines : ((TextBlock)element).Inlines;
				var inline = topInlines[1];
				while (inline is Span span and not Hyperlink)
				{
					inline = span.Inlines[0];
				}

				var hyperlink = inline as Hyperlink;
				var run = (Run)(hyperlink?.Inlines[0] ?? inline);

				// The element theme is switched on this host; the application theme reaches through it.
				var host = new Border { Child = element, RequestedTheme = switchElementTheme ? ElementTheme.Light : ElementTheme.Default };

				using var _ = UITestHelper.ResetWindowContent();
				await UITestHelper.Load(host);

				if (hyperlinkState != HyperlinkState.Normal)
				{
#if HAS_UNO
					var pointer = new Microsoft.UI.Xaml.Input.Pointer(1, Microsoft.UI.Input.PointerDeviceType.Mouse, isInContact: hyperlinkState == HyperlinkState.Pressed, isInRange: true);
					hyperlink.SetPointerOver(pointer);
					if (hyperlinkState == HyperlinkState.Pressed)
					{
						hyperlink.SetPointerPressed(pointer);
					}
#else
					Assert.Inconclusive("WinUI has no API to set the state of a Hyperlink.");
#endif
				}

				Assert.AreEqual(lightColor, ((SolidColorBrush)run.Foreground).Color, "initial Light");

				// Each switch must apply the new theme's brush, not the one of the theme that is being left.
				for (var i = 1; i <= 2; i++)
				{
					using (switchElementTheme ? UseElementTheme(host, ElementTheme.Dark) : ThemeHelper.UseApplicationDarkTheme())
					{
						await WindowHelper.WaitForIdle();
						Assert.AreEqual(darkColor, ((SolidColorBrush)run.Foreground).Color, $"Dark ({i})");
					}

					await WindowHelper.WaitForIdle();
					Assert.AreEqual(lightColor, ((SolidColorBrush)run.Foreground).Color, $"back to Light ({i})");
				}
			}
			finally
			{
				Application.Current.Resources.MergedDictionaries.Remove(appResources);
			}

			static IDisposable UseElementTheme(FrameworkElement element, ElementTheme theme)
			{
				var previous = element.RequestedTheme;
				element.RequestedTheme = theme;
				return Uno.Disposables.Disposable.Create(() => element.RequestedTheme = previous);
			}
		}

		// The element whose theme-dependent foreground the Run shows: its own, its Hyperlink's link color, or its Paragraph's.
		public enum ThemedTextElement
		{
			Run,
			Hyperlink,
			Paragraph,
		}

		public enum HyperlinkState
		{
			Normal,
			PointerOver,
			Pressed,
		}

		private async Task When_DefaultForeground(Color lightThemeColor, Color darkThemeColor)
		{
#if HAS_UNO
			using var _ = ThemeHelper.UseApplicationLightTheme();
#endif
			var run = new Run()
			{
				Text = "Hello"
			};

			var textBlock = new TextBlock()
			{
				Inlines = {
					run,
				}
			};

			var button = new Button() { Content = "Test" };
			var bitmapIcon = new BitmapIcon() { UriSource = new Uri("ms-appx:///Assets/Icons/search.png") };
			var contentPresenter = new ContentPresenter() { Content = "Hi" };
			var stackPanel = new StackPanel()
			{
				Children =
				{
					textBlock,
					button,
					bitmapIcon,
					contentPresenter,
				}
			};

			WindowHelper.WindowContent = stackPanel;
			await WindowHelper.WaitForLoaded(stackPanel);

#if !HAS_UNO
			// Due to a bug in WinUI, RequestedTheme needs to be set explicitly here to force the correct
			// foreground color - https://github.com/microsoft/microsoft-ui-xaml/issues/8392.
			stackPanel.RequestedTheme = ElementTheme.Light;
#endif
			// Light theme
			var runForegroundBrush = (SolidColorBrush)run.Foreground;
			var textBlockForegroundBrush = (SolidColorBrush)textBlock.Foreground;
			var buttonForegroundBrush = (SolidColorBrush)button.Foreground;
			var bitmapIconForegroundBrush = (SolidColorBrush)bitmapIcon.Foreground;
			var contentPresenterForegroundBrush = (SolidColorBrush)contentPresenter.Foreground;
			Assert.AreEqual(lightThemeColor, runForegroundBrush.Color);
			Assert.AreEqual(lightThemeColor, textBlockForegroundBrush.Color);
			Assert.AreEqual(lightThemeColor, buttonForegroundBrush.Color);
			Assert.AreEqual(lightThemeColor, bitmapIconForegroundBrush.Color);
			Assert.AreEqual(lightThemeColor, contentPresenterForegroundBrush.Color);

			using (ThemeHelper.UseDarkTheme())
			{
#if !HAS_UNO
				// Due to a bug in WinUI, RequestedTheme needs to be set explicitly here to force the correct
				// foreground color - https://github.com/microsoft/microsoft-ui-xaml/issues/8392.
				stackPanel.RequestedTheme = ElementTheme.Dark;
#endif
				runForegroundBrush = (SolidColorBrush)run.Foreground;
				textBlockForegroundBrush = (SolidColorBrush)textBlock.Foreground;
				buttonForegroundBrush = (SolidColorBrush)button.Foreground;
				bitmapIconForegroundBrush = (SolidColorBrush)bitmapIcon.Foreground;
				contentPresenterForegroundBrush = (SolidColorBrush)contentPresenter.Foreground;
				Assert.AreEqual(darkThemeColor, runForegroundBrush.Color);
				Assert.AreEqual(darkThemeColor, textBlockForegroundBrush.Color);
				Assert.AreEqual(darkThemeColor, buttonForegroundBrush.Color);
				Assert.AreEqual(darkThemeColor, bitmapIconForegroundBrush.Color);
				Assert.AreEqual(darkThemeColor, contentPresenterForegroundBrush.Color);
			}
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_HotReload_Updates_ThemeResource_Bindings_Without_HotReload_Flag()
		{
			// This test simulates the scenario where a library (e.g., Uno.Toolkit.Material)
			// is compiled without Hot Reload support, so its resource bindings only have
			// the ThemeResource flag, not the HotReload flag.
			// When a standalone ResourceDictionary is hot-reloaded with updated brush values,
			// these library bindings should also be re-evaluated.

			var initialBrush = new SolidColorBrush(Colors.Red);
			var updatedBrush = new SolidColorBrush(Colors.Blue);

			// Set up an app-level resource
			var overrideDict = new ResourceDictionary();
			overrideDict["TestHRBrush"] = initialBrush;

			using var cleanup = StyleHelper.UseAppLevelResources(overrideDict);

			var border = new Border { Width = 50, Height = 50 };

			// Manually set a resource binding with ONLY ThemeResource flag (no HotReload)
			// This simulates a library-compiled {ThemeResource TestHRBrush} binding
			var resourceKey = new SpecializedResourceDictionary.ResourceKey("TestHRBrush");
			(border as DependencyObject).SetResourceBinding(
				Border.BackgroundProperty,
				resourceKey,
				ResourceUpdateReason.ThemeResource, // Only ThemeResource, no HotReload - simulates library
				context: null,
				precedence: null,
				setterBindingPath: null);

			WindowHelper.WindowContent = border;
			await WindowHelper.WaitForLoaded(border);

			// Verify initial value
			Assert.AreEqual(Colors.Red, (border.Background as SolidColorBrush)?.Color,
				"Initial brush should be Red");

			// Simulate a hot-reload update: change the resource value
			overrideDict["TestHRBrush"] = updatedBrush;

			// Trigger hot reload resource binding update
			Application.Current.UpdateResourceBindingsForHotReload();

			// The binding should now reflect the updated value
			Assert.AreEqual(Colors.Blue, (border.Background as SolidColorBrush)?.Color,
				"After hot reload, brush should be updated to Blue even for ThemeResource-only bindings");
		}
#endif

#if HAS_UNO
		// Regression: a subtree pinned to an explicit RequestedTheme that differs from the
		// application/OS theme must resolve {ThemeResource} values against the subtree's
		// theme, not against Themes.Active. The {ThemeResource} is resolved at load against the
		// owner's effective theme (Mechanism 1) from the pinned providing dictionary, so the
		// Inner Border (which inherits Light from its pinned ancestor) selects the Light value
		// even though Themes.Active is Dark (the app theme).
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Light_Pinned_Subtree_Inside_Dark_App_Resolves_Light_ThemeResource()
		{
			using var _ = ThemeHelper.UseApplicationDarkTheme();

			var resources = new ResourceDictionary();
			resources.ThemeDictionaries["Light"] = new ResourceDictionary
			{
				["OwnerThemePushTestBrush"] = new SolidColorBrush(Colors.LightYellow),
			};
			resources.ThemeDictionaries["Dark"] = new ResourceDictionary
			{
				["OwnerThemePushTestBrush"] = new SolidColorBrush(Colors.DarkSlateBlue),
			};
			Application.Current.Resources.MergedDictionaries.Add(resources);

			try
			{
				var lightPinnedRoot = (Border)XamlReader.Load(
					"""
					<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
							xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
							RequestedTheme="Light"
							Width="150" Height="150">
						<Border x:Name="Inner" Background="{ThemeResource OwnerThemePushTestBrush}" />
					</Border>
					""");

				WindowHelper.WindowContent = lightPinnedRoot;
				await WindowHelper.WaitForLoaded(lightPinnedRoot);

				var inner = (Border)lightPinnedRoot.FindName("Inner");
				var brush = inner.Background as SolidColorBrush;
				Assert.IsNotNull(brush, "Background brush should be resolved");
				Assert.AreEqual(
					Colors.LightYellow,
					brush.Color,
					"Inner Border inherits Light from the pinned ancestor; the {ThemeResource} must " +
					"resolve from the Light sub-dictionary, not from Themes.Active (Dark).");
			}
			finally
			{
				Application.Current.Resources.MergedDictionaries.Remove(resources);
			}
		}
#endif

#if HAS_UNO
		// Regression for the reflection-free owner-theme walk: a non-UIElement DependencyObject
		// (a Microsoft.Xaml.Behaviors-style behaviour) whose {ThemeResource}-bound property is
		// resolved OUTSIDE any theme walk must pick up its host element's inherited theme, reached
		// purely through DependencyObject.Parent. The behaviour is attached the same way
		// Interaction.Behaviors does it — via a DependencyObjectCollection whose parent is the host —
		// so ThemeResourceReference.GetThemeResolutionParent follows Store.Parent up to the
		// Light-pinned Border without reflecting for an "AssociatedObject" property.
		//
		// Before the reflection was removed, ResolveInheritedBaseTheme could only hop to a property
		// literally named "AssociatedObject"; a behaviour without one (like this fake) dead-ended,
		// no Light theme was pushed, and the lookup resolved against Themes.Active (Dark).
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_NonFE_Behaviour_Inside_Light_Pinned_Subtree_Resolves_Light_ThemeResource()
		{
			using var _ = ThemeHelper.UseApplicationDarkTheme();

			var lightPinnedRoot = new Border
			{
				RequestedTheme = ElementTheme.Light,
				Width = 150,
				Height = 150,
			};

			var borderResources = new ResourceDictionary();
			borderResources.ThemeDictionaries["Light"] = new ResourceDictionary
			{
				["OwnerThemePushTestBrush"] = new SolidColorBrush(Colors.LightYellow),
			};
			borderResources.ThemeDictionaries["Dark"] = new ResourceDictionary
			{
				["OwnerThemePushTestBrush"] = new SolidColorBrush(Colors.DarkSlateBlue),
			};
			lightPinnedRoot.Resources = borderResources;

			WindowHelper.WindowContent = lightPinnedRoot;
			await WindowHelper.WaitForLoaded(lightPinnedRoot);

			// Attach the behaviour the way Interaction.Behaviors does: a DependencyObjectCollection
			// whose parent is the host element. Adding the behaviour wires its Store.Parent to the
			// host (DependencyObjectCollection.OnAdded -> SetParent(collection.GetParent() ?? collection)).
			var behavior = new FakeThemeBehavior();
			var behaviorCollection = new DependencyObjectCollection(lightPinnedRoot);
			behaviorCollection.Add(behavior);

			Assert.AreSame(
				lightPinnedRoot,
				behavior.GetParent(),
				"Behaviour's Store.Parent should be wired to the host element, like Interaction.Behaviors.");

			// Register a {ThemeResource}-style binding on the behaviour's property (mirrors how a
			// library-compiled {ThemeResource} binding is set up) and resolve it out of any theme walk.
			var resourceKey = new SpecializedResourceDictionary.ResourceKey("OwnerThemePushTestBrush");
			var store = ((DependencyObject)behavior);
			store.SetResourceBinding(
				FakeThemeBehavior.TestBrushProperty,
				resourceKey,
				ResourceUpdateReason.ThemeResource,
				context: null,
				precedence: null,
				setterBindingPath: null);

			store.UpdateResourceBindings(
				ResourceUpdateReason.ThemeResource,
				resourceContextProvider: lightPinnedRoot);

			var brush = behavior.TestBrush as SolidColorBrush;
			Assert.IsNotNull(brush, "Behaviour's TestBrush should be resolved");
			Assert.AreEqual(
				Colors.LightYellow,
				brush.Color,
				"The behaviour inherits Light from its host element via Store.Parent; the {ThemeResource} " +
				"must resolve from the Light sub-dictionary, not from Themes.Active (Dark).");
		}
#endif
		// === Resolution-scope (popup) regression guards — see specs/theming-winui-resolution-scope ===

		// R1: an inline <Popup> declared under a RequestedTheme="Light" boundary, opened so its content is
		// hosted in the PopupRoot, must resolve a {ThemeResource} declared in the boundary's local
		// ThemeDictionaries against the content's inherited Light theme — not the application/OS (Dark) theme.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Inline_Popup_Opened_Resolves_DeclarationSite_ThemeResource()
		{
#if HAS_UNO
			using var darkApp = ThemeHelper.UseApplicationDarkTheme();
			await WindowHelper.WaitForIdle();
#endif
			var root = (Border)XamlReader.Load(
				"""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
						xmlns:primitives="using:Microsoft.UI.Xaml.Controls.Primitives"
						RequestedTheme="Light">
					<Border.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light">
									<SolidColorBrush x:Key="InlinePopupBrush" Color="Green" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Dark">
									<SolidColorBrush x:Key="InlinePopupBrush" Color="Red" />
								</ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</Border.Resources>
					<primitives:Popup x:Name="popup">
						<Border x:Name="popupContent"
								Width="50"
								Height="50"
								Background="{ThemeResource InlinePopupBrush}" />
					</primitives:Popup>
				</Border>
				""");

			WindowHelper.WindowContent = root;
			await WindowHelper.WaitForLoaded(root);

			var popup = (Microsoft.UI.Xaml.Controls.Primitives.Popup)root.FindName("popup");
			var popupContent = (Border)root.FindName("popupContent");

			try
			{
				popup.IsOpen = true;
				await WindowHelper.WaitForLoaded(popupContent);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(ElementTheme.Light, popupContent.ActualTheme,
					"Inline popup content should inherit Light from its declaration site.");

				var brush = popupContent.Background as SolidColorBrush;
				Assert.IsNotNull(brush, "Popup content background should be a SolidColorBrush.");
				Assert.AreEqual(Colors.Green, brush.Color,
					$"Inline popup content has ActualTheme=Light, so its {{ThemeResource}} must resolve to the " +
					$"Light value (Green), but it is {brush.Color}.");
			}
			finally
			{
				popup.IsOpen = false;
			}
		}

		// R1: re-resolving open popup content after the placement target's theme toggles at runtime must follow
		// the new theme (the pinned providing dictionary re-selects the new sub-dictionary on RefreshValue).
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Flyout_Target_Theme_Toggled_While_Open_Updates_ThemeResource()
		{
#if HAS_UNO
			using var darkApp = ThemeHelper.UseApplicationDarkTheme();
			await WindowHelper.WaitForIdle();
#endif
			var host = (Border)XamlReader.Load(
				"""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
						RequestedTheme="Light">
					<Border.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light">
									<SolidColorBrush x:Key="ToggleBrush" Color="Green" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Dark">
									<SolidColorBrush x:Key="ToggleBrush" Color="Red" />
								</ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</Border.Resources>
					<Button x:Name="btn" Content="Open">
						<Button.Flyout>
							<Flyout>
								<Border x:Name="flyoutContent"
										Width="50"
										Height="50"
										Background="{ThemeResource ToggleBrush}" />
							</Flyout>
						</Button.Flyout>
					</Button>
				</Border>
				""");

			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);

			var button = (Button)host.FindName("btn");
			var flyout = (Flyout)button.Flyout;

			try
			{
				flyout.ShowAt(button);
				await WindowHelper.WaitForIdle();
				var flyoutContent = (Border)flyout.Content;
				await WindowHelper.WaitForLoaded(flyoutContent);

				Assert.AreEqual(Colors.Green, (flyoutContent.Background as SolidColorBrush)?.Color,
					"Flyout content should first resolve the host's Light value (Green).");

				host.RequestedTheme = ElementTheme.Dark;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Colors.Red, (flyoutContent.Background as SolidColorBrush)?.Color,
					"After toggling the host (placement target) to Dark while open, the flyout content " +
					"{ThemeResource} must follow to the Dark value (Red).");
			}
			finally
			{
				flyout.Hide();
			}
		}

		private static readonly Color ThemeDictionaryLightAppColor = Color.FromArgb(0xFF, 0x00, 0x80, 0x00);
		private static readonly Color ThemeDictionaryDarkAppColor = Color.FromArgb(0xFF, 0xFF, 0xFF, 0x00);
		private static readonly Color ThemeDictionaryLightLocalColor = Color.FromArgb(0xFF, 0xFF, 0x00, 0x00);
		private static readonly Color ThemeDictionaryDarkLocalColor = Color.FromArgb(0xFF, 0x00, 0x00, 0xFF);

		private const string ThemeDictionaryBrushXaml = """
			<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Grid.Resources>
					<ResourceDictionary>
						<ResourceDictionary.ThemeDictionaries>
							<ResourceDictionary x:Key="Light">
								<Color x:Key="ThemeDictionaryLocalColor">#FFFF0000</Color>
								<SolidColorBrush x:Key="ThemeDictionaryAppColorBrush" Color="{ThemeResource ThemeDictionaryTestAppColor}" />
								<SolidColorBrush x:Key="ThemeDictionaryLocalColorBrush" Color="{ThemeResource ThemeDictionaryLocalColor}" />
							</ResourceDictionary>
							<ResourceDictionary x:Key="Dark">
								<Color x:Key="ThemeDictionaryLocalColor">#FF0000FF</Color>
								<SolidColorBrush x:Key="ThemeDictionaryAppColorBrush" Color="{ThemeResource ThemeDictionaryTestAppColor}" />
								<SolidColorBrush x:Key="ThemeDictionaryLocalColorBrush" Color="{ThemeResource ThemeDictionaryLocalColor}" />
							</ResourceDictionary>
						</ResourceDictionary.ThemeDictionaries>
					</ResourceDictionary>
				</Grid.Resources>
				<StackPanel>
					<TextBlock x:Name="AppColorText" Foreground="{ThemeResource ThemeDictionaryAppColorBrush}" Text="App" />
					<TextBlock x:Name="LocalColorText" Foreground="{ThemeResource ThemeDictionaryLocalColorBrush}" Text="Local" />
					<RichTextBlock x:Name="AppColorRichText" Foreground="{ThemeResource ThemeDictionaryAppColorBrush}">
						<Paragraph>App</Paragraph>
					</RichTextBlock>
					<Border x:Name="LocalColorBorder" Height="10" Background="{ThemeResource ThemeDictionaryLocalColorBrush}" />
				</StackPanel>
			</Grid>
			""";

		[TestMethod]
		[DataRow(false, DisplayName = "Compiled XAML")]
		[DataRow(true, DisplayName = "XamlReader")]
		public async Task When_ThemeDictionary_Brush_References_ThemeResource_And_Element_Theme_Toggled(bool useXamlReader)
		{
			var appResources = new ResourceDictionary();
			appResources.ThemeDictionaries["Light"] = new ResourceDictionary { ["ThemeDictionaryTestAppColor"] = ThemeDictionaryLightAppColor };
			appResources.ThemeDictionaries["Dark"] = new ResourceDictionary { ["ThemeDictionaryTestAppColor"] = ThemeDictionaryDarkAppColor };
			Application.Current.Resources.MergedDictionaries.Add(appResources);

			try
			{
				var content = useXamlReader
					? (FrameworkElement)XamlReader.Load(ThemeDictionaryBrushXaml)
					: new When_ThemeDictionary_Brush_References_ThemeResource();
				var host = new Border { RequestedTheme = ElementTheme.Light, Child = content };

				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(content);
				AssertColors("initial Light", ThemeDictionaryLightAppColor, ThemeDictionaryLightLocalColor);

				host.RequestedTheme = ElementTheme.Dark;
				await WindowHelper.WaitForIdle();
				AssertColors("Dark", ThemeDictionaryDarkAppColor, ThemeDictionaryDarkLocalColor);

				host.RequestedTheme = ElementTheme.Light;
				await WindowHelper.WaitForIdle();
				AssertColors("back to Light", ThemeDictionaryLightAppColor, ThemeDictionaryLightLocalColor);

				void AssertColors(string step, Color appColor, Color localColor)
				{
					Assert.AreEqual(appColor, GetColor(((TextBlock)content.FindName("AppColorText")).Foreground), $"{step}: TextBlock with app-level color");
					Assert.AreEqual(localColor, GetColor(((TextBlock)content.FindName("LocalColorText")).Foreground), $"{step}: TextBlock with same-dictionary color");
					Assert.AreEqual(appColor, GetColor(((RichTextBlock)content.FindName("AppColorRichText")).Foreground), $"{step}: RichTextBlock with app-level color");
					Assert.AreEqual(localColor, GetColor(((Border)content.FindName("LocalColorBorder")).Background), $"{step}: Border with same-dictionary color");
				}

				static Color GetColor(Brush brush) => ((SolidColorBrush)brush).Color;
			}
			finally
			{
				Application.Current.Resources.MergedDictionaries.Remove(appResources);
			}
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_Collection_Modified_While_Its_Items_Update_Theme_Resources()
		{
			var host = (ThemeWalkHost)XamlReader.Load(
				"""
				<local:ThemeWalkHost xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
									 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
									 xmlns:local="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml"
									 Width="100"
									 Height="100"
									 RequestedTheme="Light">
					<local:ThemeWalkHost.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light"><x:Double x:Key="ThemeWalkProbeValue">1</x:Double></ResourceDictionary>
								<ResourceDictionary x:Key="Dark"><x:Double x:Key="ThemeWalkProbeValue">2</x:Double></ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</local:ThemeWalkHost.Resources>
					<local:ThemeWalkHost.Items>
						<local:ThemeWalkProbe Mark="{ThemeResource ThemeWalkProbeValue}" />
						<local:ThemeWalkProbe Mark="{ThemeResource ThemeWalkProbeValue}" />
					</local:ThemeWalkHost.Items>
				</local:ThemeWalkHost>
				""");

			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			Assert.AreEqual(1d, ((ThemeWalkProbe)host.Items[0]).Mark);

			ThemeWalkProbe.Owner = host;
			try
			{
				// Each probe adds an item to the collection being walked when its value changes.
				host.RequestedTheme = ElementTheme.Dark;
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				ThemeWalkProbe.Owner = null;
			}

			Assert.AreEqual(2d, ((ThemeWalkProbe)host.Items[0]).Mark);
			Assert.AreEqual(2d, ((ThemeWalkProbe)host.Items[1]).Mark);
		}
#endif
	}

#if HAS_UNO
	public partial class ThemeWalkHost : Grid
	{
		public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
			nameof(Items),
			typeof(DependencyObjectCollection<FrameworkElement>),
			typeof(ThemeWalkHost),
			new PropertyMetadata(null));

		public ThemeWalkHost() => Items = new DependencyObjectCollection<FrameworkElement>();

		public DependencyObjectCollection<FrameworkElement> Items
		{
			get => (DependencyObjectCollection<FrameworkElement>)GetValue(ItemsProperty);
			set => SetValue(ItemsProperty, value);
		}
	}

	public partial class ThemeWalkProbe : Border
	{
		internal static ThemeWalkHost Owner;

		public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
			nameof(Mark),
			typeof(double),
			typeof(ThemeWalkProbe),
			new PropertyMetadata(0d, new PropertyChangedCallback((d, e) => Owner?.Items.Add(new Border()))));

		public double Mark
		{
			get => (double)GetValue(MarkProperty);
			set => SetValue(MarkProperty, value);
		}
	}

	// Minimal stand-in for a Microsoft.Xaml.Behaviors-style behaviour: a non-UIElement
	// DependencyObject carrying a {ThemeResource}-bindable property, with no "AssociatedObject"
	// property — theme resolution must reach its host purely through DependencyObject.Parent.
	public partial class FakeThemeBehavior : DependencyObject
	{
		public static readonly DependencyProperty TestBrushProperty = DependencyProperty.Register(
			nameof(TestBrush),
			typeof(Brush),
			typeof(FakeThemeBehavior),
			new PropertyMetadata(null));

		public Brush TestBrush
		{
			get => (Brush)GetValue(TestBrushProperty);
			set => SetValue(TestBrushProperty, value);
		}
	}
#endif
}
