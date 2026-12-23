using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ScrollViewer_Indicators
{
	// After the last pointer move, the default template's MouseIndicator → NoIndicator transition keeps the indicators
	// for ScrollViewerSeparatorContractDelay (2 s), and WinUI waits for nothing else (from WinUI's source:
	// ScrollViewer::IndicatorStateStoryboardCompleted). The hold can't end early, but a slow machine can stretch it:
	// the bounds only need to tell it apart from the 6 s of the former 4 s timer.
	private const double MouseHoldLowerBoundMs = 1500;
	private const double MouseHoldUpperBoundMs = 4500;

	// The TouchIndicator → NoIndicator transition holds them for 0.5 s after the content's last move. The upper bound
	// tells it apart from the former timer, which hid them 1.6 s or more after a short gesture stopped.
	private const double TouchHoldLowerBoundMs = 300;
	private const double TouchHoldUpperBoundMs = 1500;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Mouse_Stops_Indicators_Hide_After_Template_Hold()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		mouse.MoveTo(sv.GetAbsoluteBounds().GetCenter());
		var sinceMove = Stopwatch.StartNew();
		await WaitForShown(bar, ScrollingIndicatorMode.MouseIndicator);

		var hiddenMs = await WaitForHidden(bar, sinceMove, 10000);

		AssertInRange(hiddenMs, MouseHoldLowerBoundMs, MouseHoldUpperBoundMs, "The indicators should hide after the template's hold");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Mouse_Keeps_Moving_Indicators_Stay_Until_It_Stops()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		var center = sv.GetAbsoluteBounds().GetCenter();
		var moving = Stopwatch.StartNew();
		var i = 0;
		while (moving.ElapsedMilliseconds < 4000)
		{
			mouse.MoveTo(center.Offset(y: (i++ % 2) * 10));
			await Task.Delay(250);
			Assert.AreEqual(ScrollingIndicatorMode.MouseIndicator, bar.IndicatorMode, $"The indicators should stay while the pointer moves ({moving.ElapsedMilliseconds} ms).");
		}

		mouse.MoveTo(center.Offset(x: 10));
		var sinceLastMove = Stopwatch.StartNew();
		var hiddenMs = await WaitForHidden(bar, sinceLastMove, 10000);

		AssertInRange(hiddenMs, MouseHoldLowerBoundMs, MouseHoldUpperBoundMs, "The indicators should hide after the template's hold, counted from the last move");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Mouse_Over_ScrollBar_Indicators_Stay_Until_It_Leaves()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		mouse.MoveTo(sv.GetAbsoluteBounds().GetCenter());
		mouse.MoveTo(bar.GetAbsoluteBounds().GetCenter());
		await Task.Delay(3500);
		Assert.AreEqual(ScrollingIndicatorMode.MouseIndicator, bar.IndicatorMode, "The indicators should stay while the pointer is over the scrollbar.");

		mouse.MoveTo(sv.GetAbsoluteBounds().GetCenter());
		var sinceLeft = Stopwatch.StartNew();
		var hiddenMs = await WaitForHidden(bar, sinceLeft, 10000);

		AssertInRange(hiddenMs, MouseHoldLowerBoundMs, MouseHoldUpperBoundMs, "The indicators should hide after the template's hold once the pointer leaves the scrollbar");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Thumb_Dragged_Indicators_Stay_Until_Released()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		mouse.MoveTo(sv.GetAbsoluteBounds().GetCenter());
		var thumb = bar.FindFirstDescendant<Thumb>("VerticalThumb");
		Assert.IsNotNull(thumb);
		var thumbCenter = thumb.GetAbsoluteBounds().GetCenter();
		mouse.Press(thumbCenter);
		mouse.MoveTo(thumbCenter.Offset(x: -150, y: 40)); // Off the scrollbar, still dragging
		await Task.Delay(3500);
		Assert.AreEqual(ScrollingIndicatorMode.MouseIndicator, bar.IndicatorMode, "The indicators should stay while the thumb is dragged.");

		mouse.Release();
		var sinceRelease = Stopwatch.StartNew();
		var hiddenMs = await WaitForHidden(bar, sinceRelease, 10000);

		AssertInRange(hiddenMs, MouseHoldLowerBoundMs, MouseHoldUpperBoundMs, "The indicators should hide after the template's hold once the thumb is released");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Touch_Pans_Indicators_Stay_Until_Content_Stops()
	{
		var (sv, bar, _) = await Load();
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);
		var sinceContentMoved = TrackContentMoves(sv);

		using var finger = InputInjector.TryCreate()!.GetFinger();
		finger.Press(sv.GetAbsoluteBounds().GetCenter());

		// Once the pan has started, its moves no longer reach the ScrollViewer as pointer moves.
		var panning = Stopwatch.StartNew();
		var moves = 0;
		while (panning.ElapsedMilliseconds < 1500)
		{
			finger.MoveBy(y: -3, steps: 1);
			await Task.Delay(16);
			if (++moves > 10)
			{
				Assert.AreEqual(ScrollingIndicatorMode.TouchIndicator, bar.IndicatorMode, $"The indicators should stay while the pan scrolls ({panning.ElapsedMilliseconds} ms, offset {sv.VerticalOffset:F0}).");
			}
		}

		Assert.IsTrue(sv.VerticalOffset > 100, $"The pan should have scrolled (offset {sv.VerticalOffset:F0}).");

		await Task.Delay(100); // The release may still fling: the hide is timed from the content's last move
		finger.Release();
		var hiddenMs = await WaitForHidden(bar, sinceContentMoved, 10000);

		AssertInRange(hiddenMs, TouchHoldLowerBoundMs, TouchHoldUpperBoundMs, "The touch indicators should hide after the template's hold, counted from the content's last move");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Touch_Flings_Indicators_Stay_Until_Content_Stops()
	{
		var (sv, bar, _) = await Load(contentHeight: 20000);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);
		var sinceContentMoved = TrackContentMoves(sv);

		using var finger = InputInjector.TryCreate()!.GetFinger();
		var center = sv.GetAbsoluteBounds().GetCenter();
		finger.Press(center);
		for (var i = 1; i <= 12; i++)
		{
			finger.MoveTo(center.Offset(y: -i * 22d), steps: 1);
			await Task.Delay(8);
		}

		var offsetAtRelease = sv.VerticalOffset;
		finger.Release();

		var coasting = Stopwatch.StartNew();
		while (sinceContentMoved.ElapsedMilliseconds < 250)
		{
			if (coasting.ElapsedMilliseconds > 10000)
			{
				Assert.Fail($"The fling should have stopped (offset {sv.VerticalOffset:F0}).");
			}

			Assert.AreEqual(ScrollingIndicatorMode.TouchIndicator, bar.IndicatorMode, $"The indicators should stay while the content coasts ({coasting.ElapsedMilliseconds} ms after the release, offset {sv.VerticalOffset:F0}).");
			await Task.Delay(16);
		}

		var coastMs = coasting.ElapsedMilliseconds - sinceContentMoved.ElapsedMilliseconds;
		Assert.IsTrue(sv.VerticalOffset > offsetAtRelease + 100, $"The fling should have scrolled on after the release ({offsetAtRelease:F0} to {sv.VerticalOffset:F0}).");
		Assert.IsTrue(coastMs > 800, $"The fling should coast for longer than the touch hold ({coastMs} ms).");

		var hiddenMs = await WaitForHidden(bar, sinceContentMoved, 10000);

		AssertInRange(hiddenMs, TouchHoldLowerBoundMs, TouchHoldUpperBoundMs, "The touch indicators should hide after the template's hold, counted from the content's last move");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Mouse_Moves_Every_Frame_Indicator_State_Changes_Once()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		// The way in may cross a scrollbar, and leaving it hides the indicators: count from the content's center.
		var center = sv.GetAbsoluteBounds().GetCenter();
		mouse.MoveTo(center);
		await WaitForShown(bar, ScrollingIndicatorMode.MouseIndicator);

		var group = GetIndicatorStates(sv);
		var changes = 0;
		group.CurrentStateChanging += (s, e) => changes++;

		var moving = Stopwatch.StartNew();
		var i = 0;
		while (moving.ElapsedMilliseconds < 1000)
		{
			mouse.MoveTo(center.Offset(y: (i++ % 2) * 4));
			await Task.Delay(16);
			Assert.AreEqual(ScrollingIndicatorMode.MouseIndicator, bar.IndicatorMode, $"The indicators should stay while the pointer moves ({moving.ElapsedMilliseconds} ms).");
		}

		// A moving pointer shouldn't go to NoIndicator and back; each stalled frame may cost one such round trip.
		Assert.IsTrue(changes <= 4, $"The indicator state changed {changes} times during {i} moves.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Wheel_Scrolls_Under_Still_Pointer_Indicators_Stay_Until_It_Stops()
	{
		var (sv, bar, outside) = await Load();
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(outside);
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		mouse.MoveTo(sv.GetAbsoluteBounds().GetCenter());
		await WaitForShown(bar, ScrollingIndicatorMode.MouseIndicator);

		// Ticks spread over more than the template's hold, with no pointer move after the first.
		var scrolling = Stopwatch.StartNew();
		var lastTick = Stopwatch.StartNew();
		while (scrolling.ElapsedMilliseconds < 5000)
		{
			mouse.WheelDown();
			lastTick.Restart();
			while (lastTick.ElapsedMilliseconds < 700)
			{
				await Task.Delay(16);
				Assert.AreEqual(ScrollingIndicatorMode.MouseIndicator, bar.IndicatorMode, $"The indicators should stay while the wheel scrolls ({scrolling.ElapsedMilliseconds} ms).");
			}
		}

		Assert.IsTrue(sv.VerticalOffset > 0, "The wheel should have scrolled.");
		Assert.IsTrue(sv.VerticalOffset < sv.ScrollableHeight, "The wheel should not have reached the end.");

		var hiddenMs = await WaitForHidden(bar, lastTick, 10000);

		AssertInRange(hiddenMs, MouseHoldLowerBoundMs, MouseHoldUpperBoundMs, "The indicators should hide after the template's hold, counted from the last wheel tick");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24769")]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input isn't used on native WinUI runs.
	public async Task When_Touch_Rests_On_Panning_Indicator_Indicators_Hide_After_Release()
	{
		var (sv, bar, _) = await Load();
		await WaitForHidden(bar, Stopwatch.StartNew(), 10000);
		var thumb = bar.FindFirstDescendant<FrameworkElement>("VerticalPanningThumb");
		Assert.IsNotNull(thumb);

		// A touch move too short to pan shows the touch indicators.
		using var finger = InputInjector.TryCreate()!.GetFinger();
		var center = sv.GetAbsoluteBounds().GetCenter();
		finger.Press(center);
		finger.MoveTo(center.Offset(y: 2), steps: 1);
		await WaitForShown(bar, ScrollingIndicatorMode.TouchIndicator);
		finger.Release();

		// A finger then rests on the panning thumb when the hide would start, which keeps the indicators.
		finger.Press(thumb.GetAbsoluteBounds().GetCenter());
#if HAS_UNO // IsPointerOver isn't public on WinUI.
		Assert.IsTrue(bar.IsPointerOver, "The finger should be over the scrollbar.");
#endif
		await Task.Delay(1000);
		Assert.AreEqual(ScrollingIndicatorMode.TouchIndicator, bar.IndicatorMode, "The indicators should stay while the finger rests on the scrollbar.");

		finger.Release();
		var hiddenMs = await WaitForHidden(bar, Stopwatch.StartNew(), 10000);

		AssertInRange(hiddenMs, TouchHoldLowerBoundMs, TouchHoldUpperBoundMs, "The touch indicators should hide after the template's hold once the finger lifts off the scrollbar");
	}

	// Restarted whenever the offset changes: the time since the content last moved.
	private static Stopwatch TrackContentMoves(ScrollViewer sv)
	{
		var sinceMoved = Stopwatch.StartNew();
		var offset = sv.VerticalOffset;
		sv.ViewChanged += (s, e) =>
		{
			if (sv.VerticalOffset != offset)
			{
				offset = sv.VerticalOffset;
				sinceMoved.Restart();
			}
		};

		return sinceMoved;
	}

	private static async Task<(ScrollViewer sv, ScrollBar bar, Point outside)> Load(double contentHeight = 2000)
	{
		var sv = new ScrollViewer
		{
			Width = 300,
			Height = 300,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Content = new Border { Width = 280, Height = contentHeight, Background = new SolidColorBrush(Colors.Pink) },
		};
		var host = new Grid { Width = 400, Height = 400, Background = new SolidColorBrush(Colors.LightGray), Children = { sv } };

		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(sv);
		await WindowHelper.WaitForIdle();

		var bar = sv.FindFirstDescendant<ScrollBar>("VerticalScrollBar");
		Assert.IsNotNull(bar);

		return (sv, bar, host.GetAbsoluteBounds().GetLocation().Offset(380, 380));
	}

	private static VisualStateGroup GetIndicatorStates(ScrollViewer sv)
	{
		var root = (FrameworkElement)VisualTreeHelper.GetChild(sv, 0);
		foreach (var group in VisualStateManager.GetVisualStateGroups(root))
		{
			if (group.Name == "ScrollingIndicatorStates")
			{
				return group;
			}
		}

		Assert.Fail("The template should have the ScrollingIndicatorStates group.");
		return null!;
	}

	private static async Task WaitForShown(ScrollBar bar, ScrollingIndicatorMode mode)
	{
		var sw = Stopwatch.StartNew();
		while (bar.IndicatorMode != mode)
		{
			if (sw.ElapsedMilliseconds > 1000)
			{
				Assert.Fail($"The {mode} indicators should show ({bar.IndicatorMode}).");
			}

			await Task.Delay(16);
		}
	}

	private static async Task<double> WaitForHidden(ScrollBar bar, Stopwatch since, int timeoutMs)
	{
		while (bar.IndicatorMode != ScrollingIndicatorMode.None)
		{
			if (since.ElapsedMilliseconds > timeoutMs)
			{
				Assert.Fail($"The indicators are still shown after {timeoutMs} ms ({bar.IndicatorMode}).");
			}

			await Task.Delay(16);
		}

		return since.Elapsed.TotalMilliseconds;
	}

	private static void AssertInRange(double ms, double min, double max, string what)
		=> Assert.IsTrue(ms >= min && ms <= max, $"{what}: {ms:F0} ms, expected {min:F0} to {max:F0} ms.");
}
