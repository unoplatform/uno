using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using SamplesApp.UITests;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.MUX.Helpers;

#if HAS_UNO && !HAS_UNO_WINUI
using Microsoft.UI.Xaml.Controls.Primitives;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public class Given_TimePicker
	{
#if HAS_UNO
		[TestMethod]
		[RequiresFullWindow]
		[PlatformSensitive]
		public async Task When_TimePickerFlyout_Placed_Outside_Window()
		{
			var btn = new Button
			{
				HorizontalAlignment = HorizontalAlignment.Right,
				Content = "Open Flyout",
				Flyout = new TimePickerFlyout()
			};

			await UITestHelper.Load(btn);
			btn.ProgrammaticClick();

			try
			{
				TimePickerFlyoutPresenter presenter = null;
				await TestServices.WindowHelper.WaitFor(
					() => (presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).FirstOrDefault()?.Child as TimePickerFlyoutPresenter) is not null,
					message: "The TimePickerFlyout did not open, or was light dismissed right after opening.");
				await UITestHelper.WaitForIdle();

				Assert.IsTrue(presenter.GetAbsoluteBoundsRect().IntersectWith(TestServices.WindowHelper.XamlRoot.VisualTree.VisibleBounds).Equals(presenter.GetAbsoluteBoundsRect()));
			}
			finally
			{
				btn.Flyout.Hide();
			}
		}
