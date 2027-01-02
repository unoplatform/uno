using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.Disposables;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.MUX.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Cases that also run on WinUI, unlike Given_TimePicker.
[TestClass]
[RunsOnUIThread]
public class Given_TimePicker_Parity
{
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

		var (hour, _, _) = await GetFlyoutSelectors();
		var isPicked = false;
		hour.SelectionChanged += (s, e) => isPicked = true;
		var downButton = (UIElement)TreeHelper.GetVisualChildByName(hour, "DownButton");
		downButton.Visibility = Visibility.Visible; // Only shown on hover, and WinUI has no peer for a collapsed button
		downButton.UpdateLayout();
		((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(downButton).GetPattern(PatternInterface.Invoke)).Invoke();
		await TestServices.WindowHelper.WaitFor(() => isPicked, timeoutMS: 10000, message: "The next hour was not selected");

		await ControlHelper.ClickFlyoutCloseButton(timePicker, true /* isAccept */);
		await TestServices.WindowHelper.WaitFor(() => changes.Count > 0, message: "TimeChanged was not raised");
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(newTime, timePicker.Time);
		CollectionAssert.AreEqual(new[] { (oldTime, newTime) }, changes);
	}

	[TestMethod]
	[PlatformSensitive] // Culture data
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
	[PlatformSensitive] // Culture data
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
			var (hour, minute, period) = await GetFlyoutSelectors();

			Assert.AreEqual(isRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, contentPanel.FlowDirection);
			AssertFieldOrder(hour, minute, period, isRightToLeft);
		}
		finally
		{
			await ControlHelper.ClickFlyoutCloseButton(timePicker, false /* isAccept */);
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// The order in the tree depends on the language, so tell the selectors apart by their number of items.
	private static async Task<(LoopingSelector Hour, LoopingSelector Minute, LoopingSelector Period)> GetFlyoutSelectors()
	{
		var selectors = new List<LoopingSelector>();
		TreeHelper.GetVisualChildrenByType(await DateTimePickerHelper.GetOpenTimePickerFlyoutPresenter(), ref selectors);
		return (Find(12), Find(60), Find(2));

		LoopingSelector Find(int itemCount) => selectors.Single(s => s.Items.Count == itemCount);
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
}
