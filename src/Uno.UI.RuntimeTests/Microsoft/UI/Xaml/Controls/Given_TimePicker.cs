using System;
using System.Collections.Generic;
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
using Microsoft.UI.Xaml.Tests.Common;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using SamplesApp.UITests;
using Uno.Disposables;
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
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/18834")]
		[DataRow("en-CA", "12HourClock", "5")]
		[DataRow("ko-KR", "12HourClock", "5")]
		[DataRow("en-GB", "24HourClock", "17")]
		public void When_Default_ClockIdentifier_Follows_Culture(string cultureName, string expectedClock, string expectedHour)
		{
			var originalCulture = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

				var timePicker = new TimePicker { SelectedTime = new TimeSpan(17, 15, 0) };
				Assert.AreEqual(expectedClock, timePicker.ClockIdentifier);

				// Lay out synchronously: the layout loop runs outside this test's flow, so it doesn't see the culture set above.
				TestServices.WindowHelper.WindowContent = timePicker;
				timePicker.UpdateLayout();

				var hourTextBlock = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "HourTextBlock");
				var periodTextBlock = (TextBlock)VisualTreeUtils.FindVisualChildByName(timePicker, "PeriodTextBlock");
				Assert.AreEqual(expectedHour, hourTextBlock.Text);
				Assert.AreEqual(expectedClock == "12HourClock", periodTextBlock?.Parent is not null, "The period column should show only with a 12-hour clock");
			}
			finally
			{
				CultureInfo.CurrentCulture = originalCulture;
				TestServices.WindowHelper.WindowContent = null;
			}
		}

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

		[TestMethod]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/14353")]
		// WinUI's RenderTargetBitmap doesn't capture the SetElementChildVisual content.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Flyout_Opened_Highlight_Shows_Selected_Value()
		{
			var timePicker = new TimePicker { SelectedTime = new TimeSpan(10, 30, 0) };
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			TestServices.WindowHelper.WindowContent = timePicker;
			await TestServices.WindowHelper.WaitForLoaded(timePicker);

			try
			{
				await DateTimePickerHelper.OpenDateTimePicker(timePicker);
				await DateTimePickerHelper.VerifyHighlightShowsSelectedValues();

				// The flyout is reused, with selectors that were taken out of the tree and put back.
				UITestHelper.CloseAllPopups();
				await TestServices.WindowHelper.WaitForIdle();
				await DateTimePickerHelper.OpenDateTimePicker(timePicker);
				await DateTimePickerHelper.VerifyHighlightShowsSelectedValues();
			}
			finally
			{
				UITestHelper.CloseAllPopups();
				TestServices.WindowHelper.WindowContent = null;
			}
		}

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
				Time = new TimeSpan(12, 30, 0)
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

		[TestMethod]
		public async Task When_Unloaded_While_Open_Can_Be_Reopened()
		{
			var timePicker = new TimePicker();
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			await UITestHelper.Load(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot));

			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsEmpty(VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot));

			await UITestHelper.Load(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);
			Assert.HasCount(1, VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot));

			await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)] // Opens the system dialog there
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Time_Picked_TimeChanged_Is_Raised_Once(bool useNativeStyle)
		{
			var oldTime = new TimeSpan(9, 30, 0);
			var newTime = new TimeSpan(10, 30, 0);
			var timePicker = new TimePicker
			{
				ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour,
				SelectedTime = oldTime,
			};
#if HAS_UNO
			timePicker.UseNativeStyle = useNativeStyle;
#endif
			var changes = new List<(TimeSpan OldTime, TimeSpan NewTime)>();
			timePicker.TimeChanged += (s, e) => changes.Add((e.OldTime, e.NewTime));

			await UITestHelper.Load(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

			(var hourLoopingSelector, _, _) = await DateTimePickerHelper.GetHourMinutePeriodLoopingSelectorsFromOpenFlyout();
			await LoopingSelectorHelper.SelectItemByIndex(hourLoopingSelector, newTime.Hours, LoopingSelectorHelper.SelectionMode.Keyboard);

			await ControlHelper.ClickFlyoutCloseButton(timePicker, true /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(newTime, timePicker.Time);
			CollectionAssert.AreEqual(new[] { (oldTime, newTime) }, changes);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // TimePicker.FlyoutPresenterStyle is Uno-only
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Flyout_Opened_Default_Shadow_Follows_Presenter_Style(bool isDefaultShadowEnabled)
		{
			var timePicker = new TimePicker();
#if HAS_UNO
			var style = new Style(typeof(TimePickerFlyoutPresenter));
			style.Setters.Add(new Setter(TimePickerFlyoutPresenter.IsDefaultShadowEnabledProperty, isDefaultShadowEnabled));
			timePicker.UseNativeStyle = false;
			timePicker.FlyoutPresenterStyle = style;
#endif
			await UITestHelper.Load(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

			var presenter = await DateTimePickerHelper.GetOpenTimePickerFlyoutPresenter();
			var hasShadow = presenter.Shadow is ThemeShadow;
			var elevation = presenter.Translation.Z;

			await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(isDefaultShadowEnabled, hasShadow);
			Assert.AreEqual(isDefaultShadowEnabled ? 32f : 0f, elevation);
		}

		[TestMethod]
		[DataRow("en-US", false)]
		[DataRow("ar-SA", true)]
		[DataRow("he-IL", true)]
		public async Task When_Language_Changes_LayoutRoot_Follows_Language_Not_Parent(string language, bool isRightToLeft)
		{
			using var _ = UseLanguage(language, isRightToLeft);
			var timePicker = new TimePicker
			{
				ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour,
				SelectedTime = new TimeSpan(10, 30, 0),
			};
			var parentDirection = isRightToLeft ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
			await UITestHelper.Load(new Grid { FlowDirection = parentDirection, Children = { timePicker } });

			var layoutRoot = (FrameworkElement)VisualTreeUtils.FindVisualChildByName(timePicker, "LayoutRoot");

			Assert.AreEqual(parentDirection, timePicker.FlowDirection);
			Assert.AreEqual(isRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, layoutRoot.FlowDirection);
			AssertFieldOrder(
				(FrameworkElement)VisualTreeUtils.FindVisualChildByName(timePicker, "HourTextBlock"),
				(FrameworkElement)VisualTreeUtils.FindVisualChildByName(timePicker, "MinuteTextBlock"),
				(FrameworkElement)VisualTreeUtils.FindVisualChildByName(timePicker, "PeriodTextBlock"),
				isRightToLeft);
		}

		[TestMethod]
		[DataRow("en-US", false)]
		[DataRow("ar-SA", true)]
		[DataRow("he-IL", true)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)] // The open flyout presenter is not found in CI
		public async Task When_Flyout_Opened_Order_Follows_Language(string language, bool isRightToLeft)
		{
			using var _ = UseLanguage(language, isRightToLeft);
			var timePicker = new TimePicker { ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwelveHour };
#if HAS_UNO
			timePicker.UseNativeStyle = false;
#endif
			await UITestHelper.Load(timePicker);
			await DateTimePickerHelper.OpenDateTimePicker(timePicker);

			try
			{
				var presenter = await DateTimePickerHelper.GetOpenTimePickerFlyoutPresenter();
				var contentPanel = (FrameworkElement)VisualTreeUtils.FindVisualChildByName(presenter, "ContentPanel");
				var (hour, minute, period) = await DateTimePickerHelper.GetHourMinutePeriodLoopingSelectorsFromOpenFlyout();

				Assert.AreEqual(isRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, contentPanel.FlowDirection);
				AssertFieldOrder(hour, minute, period, isRightToLeft);
			}
			finally
			{
				await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		private static IDisposable UseLanguage(string language, bool isRightToLeft)
		{
			if (CultureInfo.GetCultureInfo(language).TextInfo.IsRightToLeft != isRightToLeft)
			{
				Assert.Inconclusive($"This platform has no culture data for {language}.");
			}

			var previousLanguage = Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
			Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
			return Disposable.Create(() => Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = previousLanguage);
		}

		// The time reads left to right in every language. Only the period moves to its other side.
		private static void AssertFieldOrder(FrameworkElement hour, FrameworkElement minute, FrameworkElement period, bool isRightToLeft)
		{
			var hourX = GetCenterX(hour);
			var minuteX = GetCenterX(minute);
			var periodX = GetCenterX(period);

			Assert.IsLessThan(minuteX, hourX, "The hour should be left of the minute");
			if (isRightToLeft)
			{
				Assert.IsLessThan(hourX, periodX, "The period should be left of the hour");
			}
			else
			{
				Assert.IsGreaterThan(minuteX, periodX, "The period should be right of the minute");
			}

			static double GetCenterX(FrameworkElement element)
				=> element.TransformToVisual(null).TransformPoint(new(element.ActualWidth / 2, 0)).X;
		}

		[TestMethod]
		public void When_ClockIdentifier_Is_Invalid_Throws_And_Keeps_OldValue()
		{
			var timePicker = new TimePicker { ClockIdentifier = Windows.Globalization.ClockIdentifiers.TwentyFourHour };

			Assert.ThrowsExactly<ArgumentException>(() => timePicker.ClockIdentifier = "NotAClock");
			Assert.AreEqual(Windows.Globalization.ClockIdentifiers.TwentyFourHour, timePicker.ClockIdentifier);
		}

		class MyContext
		{
			public object StartTime => null;
		}
	}
}