#endif

		[TestMethod]
		public async Task When_MinuteIncrement_In_Range_Should_Be_Set_Properly()
		{
			var timePicker = new TimePicker();
			Assert.AreEqual(1, timePicker.MinuteIncrement);

			timePicker.MinuteIncrement = 59;
			Assert.AreEqual(59, timePicker.MinuteIncrement);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22207")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_12HourClock_Should_Display_12_Instead_Of_0()
		{
			var timePicker = new TimePicker();
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			timePicker.ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour;
			// Set time to midnight (0:00) or noon (12:00)
			timePicker.Time = new TimeSpan(0, 0, 0);
			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			await TestServices.WindowHelper.WaitForIdle();

			var hourTextBlockField = typeof(TimePicker).GetField("m_tpHourTextBlock",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			Assert.IsNotNull(hourTextBlockField, "m_tpHourTextBlock field should exist");

			var hourTextBlock = hourTextBlockField.GetValue(timePicker) as TextBlock;
			Assert.IsNotNull(hourTextBlock, "HourTextBlock should be created");

			Assert.AreEqual("12", hourTextBlock.Text, "Hour should display as 12 for midnight in 12-hour clock");

			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).FirstOrDefault();
			var timePickerFlyoutPresenter = popup?.Child as TimePickerFlyoutPresenter;
			Assert.IsNotNull(timePickerFlyoutPresenter);

			// Find the hour looping selector
			(var hourLoopingSelector, _, _) = await DateTimePickerHelper.GetHourMinutePeriodLoopingSelectorsFromOpenFlyout();

			Assert.IsNotNull(hourLoopingSelector, "HourLoopingSelector should be found");

			var items = hourLoopingSelector.Items;
			Assert.IsGreaterThan(0, items.Count, "Hour items should be populated");

			var firstItem = items[0] as DatePickerFlyoutItem;
			Assert.IsNotNull(firstItem, "First item should be a DatePickerFlyoutItem");

			// In 12-hour clock, the first hour should represent 12 (not 0), regardless of formatting or digit shapes
			Assert.IsTrue(int.TryParse(firstItem.PrimaryText, out var firstHourValue), "First hour text should be a valid integer");
			Assert.AreEqual(12, firstHourValue, "First hour in 12-hour clock should represent 12");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25572")]
		[DataRow(13, "1:05 PM")]
		[DataRow(0, "12:05 AM")]
		public async Task When_Time_Selected_Then_Automation_Name_Has_Only_The_Time(int hour, string expectedTime)
		{
			var originalOverride = global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
			try
			{
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "en-US";

				var timePicker = new TimePicker
				{
					Header = "Alarm",
					ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour,
					SelectedTime = new TimeSpan(hour, 5, 0),
				};
				await UITestHelper.Load(timePicker);

				// "<header> <short time> time picker", without the sentinel date the time is formatted on.
				var flyoutButton = (ButtonBase)VisualTreeUtils.FindVisualChildByName(timePicker, "FlyoutButton");
				var name = AutomationProperties.GetName(flyoutButton).Replace('\u202F', ' ').Replace('\u00A0', ' ');
				StringAssert.StartsWith(name, $"Alarm {expectedTime}");
			}
			finally
			{
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = originalOverride;
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19349")]
		[DataRow("cs-CZ", "12HourClock", "1", "FirstPickerHost", "SecondPickerHost", "ThirdPickerHost")]
		[DataRow("cs-CZ", "24HourClock", "13", "SecondPickerHost", "ThirdPickerHost", null)]
		[DataRow("de-DE", "12HourClock", "1", "FirstPickerHost", "SecondPickerHost", "ThirdPickerHost")]
		[DataRow("de-DE", "24HourClock", "13", "SecondPickerHost", "ThirdPickerHost", null)]
		[DataRow("en-US", "12HourClock", "1", "FirstPickerHost", "SecondPickerHost", "ThirdPickerHost")]
		[DataRow("en-US", "24HourClock", "13", "SecondPickerHost", "ThirdPickerHost", null)]
		[DataRow("ja-JP", "12HourClock", "1", "SecondPickerHost", "ThirdPickerHost", "FirstPickerHost")]
		public async Task When_Clock_Is_Set_Then_Columns_Follow_Its_Pattern(string language, string clock, string expectedHour, string expectedHourHost, string expectedMinuteHost, string expectedPeriodHost)
		{
			var originalOverride = global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
			try
			{
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;

				var timePicker = new TimePicker { ClockIdentifier = clock, SelectedTime = new TimeSpan(13, 5, 0) };
				await UITestHelper.Load(timePicker);

				// As in WinUI, the columns follow the "hour minute" pattern for the clock, which puts the period after the
				// time, or before it in Japanese. Without a period, WinUI's ordering leaves the first column empty.
				var hour = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "HourTextBlock");
				var minute = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "MinuteTextBlock");
				var period = VisualTreeUtils.FindVisualChildByName(timePicker, "PeriodTextBlock") as TextBlock;
				Assert.AreEqual(expectedHour, hour.Text);
				Assert.AreEqual("05", minute.Text);
				Assert.AreEqual(expectedHourHost, (hour.Parent as FrameworkElement)?.Name);
				Assert.AreEqual(expectedMinuteHost, (minute.Parent as FrameworkElement)?.Name);
				Assert.AreEqual(expectedPeriodHost, (period?.Parent as FrameworkElement)?.Name);
			}
			finally
			{
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = originalOverride;
				TestServices.WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/18834")]
		[DataRow("en-CA", "12HourClock", "5")]
		[DataRow("ko-KR", "12HourClock", "5")]
		[DataRow("en-GB", "24HourClock", "17")]
		public void When_Default_ClockIdentifier_Follows_Language(string cultureName, string expectedClock, string expectedHour)
		{
			DefaultClockHelper.AssumeStockTimeFormat(cultureName);
			using var device = DefaultClockHelper.UseDeviceWithoutClockSetting();

			var originalCulture = CultureInfo.CurrentCulture;
			var originalOverride = global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
			try
			{
				// As in WinUI, the clock follows the app language, not CurrentCulture (the regional format).
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = cultureName;
				CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(expectedClock == "12HourClock" ? "en-GB" : "en-US");

				var timePicker = new TimePicker { SelectedTime = new TimeSpan(17, 15, 0) };
				Assert.AreEqual(expectedClock, timePicker.ClockIdentifier);

				// Lay out synchronously so the template sees the opposite CurrentCulture set above.
				TestServices.WindowHelper.WindowContent = timePicker;
				timePicker.UpdateLayout();

				var hourTextBlock = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "HourTextBlock");
				var periodTextBlock = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "PeriodTextBlock");
				Assert.AreEqual(expectedHour, hourTextBlock.Text);
				Assert.AreEqual(expectedClock == "12HourClock", periodTextBlock?.Parent is not null, "The period column should show only with a 12-hour clock");
			}
			finally
			{
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = originalOverride;
				CultureInfo.CurrentCulture = originalCulture;
				TestServices.WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
		// The 24h rows of the WinUI probe on Windows: the device (regional format) is en-US with a 24-hour time.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25573")]
		[DataRow("en-CA", "12HourClock", "1")]
		[DataRow("en-US", "24HourClock", "13")]
		[DataRow("de-DE", "24HourClock", "13")]
		public void When_Device_Uses_24_Hour_Clock_Then_Default_ClockIdentifier_Follows_It_In_Its_Locale_Only(string language, string expectedClock, string expectedHour)
		{
			DefaultClockHelper.AssumeStockTimeFormat(language);

			var originalOverride = global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
			try
			{
				global::Windows.Globalization.DeviceClock.TestDevice = ("en-US", null, true);
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;

				var timePicker = new TimePicker { SelectedTime = new TimeSpan(13, 5, 0) };
				Assert.AreEqual(expectedClock, timePicker.ClockIdentifier);

				TestServices.WindowHelper.WindowContent = timePicker;
				timePicker.UpdateLayout();

				var hourTextBlock = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "HourTextBlock");
				Assert.AreEqual(expectedHour, hourTextBlock.Text);
			}
			finally
			{
				global::Windows.Globalization.DeviceClock.TestDevice = null;
				global::Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = originalOverride;
				TestServices.WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_MinuteIncrement_Not_In_Range_Should_Throw_And_Keep_OldValue()
		{
			var timePicker = new TimePicker();
			timePicker.MinuteIncrement = 17;
			Assert.AreEqual(17, timePicker.MinuteIncrement);
			Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => timePicker.MinuteIncrement = 60);
			Assert.AreEqual(17, timePicker.MinuteIncrement);
			Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => timePicker.MinuteIncrement = -1);
			Assert.AreEqual(17, timePicker.MinuteIncrement);
		}

		[TestMethod]
		public async Task When_SettingNullTime_ShouldNotCrash()
		{
			var timePicker = new TimePicker();
			timePicker.SetBinding(TimePicker.TimeProperty, new Binding { Path = new PropertyPath("StartTime") });

			var root = new Grid
			{
				DataContext = new MyContext()
			};

			root.Children.Add(timePicker);

			TestServices.WindowHelper.WindowContent = root;

			await TestServices.WindowHelper.WaitForIdle();
		}

#if HAS_UNO
		// Validates the workaround for missing support of MonochromaticOverlayPresenter in Uno
		[TestMethod]
		public async Task When_MonochromaticOverlayPresenter_Workaround()
		{
			var timePicker = new TimePicker();
			timePicker.UseNativeStyle = false;

			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).FirstOrDefault();
			var timePickerFlyoutPresenter = popup?.Child as TimePickerFlyoutPresenter;
			Assert.IsNotNull(timePickerFlyoutPresenter);

			var presenters = VisualTreeUtils.FindVisualChildrenByType<MonochromaticOverlayPresenter>(timePickerFlyoutPresenter);
			foreach (var presenter in presenters)
			{
				Assert.AreEqual(0, presenter.Opacity);
			}

			var highlightRect = VisualTreeUtils.FindVisualChildByName(timePickerFlyoutPresenter, "HighlightRect") as Grid;
			Assert.IsNotNull(highlightRect);
			Assert.AreEqual(0.5, highlightRect.Opacity);
		}
#endif

		[TestMethod]
		public async Task When_PM_Opened_And_Closed()
		{
			// This tests whether the looping selector does not unexpectedly
			// change the time when the flyout is opened and closed.
			var timePicker = new TimePicker();
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			var expectedTime = new TimeSpan(15, 0, 0);
			timePicker.Time = expectedTime;
			timePicker.SelectedTime = expectedTime;
			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			await TestServices.WindowHelper.WaitForIdle();

			// Confirm the "same time"
			await ControlHelper.ClickFlyoutCloseButton(timePicker, true /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(expectedTime, timePicker.SelectedTime);
			Assert.AreEqual(expectedTime, timePicker.Time);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15409")]
		public async Task When_Opened_From_Button_Flyout()
		{
			var button = new Button();
			var timePickerFlyout = new TimePickerFlyout();
			button.Flyout = timePickerFlyout;

			var root = new Grid();
			root.Children.Add(button);

			TestServices.WindowHelper.WindowContent = root;

			await TestServices.WindowHelper.WaitForLoaded(root);

			var buttonAutomationPeer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
			var invokePattern = buttonAutomationPeer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
			invokePattern.Invoke();

			await TestServices.WindowHelper.WaitForIdle();

			var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).FirstOrDefault();
			var timePickerFlyoutPresenter = popup?.Child as TimePickerFlyoutPresenter;

			try
			{
				Assert.IsNotNull(timePickerFlyoutPresenter);
				Assert.AreEqual(1, timePickerFlyoutPresenter.Opacity);
			}
			finally
			{
				if (popup is not null)
				{
					popup.IsOpen = false;
				}
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15256")]
		[PlatformSensitive]
		public async Task When_Opened_And_Unloaded_Unloaded_Native() => await When_Opened_And_Unloaded(true);

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15256")]
		public async Task When_Opened_And_Unloaded_Managed() => await When_Opened_And_Unloaded(false);

		private async Task When_Opened_And_Unloaded(bool useNative)
		{
			var timePicker = new Microsoft.UI.Xaml.Controls.TimePicker();
#if HAS_UNO
			timePicker.UseNativeStyle = useNative;
#endif

			TestServices.WindowHelper.WindowContent = timePicker;

			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

#if HAS_UNO // FlyoutBase.OpenFlyouts also includes native popups like NativeTimePickerFlyout
			var openFlyouts = FlyoutBase.OpenFlyouts;
			Assert.HasCount(1, openFlyouts);
			var associatedFlyout = openFlyouts[0];
			Assert.IsInstanceOfType(associatedFlyout, typeof(Microsoft.UI.Xaml.Controls.TimePickerFlyout));
#endif

			bool unloaded = false;
			timePicker.Unloaded += (s, e) => unloaded = true;

			TestServices.WindowHelper.WindowContent = null;

			await TestServices.WindowHelper.WaitFor(() => unloaded, message: "DatePicker did not unload");

			var openFlyoutsCount = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Count;
			openFlyoutsCount.Should().Be(0, "There should be no open flyouts");

#if HAS_UNO // FlyoutBase.OpenFlyouts also includes native popups like NativeTimePickerFlyout
			openFlyoutsCount = FlyoutBase.OpenFlyouts.Count;
			openFlyoutsCount.Should().Be(0, "There should be no open flyouts");
#endif
		}

#if HAS_UNO
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15256")]
		[PlatformSensitive]
		public async Task When_Flyout_Closed_FlyoutBase_Closed_Native() => await When_Flyout_Closed_FlyoutBase_Closed_Invoked(true);

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/15256")]
		public async Task When_Flyout_Closed_FlyoutBase_Closed_Managed() => await When_Flyout_Closed_FlyoutBase_Closed_Invoked(false);

		private async Task When_Flyout_Closed_FlyoutBase_Closed_Invoked(bool useNative)
		{
			// Open flyout, close it via method or via native dismiss, check if event on flyoutbase was invoked
			var timePicker = new Microsoft.UI.Xaml.Controls.TimePicker();
			timePicker.UseNativeStyle = useNative;

			TestServices.WindowHelper.WindowContent = timePicker;

			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

			var openFlyouts = FlyoutBase.OpenFlyouts;
			Assert.HasCount(1, openFlyouts);
			var associatedFlyout = openFlyouts[0];

			Assert.IsInstanceOfType(associatedFlyout, typeof(Microsoft.UI.Xaml.Controls.TimePickerFlyout));
			var timePickerFlyout = (TimePickerFlyout)associatedFlyout;
			bool flyoutClosed = false;
			timePickerFlyout.Closed += (s, e) => flyoutClosed = true;
			timePickerFlyout.Hide();

			await TestServices.WindowHelper.WaitFor(() => flyoutClosed, message: "Flyout did not close");
		}
#endif

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21958")]
		public async Task When_Fast_Scrolling_Items_Should_Remain_Visible()
		{
			TimePicker timePicker = new()
			{
				Time = new TimeSpan(12, 30, 0),
				// The flyout helper expects a period column, which the default clock may not have.
				ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour,
			};
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			await TestServices.WindowHelper.WaitForIdle();

			(var hourLoopingSelector, _, _) = await DateTimePickerHelper.GetHourMinutePeriodLoopingSelectorsFromOpenFlyout();

			Assert.IsNotNull(hourLoopingSelector, "HourLoopingSelector should be found");

			ScrollViewer scrollViewer = null;
			LoopingSelectorPanel panel = null;
			var initialRealizedItemCount = 0;

			await TestServices.RunOnUIThread(() =>
			{
				scrollViewer = (ScrollViewer)VisualTreeUtils.FindVisualChildByName(hourLoopingSelector, "ScrollViewer");
				Assert.IsNotNull(scrollViewer, "ScrollViewer should be found");

				panel = scrollViewer.Content as LoopingSelectorPanel;
				Assert.IsNotNull(panel, "LoopingSelectorPanel should be found");

				initialRealizedItemCount = panel.Children.Count;
				Assert.IsGreaterThan(0, initialRealizedItemCount, "Should have realized items initially");
			});

			// Simulate fast scrolling by rapidly changing the scroll position
			// This triggers multiple intermediate ViewChanged events
			var scrollPositions = new[] { 100.0, 200.0, 300.0, 400.0, 500.0, 600.0, 700.0, 800.0 };

			foreach (var scrollPosition in scrollPositions)
			{
				await TestServices.RunOnUIThread(() =>
				{
					scrollViewer.ChangeView(null, scrollPosition, null, disableAnimation: false);
				});

				await Task.Delay(10); // Small delay to allow event processing

				var currentItemCount = 0;
				await TestServices.RunOnUIThread(() =>
				{
					currentItemCount = panel.Children.Count;
				});

				Assert.IsGreaterThan(0,
currentItemCount, $"Should have visible items during fast scrolling at position {scrollPosition}, but found {currentItemCount} items");
			}

			await TestServices.WindowHelper.WaitForIdle();

			var finalRealizedItemCount = 0;
			await TestServices.RunOnUIThread(() =>
			{
				finalRealizedItemCount = panel.Children.Count;
			});

			Assert.IsGreaterThan(0, finalRealizedItemCount, "Should have realized items after scrolling completes");

			await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24183")]
		public async Task When_Flyout_Opened_Then_LoopingSelectorItem_Peers_Have_Owner()
		{
			TimePicker timePicker = new()
			{
				Time = new TimeSpan(12, 30, 0),
				// The helper below expects the hour, minute and period selectors regardless of the culture.
				ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour,
			};
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			await TestServices.WindowHelper.WaitForIdle();

			try
			{
				(var hourLoopingSelector, _, _) = await DateTimePickerHelper.GetHourMinutePeriodLoopingSelectorsFromOpenFlyout();
				Assert.IsNotNull(hourLoopingSelector, "HourLoopingSelector should be found");

				await TestServices.RunOnUIThread(() =>
				{
					var scrollViewer = (ScrollViewer)VisualTreeUtils.FindVisualChildByName(hourLoopingSelector, "ScrollViewer");
					var panel = (LoopingSelectorPanel)scrollViewer.Content;
					Assert.IsGreaterThan(0, panel.Children.Count, "Should have realized items");

					foreach (var item in panel.Children.Cast<LoopingSelectorItem>())
					{
						if (FrameworkElementAutomationPeer.CreatePeerForElement(item) is not LoopingSelectorItemAutomationPeer peer)
						{
							Assert.Fail("LoopingSelectorItem must create a LoopingSelectorItemAutomationPeer.");
							return;
						}

						Assert.AreSame(item, peer.Owner, "The peer must be constructed with its owner.");
						Assert.AreEqual(AutomationControlType.ListItem, peer.GetAutomationControlType());
						Assert.AreEqual(nameof(LoopingSelectorItem), peer.GetClassName());
						Assert.AreEqual(AutomationHeadingLevel.None, peer.GetHeadingLevel());
						Assert.IsFalse(string.IsNullOrEmpty(peer.GetName()), "The item peer must expose the item text as its name.");
						Assert.IsNotNull(peer.GetPattern(PatternInterface.SelectionItem), "The item peer must expose the SelectionItem pattern.");
					}
				});
			}
			finally
			{
				await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		class MyContext
		{
			public object StartTime => null;
		}
	}
}
