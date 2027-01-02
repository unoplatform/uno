#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;

#if HAS_UNO && !HAS_UNO_WINUI
using Windows.UI.Xaml.Controls;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls.Repeater;

[TestClass]
[RunsOnUIThread]
public class Given_ItemsRepeater_FastScroll
{
	private const double OffsetTolerance = 0.5;
	private const double OverlapTolerance = 0.5;

	// Recycled elements can retain large negative offsets while virtualized; they are not part of the realized viewport snapshot.
	private const double RecycledElementOffsetYThreshold = -1000;

	private const string ItemTemplateXaml = """
		<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
			<Border Height="{Binding Height}" Background="{Binding Background}" />
		</DataTemplate>
		""";

	// Horizontal variant reuses the model's Height property as the major-axis size (Width) so
	// vertical/horizontal tests can share the same ItemModel and helpers.
	private const string ItemTemplateHorizontalXaml = """
		<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
			<Border Width="{Binding Height}" Background="{Binding Background}" />
		</DataTemplate>
		""";

	private const string ItemTemplateSquareXaml = """
		<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
			<Border Width="{Binding Height}" Height="{Binding Height}" Background="{Binding Background}" />
		</DataTemplate>
		""";

	[TestMethod]
	public async Task When_FastScrollWithHighVarianceItems_Then_NoOverlap()
	{
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		var offsets = new[] { 5000.0, 0.0, 12000.0, 300.0 };
		foreach (var offset in offsets)
		{
			sut.Scroller.ChangeView(null, offset, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();

			AssertNoOverlap(sut);
			AssertAllMaterializedChildrenHaveFiniteOffsets(sut);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrollIncrementallyToBottomAndBack_Then_FirstItemFlushAtZero()
	{
		// Regression for a chat-style scenario: after navigating up/down through a list of items
		// with high-variance heights, the top of the list becomes cropped / inaccessible.
		// Incremental ChangeView calls preserve realization-window state across scrolls, which is
		// what drives StackLayout's average-size estimation off-course (the path that exercises
		// the Uno workaround clamp in StackLayout.GetExtent).
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		// Walk down to the bottom, then back up to the top, in small increments. Each ChangeView is
		// followed by WaitForIdle so the realization window tracks the scroll progression.
		const int Steps = 30;
		var bottomTarget = sut.Scroller.ScrollableHeight;
		for (var i = 1; i <= Steps; i++)
		{
			sut.Scroller.ChangeView(null, bottomTarget * i / Steps, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();
		}
		for (var i = Steps - 1; i >= 1; i--)
		{
			sut.Scroller.ChangeView(null, bottomTarget * i / Steps, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();
		}
		// Final explicit scroll-to-top.
		sut.Scroller.ChangeView(null, 0, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		sut.Scroller.VerticalOffset.Should().Be(0);

		var firstItem = FindMaterializedElementForIndex(sut, 0);
		firstItem.Should().NotBeNull("Source[0] must be materialized after scrolling back to top");

		var firstItemY = firstItem!.TransformToVisual(sut.Scroller).TransformPoint(new Point(0, 0)).Y;
		firstItemY.Should().BeApproximately(0, OffsetTolerance,
			"Source[0] must be flush at VerticalOffset=0 after an incremental scroll down and back up — content must not be cropped off the top.");
	}

	[TestMethod]
	public async Task When_TallItemReRealizedAfterScrollCycle_Then_PositionIsStable()
	{
		// Regression for the ItemsRepeater rendering corruption observed during fast scrolling
		// through high-variance lists: when a much-taller-than-average item is realized, then
		// virtualized out, then re-realized after a scroll cycle, its reported position must not
		// drift. StackLayout.GetExtent estimates first-realized-item position using average size;
		// after a tall item inflates the average, re-realizing that tall item should still
		// resolve to its true cumulative offset. The Uno clamp in GetExtent
		// (Math.Max(0, firstRealizedMajor)) breaks this because it prevents the compensating
		// negative origin shift WinUI applies.
		// Uses the same 200-item high-variance layout as Test A: every 10th item is 1200px tall,
		// others are 40px. Item 3 is 1200px tall at Y=120 (covers Y=[120,1320]).
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		await ScrollInStepsAsync(sut, 400);

		var item3Element = FindMaterializedElementForIndex(sut, 3);
		item3Element.Should().NotBeNull("Item 3 (tall, spans Y=120..1320) must be materialized at viewport offset 400");
		var item3YBefore = item3Element!.TransformToVisual(sut.Repeater).TransformPoint(new Point(0, 0)).Y;

		// Scroll far enough that item 3 becomes dematerialized (well past its end at Y=1320).
		await ScrollInStepsAsync(sut, 6000);

		// Scroll back so item 3 is in the realization cache again.
		await ScrollInStepsAsync(sut, 400);

		var item3ElementAfter = FindMaterializedElementForIndex(sut, 3);
		item3ElementAfter.Should().NotBeNull("Item 3 must be re-materialized after scrolling back to viewport offset 400");
		var item3YAfter = item3ElementAfter!.TransformToVisual(sut.Repeater).TransformPoint(new Point(0, 0)).Y;

		item3YAfter.Should().BeApproximately(item3YBefore, 1,
			"Item 3 must not drift vertically across a dematerialize/re-materialize cycle.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RealizedItemGrows_Then_LayoutRemainsConsistent()
	{
		const double OriginalHeight = 60;
		var items = Enumerable.Range(0, 10)
			.Select(i => new ItemModel(i, OriginalHeight, ColorForIndex(i)))
			.ToArray();
		// Viewport 800 comfortably contains all 10 items (10 * 60 = 600) with 200px of headroom.
		// The exact-fit case (viewport == content) is implementation-defined: the realization rule
		// (elementMajorStart < rectMajorEnd) is identical on Uno and native WinUI, but the boundary
		// outcome depends on cache-buffer growth timing — native WinUI realizes 9/10 at the exact
		// boundary while Uno realizes all 10. A margin sidesteps that ambiguity so the test exercises
		// the layout-consistency invariant regardless of platform virtualization timing.
		var sut = CreateSut(items, new Size(300, 800));
		await LoadAsync(sut);

		// Items 5 and 6 must be realized so we can assert the post-growth shift on them.
		FindMaterializedElementForIndex(sut, 5).Should().NotBeNull(
			"Item 5 must be realized — it is the item being grown");
		FindMaterializedElementForIndex(sut, 6).Should().NotBeNull(
			"Item 6 must be realized — its post-growth offset is the test invariant");

		const double GrownHeight = 1500;
		sut.Source[5].Height = GrownHeight;
		sut.Repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		var grownItem5 = FindMaterializedElementForIndex(sut, 5);
		grownItem5.Should().NotBeNull("Item 5 must remain materialized after growing");
		grownItem5!.ActualHeight.Should().BeApproximately(GrownHeight, 0.5,
			"Item 5 must reflect its new height after the layout pass");

		var expectedGrowth = GrownHeight - OriginalHeight;

		AssertNoOverlap(sut);

		// Items after index 5 must have shifted down by the growth delta.
		var item6 = FindMaterializedElementForIndex(sut, 6);
		item6.Should().NotBeNull("Item 6 must remain materialized after item 5 grows");
		((double)item6!.ActualOffset.Y).Should().BeApproximately(6 * OriginalHeight + expectedGrowth, 1,
			"Item 6 must shift down by the growth delta after item 5 grows");
	}

	[TestMethod]
	public async Task When_FastScrollHorizontal_WithHighVarianceItems_Then_NoOverlap()
	{
		// Horizontal orientation counterpart of When_FastScrollWithHighVarianceItems_Then_NoOverlap.
		// The StackLayout.GetExtent clamp applied to the major axis regardless of orientation, so the
		// bug symptoms are equally reproducible horizontally. This guards against orientation-specific
		// regressions in the anchor-shift pipeline.
		var sut = CreateHighVarianceHorizontalSut(itemCount: 200, viewport: new Size(600, 300));
		await LoadAsync(sut);

		var offsets = new[] { 5000.0, 0.0, 12000.0, 300.0 };
		foreach (var offset in offsets)
		{
			sut.Scroller.ChangeView(offset, null, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();

			AssertNoOverlapHorizontal(sut);
			AssertAllMaterializedChildrenHaveFiniteOffsets(sut);
		}
	}

	[TestMethod]
	// Intermittently kills the WinAppSDK app with an unhandled LayoutCycleException or COMException (Element not found).
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrolledThroughList_Then_ExtentAccommodatesRealContent()
	{
		// The pre-fix symptom: the clamp caused StackLayout to report an ExtentHeight smaller than
		// the real cumulative content size, making the last items unreachable via scroll. Without
		// asserting exact convergence (which varies across platforms — native WinUI can hold an
		// over-estimated extent during rapid scrolling), this test enforces the floor invariant:
		// after walking through the full list, ExtentHeight must be at least the real content size.
		// The test items are 20 × 1200 + 180 × 40 = 31 200 px cumulative.
		const double RealContentHeight = 31200;

		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		// Walk through the entire list so every item is measured at least once.
		const int WalkSteps = 250;
		for (var i = 1; i <= WalkSteps; i++)
		{
			sut.Scroller.ChangeView(null, sut.Scroller.ScrollableHeight * i / WalkSteps, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();
		}

		sut.Scroller.ExtentHeight.Should().BeGreaterThanOrEqualTo(RealContentHeight - 1,
			"ExtentHeight must accommodate the real cumulative content size after every item is measured; "
			+ "the pre-fix clamp caused an under-estimated extent that left late items unreachable.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_BottomClickedFromInitialState_Then_LastItemFlushAtViewportBottom()
	{
		// Reproduces issue #23041 / studio.live#1333: clicking "Bottom" once on a freshly-loaded
		// chat-style ItemsRepeater (200 items, every 10th 1200px tall, others 40px, IR
		// VerticalAlignment=Bottom) must leave Source[199] flush against the bottom of the viewport.
		// The observed Uno bug: the first ChangeView(ScrollableHeight) lands the offset in blank
		// territory (UI appears empty) because StackLayout's average-size estimate is biased toward
		// the few short items realized at the trailing edge after the jump, which shrinks
		// ExtentHeight below the offset that was just requested. WinUI keeps the extent monotonic
		// enough through this transition to land Source[199] at the viewport bottom on the first
		// click.
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		var initialExtent = sut.Scroller.ExtentHeight;
		var initialScrollableHeight = sut.Scroller.ScrollableHeight;

		// First (and only) "Bottom" click — explicitly NOT preceded by ChangeView(0) so the SUT is
		// in the same starting state as the manual repro: never scrolled, only the leading items
		// have ever been measured.
		sut.Scroller.ChangeView(null, sut.Scroller.ScrollableHeight, null, disableAnimation: true);
		// Wait for the offset to actually take effect — on WinUI ChangeView is async and a single
		// WaitForIdle may return before the SCV has settled. Poll for VO != 0 (or extent change)
		// up to ~3s, then run a final WaitForIdle so any post-change layout cascade settles.
		for (var attempt = 0; attempt < 30; attempt++)
		{
			if (sut.Scroller.VerticalOffset > 0)
			{
				break;
			}
			await Task.Delay(100);
		}
		await TestServices.WindowHelper.WaitForIdle();

		var diagnostics = $"Initial: ExtentHeight={initialExtent:F2}, ScrollableHeight={initialScrollableHeight:F2}; "
			+ $"After Bottom click: VerticalOffset={sut.Scroller.VerticalOffset:F2}, ExtentHeight={sut.Scroller.ExtentHeight:F2}, "
			+ $"ScrollableHeight={sut.Scroller.ScrollableHeight:F2}, ViewportHeight={sut.Scroller.ViewportHeight:F2}";

		var lastIndex = sut.Source.Count - 1;
		var lastItem = FindMaterializedElementForIndex(sut, lastIndex);
		lastItem.Should().NotBeNull(
			$"Source[{lastIndex}] must be materialized after a single ChangeView(ScrollableHeight) from the initial state — "
			+ "if it isn't, the user sees blank UI because the offset jumped past the actual content. " + diagnostics);

		var lastTop = lastItem!.TransformToVisual(sut.Scroller).TransformPoint(new Point(0, 0)).Y;
		var lastBottom = lastTop + lastItem.ActualHeight;

		lastBottom.Should().BeApproximately(sut.Scroller.ViewportHeight, 1,
			$"Source[{lastIndex}] bottom must be flush with the viewport bottom on the FIRST 'Bottom' click — "
			+ "users should not need to click twice or scroll manually to recover from a blank viewport. "
			+ $"lastTop={lastTop:F2}, lastBottom={lastBottom:F2}. " + diagnostics);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23041")]
	public async Task When_WheelScrollDownThroughVarianceList_Then_OffsetMonotonicallyAdvances()
	{
		// Reproduces issue #23041 / studio.live#816: mouse-wheel scrolling down through a
		// high-variance ItemsRepeater visibly snaps the offset backward (the user has to "fight"
		// the scroller) when realization-driven extent shrinkage triggers TrimOverscroll mid-input.
		// Records EVERY ViewChanged offset (intermediate and final) so we catch the visible
		// "snap-back" frames the user perceives even when the final settled position eventually
		// moves forward. On WinUI, the composition-thread scroll position is decoupled from the
		// layout-thread extent estimation, so the user's wheel input is never reversed by mid-scroll
		// layout adjustments.
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		await LoadAsync(sut);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var bounds = sut.Scroller.GetAbsoluteBounds();
		mouse.MoveTo(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
		await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

		// Record EVERY scroll position the SV passes through, including animation intermediates.
		// We tolerate small backward fluctuations from animation easing/quantization but a real
		// "snap back" caused by extent shrinkage shows up as a many-pixel drop within the same
		// wheel-down sequence.
		var offsets = new List<double>();
		void OnViewChanged(object? s, ScrollViewerViewChangedEventArgs e) => offsets.Add(sut.Scroller.VerticalOffset);
		sut.Scroller.ViewChanged += OnViewChanged;
		try
		{
			offsets.Add(sut.Scroller.VerticalOffset);

			// Multiple wheel-down ticks in rapid succession — typical user behavior. Each tick should
			// nudge the offset forward; the realization rect chases the new visible region.
			const int Ticks = 12;
			for (var i = 0; i < Ticks; i++)
			{
				mouse.WheelDown();
				await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			}
		}
		finally
		{
			sut.Scroller.ViewChanged -= OnViewChanged;
		}

		// Forward-progress invariant: in any monotonically-advancing forward-scroll, no recorded
		// offset should be more than this tolerance below the cumulative max so far. A "fight"
		// shows up as a sample 100s of pixels below the running max.
		const double BackwardJumpTolerance = 5.0;
		var runningMax = offsets[0];
		for (var i = 1; i < offsets.Count; i++)
		{
			(offsets[i] - runningMax).Should().BeGreaterThan(-BackwardJumpTolerance,
				$"Sample #{i} (offset {offsets[i]:F2}) jumped backward from the running max ({runningMax:F2}) "
				+ $"during a forward wheel-down sequence — the user perceives this as the scroller fighting input. "
				+ $"All recorded offsets: [{string.Join(", ", offsets.Select(o => o.ToString("F2")))}].");
			if (offsets[i] > runningMax)
			{
				runningMax = offsets[i];
			}
		}

		// Sanity: the wheel sequence must have advanced *somewhere* — if every tick stayed at 0,
		// the monotonic check has nothing to validate. With 200-item variance content and 12
		// wheel ticks, expect at least 200px of forward progress.
		(offsets[^1] - offsets[0]).Should().BeGreaterThan(200,
			$"The wheel sequence must produce non-trivial forward movement (got {offsets[^1] - offsets[0]:F2}px after {offsets.Count} samples); "
			+ "otherwise the monotonic-advance check has nothing to validate.");
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_SmallWheelFlicksOnMultiTemplateContent_Then_EachAdvancesOffset()
	{
		// Reproduces the "small flick of the scrollwheel often snap back to the previous scroll
		// position instead of moving" symptom reported on the studio.live multi-template subagent
		// markdown UI. The scenario: chat-style ItemsRepeater with mixed-height templates (32-400
		// px). A single small wheel tick — typical when reading content carefully — must produce a
		// visible forward advance. The user-reported regression was that the offset would jump
		// somewhere, snap back to the prior position, and need a fresh wheel to register progress.
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		await LoadAsync(sut);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var bounds = sut.Scroller.GetAbsoluteBounds();
		mouse.MoveTo(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
		await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

		// Each iteration: one wheel tick, wait for full settle, capture offset. Assert each tick
		// produced forward motion. We allow tiny floating-point noise (≤ 1 px) but anything bigger
		// is the visible "snap-back" the user reports.
		const int Ticks = 6;
		var offsetsAfterEachTick = new List<double> { sut.Scroller.VerticalOffset };
		for (var i = 0; i < Ticks; i++)
		{
			var before = sut.Scroller.VerticalOffset;
			mouse.WheelDown();
			// On a software-rendered device the tick can still be pending when the UI first goes idle; wait for it to
			// start moving, then let it settle. A snap-back still fails below, since the settled offset is compared.
			await TestServices.WindowHelper.WaitFor(() => sut.Scroller.VerticalOffset > before + 0.5, timeoutMS: 5000,
				message: $"Single wheel-down tick #{i + 1} on multi-template content never moved the offset from {before:F2}.");
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			var after = sut.Scroller.VerticalOffset;
			offsetsAfterEachTick.Add(after);

			(after - before).Should().BeGreaterThan(0.5,
				$"Single wheel-down tick #{i + 1} on multi-template content must advance the offset, "
				+ $"but went from {before:F2} to {after:F2}. "
				+ $"All recorded offsets: [{string.Join(", ", offsetsAfterEachTick.Select(o => o.ToString("F2")))}].");
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_SlowWheelOnMultiTemplate_Then_ItemsDoNotJumpInIRLocalSpace()
	{
		// Stronger reproducer for the "jumps while scrolling slowly" symptom: tracks each
		// realized item's IR-local position across a sequence of wheel ticks. The user-reported
		// flicker is *items repositioning within the IR even though the user's VerticalOffset
		// advances monotonically* — caused by StackLayout.GetExtent recomputing extent.X
		// (layout origin Y) as the running-average element size shifts when items enter/leave
		// the 100-slot estimation buffer. The relevant invariant: a single item's IR-local Y
		// must not change between consecutive measures unless the user actually scrolled past
		// the item entirely.
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		await LoadAsync(sut);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		var bounds = sut.Scroller.GetAbsoluteBounds();
		mouse.MoveTo(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
		await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

		// For each item index we've ever seen, record its first-observed IR-local Y. Subsequent
		// observations must match (within 0.5 px) or we have a layout-origin shift between
		// measures, which the user observes as visible item jumping.
		var firstObservedY = new Dictionary<int, double>();
		var report = new List<string>();

		void Snapshot(int tickIndex)
		{
			for (var i = 0; i < sut.Source.Count; i++)
			{
				if (sut.Repeater.TryGetElement(i) is not FrameworkElement fe || fe.ActualHeight <= 0)
				{
					continue;
				}
				// IR-local Y, which is what the layout origin produces; converting via TransformToVisual(Repeater)
				// keeps the comparison platform-agnostic.
				var y = fe.TransformToVisual(sut.Repeater).TransformPoint(new Point(0, 0)).Y;
				if (firstObservedY.TryGetValue(i, out var prevY))
				{
					if (Math.Abs(prevY - y) > 0.5)
					{
						report.Add($"tick #{tickIndex}: item[{i}] IR-local Y changed from {prevY:F2} to {y:F2}");
					}
				}
				else
				{
					firstObservedY[i] = y;
				}
			}
		}

		Snapshot(tickIndex: 0);
		const int Ticks = 8;
		for (var i = 0; i < Ticks; i++)
		{
			mouse.WheelDown();
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			Snapshot(tickIndex: i + 1);
		}

		// Report-driven assertion: build a single error message containing every observed item
		// jump so a failure points at the exact items + values that moved.
		report.Should().BeEmpty(
			"No item should change its IR-local Y between successive wheel ticks (the user perceives that as the list jumping). "
			+ $"Captured discrepancies:{Environment.NewLine}{string.Join(Environment.NewLine, report)}");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrollingForward_Then_ExtentOriginRemainsStable()
	{
#if HAS_UNO
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		try
		{
			await LoadAsync(sut);

			var state = GetStackLayoutState(sut.Repeater);
			var initialOrigin = state._lastReportedExtentMajorStart;
			double.IsNaN(initialOrigin).Should().BeFalse();

			for (var targetOffset = 200.0; targetOffset <= 1600.0; targetOffset += 200.0)
			{
				sut.Scroller.ChangeView(null, targetOffset, null, disableAnimation: true);
				await TestServices.WindowHelper.WaitForIdle();
				sut.Repeater.UpdateLayout();
				await TestServices.WindowHelper.WaitForIdle();

				state._lastReportedExtentMajorStart.Should().BeApproximately(
					initialOrigin,
					OffsetTolerance,
					$"forward scrolling to {targetOffset:F0} must not shift the StackLayout extent origin");
			}
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
#else
		Assert.Inconclusive("Uno-specific extent-origin state is unavailable on native WinUI.");
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemsSourceReplaced_Then_ExtentOriginIsReset()
	{
#if HAS_UNO
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		await LoadAsync(sut);
		await ScrollInStepsAsync(sut, 1200);

		var state = GetStackLayoutState(sut.Repeater);
		double.IsNaN(state._lastReportedExtentMajorStart).Should().BeFalse();

		var replacement = new ObservableCollection<ItemModel>(
			Enumerable.Range(0, 150)
				.Select(i => new ItemModel(1000 + i, 48, ColorForIndex(i))));
		sut.Repeater.ItemsSource = replacement;

		double.IsNaN(state._lastReportedExtentMajorStart).Should().BeTrue(
			"source replacement raises Reset and must invalidate the origin derived from the old item sizes");

		sut.Scroller.ChangeView(null, 0, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();
		sut.Repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		double.IsNaN(state._lastReportedExtentMajorStart).Should().BeFalse(
			"the replacement source must establish a new origin during its first layout");
		var first = sut.Repeater.TryGetElement(0) as FrameworkElement;
		first.Should().NotBeNull();
		first!.TransformToVisual(sut.Scroller).TransformPoint(new Point(0, 0)).Y
			.Should().BeApproximately(0, OffsetTolerance);
#else
		Assert.Inconclusive("Uno-specific extent-origin state is unavailable on native WinUI.");
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26406")]
	// The held extent origin and exact extent/offset values such as 3516/1120 are Uno-specific.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemsAboveViewportAreRemoved_Then_ExtentShrinksAndScrollOffsetReanchors()
	{
		var source = new ObservableCollection<string>(Enumerable.Range(0, 100).Select(i => $"I{i}"));
		var template = (DataTemplate)XamlReader.Load(
			"""
			<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<Border Height="40"><TextBlock Text="{Binding}" /></Border>
			</DataTemplate>
			""");
		var repeater = new ItemsRepeater
		{
			ItemsSource = source,
			Layout = new StackLayout { Spacing = 4 },
			ItemTemplate = template,
		};
		var scroller = new ScrollViewer
		{
			Width = 300,
			Height = 300,
			Content = repeater,
		};

		try
		{
			TestServices.WindowHelper.WindowContent = scroller;
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForLoaded(repeater);

			scroller.ChangeView(null, 2000, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();

			scroller.VerticalOffset.Should().BeApproximately(2000, OffsetTolerance);
			scroller.ExtentHeight.Should().BeApproximately(4396, OffsetTolerance);

			for (var i = 0; i < 20; i++)
			{
				source.RemoveAt(0);
			}

			repeater.UpdateLayout();
			await TestServices.WindowHelper.WaitForIdle();

			scroller.ExtentHeight.Should().BeApproximately(3516, OffsetTolerance,
				"removing twenty 44-pixel items must shrink the extent by 880 pixels");
			repeater.ActualHeight.Should().BeApproximately(3516, OffsetTolerance);
			scroller.VerticalOffset.Should().BeApproximately(1120, OffsetTolerance,
				"the item anchored at the viewport top must remain visually stable after the extent shrinks");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23041")]
	// The held extent origin is Uno-specific.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemsAppendedMidScroll_Then_RealizedItemsKeepRepeaterLocalY()
	{
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		try
		{
			await LoadAsync(sut);
			await ScrollInStepsAsync(sut, 2400);

			var before = CaptureRealizedRepeaterLocalY(sut);

			var nextId = sut.Source.Count;
			for (var i = 0; i < 20; i++)
			{
				sut.Source.Add(new ItemModel(nextId + i, i % 4 == 0 ? 180 : 48, ColorForIndex(nextId + i)));
			}

			sut.Repeater.UpdateLayout();
			await TestServices.WindowHelper.WaitForIdle();

			AssertRealizedItemsKeepRepeaterLocalY(sut, before, "appending past the end");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23041")]
	// The held extent origin is Uno-specific.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemAboveViewportIsReplacedMidScroll_Then_RealizedItemsKeepRepeaterLocalY()
	{
		var sut = CreateHighVarianceSut(itemCount: 200, viewport: new Size(300, 600));
		try
		{
			await LoadAsync(sut);
			await ScrollInStepsAsync(sut, 2400);

			var before = CaptureRealizedRepeaterLocalY(sut);
			var replaced = sut.Source[0];
			sut.Source[0] = new ItemModel(1000, replaced.Height, ColorForIndex(1000));

			sut.Repeater.UpdateLayout();
			await TestServices.WindowHelper.WaitForIdle();

			AssertRealizedItemsKeepRepeaterLocalY(sut, before, "replacing an item above the viewport");
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_OrientationChanges_Then_ExtentOriginUsesNewConfiguration()
	{
#if HAS_UNO
		var sut = CreateOrientationChangeSut(itemCount: 150, viewport: new Size(400, 400));
		await LoadAsync(sut);
		await ScrollInStepsAsync(sut, 1200);

		var layout = (StackLayout)sut.Repeater.Layout;
		var state = GetStackLayoutState(sut.Repeater);
		state._extentOriginVersion
			.Should().Be(layout.ExtentOriginVersion);

		layout.Orientation = Orientation.Horizontal;
		state._extentOriginVersion
			.Should().NotBe(layout.ExtentOriginVersion,
				"changing the major axis must invalidate the origin calculated for the previous axis");

		sut.Scroller.ChangeView(1200, 0, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();
		sut.Repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		state._extentOriginVersion
			.Should().Be(layout.ExtentOriginVersion);
		AssertNoOverlapHorizontal(sut);
		foreach (var child in EnumerateRepeaterChildren(sut.Repeater).Where(child => child.ActualWidth > 0))
		{
			double.IsFinite(child.ActualOffset.X).Should().BeTrue();
		}
#else
		Assert.Inconclusive("Uno-specific extent-origin state is unavailable on native WinUI.");
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_LayoutStateReusedForNewContext_Then_ExtentOriginIsReset()
	{
#if HAS_UNO
		var sharedState = new StackLayoutState();
		var sharedLayout = new StackLayout();
		var first = CreateSutWithLayoutState(
			Enumerable.Range(0, 150)
				.Select(i => new ItemModel(i, MixedTemplateHeight(i), ColorForIndex(i)))
				.ToArray(),
			new Size(360, 600),
			sharedLayout,
			sharedState);

		try
		{
			await LoadAsync(first);
			await ScrollInStepsAsync(first, 1200);
			double.IsNaN(sharedState._lastReportedExtentMajorStart).Should().BeFalse();

			first.Repeater.Layout = new StackLayout();
			double.IsNaN(sharedState._lastReportedExtentMajorStart).Should().BeTrue(
				"detaching a layout must invalidate origin state tied to its old context");

			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();

			var second = CreateSutWithLayoutState(
				Enumerable.Range(0, 150)
					.Select(i => new ItemModel(1000 + i, 48, ColorForIndex(i)))
					.ToArray(),
				new Size(360, 600),
				sharedLayout,
				sharedState);
			await LoadAsync(second);

			double.IsNaN(sharedState._lastReportedExtentMajorStart).Should().BeFalse(
				"the reused state must establish an origin for the new context");
			var firstElement = second.Repeater.TryGetElement(0) as FrameworkElement;
			firstElement.Should().NotBeNull();
			firstElement!.TransformToVisual(second.Scroller).TransformPoint(new Point(0, 0)).Y
				.Should().BeApproximately(0, OffsetTolerance);
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
#else
		Assert.Inconclusive("Uno-specific extent-origin state is unavailable on native WinUI.");
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrollBarThumbDragged_Then_OffsetTracksRequestMonotonically()
	{
		// Reproduces the "scrollbar drag becomes unresponsive" symptom reported on the studio.live
		// multi-template subagent markdown UI. The scrollbar drag fires Scroll events with the
		// requested offset; the ScrollViewer must apply each in order without snapping back.
		// We simulate the drag at the SCV level by firing the same ChangeViewCore the
		// scrollbar drag handler uses (line 1254 of ScrollViewer.cs), incrementing the offset by
		// small steps the way the user moves the thumb pixel-by-pixel.
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		await LoadAsync(sut);

		// Simulate progressive scrollbar-thumb drag down by 20 px each step (typical thumb tick).
		// The scrollbar drag handler in ScrollViewer.OnVerticalScrollBarScrolled calls
		// ChangeViewCore with `immediate=true` (matching the e.NewValue branch). Each request
		// must land at the requested offset — not snap back to the previous one or skip ahead.
		const int Steps = 20;
		const double Step = 20.0;
		var observed = new List<double> { sut.Scroller.VerticalOffset };
		for (var i = 1; i <= Steps; i++)
		{
			var target = i * Step;
			sut.Scroller.ChangeView(null, target, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();
			observed.Add(sut.Scroller.VerticalOffset);
			(observed[i] - observed[i - 1]).Should().BeGreaterThan(0.5,
				$"Scrollbar drag step #{i} (requested {target:F2}) must advance the offset from "
				+ $"{observed[i - 1]:F2}, but landed at {observed[i]:F2} — the user perceives this as "
				+ $"the scrollbar 'becoming unresponsive'. "
				+ $"All recorded offsets: [{string.Join(", ", observed.Select(o => o.ToString("F2")))}].");
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ProgrammaticScrollArmsIntent_Then_ThumbDragHolds()
	{
#if HAS_UNO
		// Regression guard for the Skia "thumb scrolling does nothing after a programmatic scroll" bug.
		//
		// A programmatic ScrollToVerticalOffset arms an "offset intent" that the post-layout
		// RecomputeOffsetsFromIntent keeps re-applying (clamped to the current ScrollableHeight) on
		// every arrange. The scrollbar thumb-drag path (OnVerticalScrollBarScrolled -> ChangeViewCore)
		// used to neither clear nor update that intent, so each thumb drag was instantly snapped back
		// to the stale programmatic offset on the very next layout pass — the thumb appeared dead once
		// any programmatic scroll had run.
		//
		// Unlike When_ScrollBarThumbDragged_..., this (a) arms an intent first and (b) drives the REAL
		// OnVerticalScrollBarScrolled handler (not ChangeView, which arms the intent itself and so
		// masks the bug). Both conditions are required to reproduce it.
		var sut = CreateMixedTemplateSut(itemCount: 150, viewport: new Size(360, 600));
		await LoadAsync(sut);

		var scrollable = sut.Scroller.ScrollableHeight;
		scrollable.Should().BeGreaterThan(400,
			"the SUT must be tall enough that the armed intent and the thumb target are clearly distinct offsets.");

		// The 0.7x/0.1x targets vs the 0.5x/0.3x thresholds are NOT a loose tolerance on a single value:
		// they are regime markers. This is virtualized mixed-height content (no snap points), so
		// ScrollableHeight is a running-average ESTIMATE that shifts as items realize/dematerialize, and
		// RecomputeOffsetsFromIntent re-clamps the offset to that moving height every layout pass — the
		// landed offset drifts off the request. The bug snaps back to ~armedIntent (0.7x); the fix holds
		// near the drag target (0.1x). Asserting "> 0.5x then < 0.3x" cleanly separates "held" from
		// "snapped back"; the 0.3x..0.5x gap is a deliberate dead-zone so estimation drift can't flip the
		// result. Pinning exact offsets here would be flaky, not stricter.

		// 1. Programmatic scroll down (the repro does this in OnLoaded). Arms _verticalOffsetIntent.
		var armedIntent = scrollable * 0.7;
		sut.Scroller.ScrollToVerticalOffset(armedIntent);
		await TestServices.WindowHelper.WaitForIdle();
		sut.Scroller.VerticalOffset.Should().BeGreaterThan(scrollable * 0.5,
			"the programmatic scroll must land clearly in the lower half before the drag.");

		// 2. User drags the thumb UP to a much smaller offset. This goes through the real scrollbar
		//    handler with ThumbTrack (immediate, no animation) — the exact path that regressed.
		//    The sender is the vertical ScrollBar, matching the production wiring
		//    (_verticalScrollbar.Scroll += OnVerticalScrollBarScrolled).
		var verticalScrollBar = sut.Scroller.ElementVerticalScrollBar;
		verticalScrollBar.Should().NotBeNull("the vertical scrollbar must be materialized to drive its Scroll handler.");

		var draggedTo = scrollable * 0.1;
		sut.Scroller.OnVerticalScrollBarScrolled(
			verticalScrollBar,
			new Microsoft.UI.Xaml.Controls.Primitives.ScrollEventArgs
			{
				ScrollEventType = Microsoft.UI.Xaml.Controls.Primitives.ScrollEventType.ThumbTrack,
				NewValue = draggedTo,
			});

		// 3. Force the layout pass that runs RecomputeOffsetsFromIntent. Before the fix this snapped
		//    the offset straight back to armedIntent; after the fix the intent tracks the drag request.
		sut.Scroller.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		sut.Scroller.VerticalOffset.Should().BeLessThan(scrollable * 0.3,
			$"the thumb drag to {draggedTo:F2} must hold instead of snapping back to the stale "
			+ $"programmatic intent {armedIntent:F2}. Observed VerticalOffset={sut.Scroller.VerticalOffset:F2}.");
#else
		Assert.Inconclusive("not applicable for winappsdk: no backdoor available");
#endif
	}

	// WinUI puts the whole thumb drag in an "intermediate view changed mode" (ScrollViewer_Partial.cpp,
	// HandleVerticalScroll / HandleHorizontalScroll): every ThumbTrack raises ViewChanged(IsIntermediate=true),
	// and EndScroll raises the final, non-intermediate one even though the offset doesn't move.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(Orientation.Vertical)]
	[DataRow(Orientation.Horizontal)]
	public async Task When_ScrollBarThumbDragged_Then_ViewChangedIsIntermediateUntilRelease(Orientation orientation)
	{
#if HAS_UNO
		using var cleanup = UITestHelper.ResetWindowContent();
		var scroller = await LoadThumbDragSutAsync(new Border { Width = 2000, Height = 2000 });
		var intermediateFlags = new List<bool>();
		scroller.ViewChanged += (_, e) => intermediateFlags.Add(e.IsIntermediate);

		for (var i = 1; i <= 5; i++)
		{
			RaiseScroll(scroller, orientation, ScrollEventType.ThumbTrack, i * 20.0);
			await TestServices.WindowHelper.WaitForIdle();
		}

		intermediateFlags.Should().Equal(new[] { true, true, true, true, true },
			"each of the 5 ThumbTrack ticks must raise exactly one intermediate ViewChanged");

		intermediateFlags.Clear();
		// ScrollBar raises EndScroll with its current Value, i.e. the last ThumbTrack value.
		RaiseScroll(scroller, orientation, ScrollEventType.EndScroll, 100.0);
		await TestServices.WindowHelper.WaitForIdle();

		intermediateFlags.Should().Equal(new[] { false },
			"releasing the thumb (EndScroll) must raise exactly one final, non-intermediate ViewChanged");
		GetOffset(scroller, orientation).Should().BeApproximately(100.0, 0.5, "EndScroll must not move the offset");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(Orientation.Vertical)]
	[DataRow(Orientation.Horizontal)]
	public async Task When_ScrollBarThumbDragged_With_SnapPoints_Then_SnapsOnce_On_Release(Orientation orientation)
	{
#if HAS_UNO
		using var cleanup = UITestHelper.ResetWindowContent();
		var panel = new StackPanel { Orientation = orientation };
		for (var i = 0; i < 20; i++)
		{
			panel.Children.Add(new Border { Width = 100, Height = 100 });
		}

		var scroller = await LoadThumbDragSutAsync(panel);
		scroller.VerticalSnapPointsType = SnapPointsType.Mandatory;
		scroller.HorizontalSnapPointsType = SnapPointsType.Mandatory;
		await TestServices.WindowHelper.WaitForIdle();

		var intermediateFlags = new List<bool>();
		scroller.ViewChanged += (_, e) => intermediateFlags.Add(e.IsIntermediate);

		for (var i = 1; i <= 4; i++)
		{
			RaiseScroll(scroller, orientation, ScrollEventType.ThumbTrack, i * 20.0);
			await TestServices.WindowHelper.WaitForIdle();

			GetOffset(scroller, orientation).Should().BeApproximately(i * 20.0, 0.5, "the content must follow the thumb during the drag");
		}

		RaiseScroll(scroller, orientation, ScrollEventType.EndScroll, 80.0);
		await TestServices.WindowHelper.WaitForIdle();
		// Also cover the delayed snapping, which must have nothing left to do.
		await Task.Delay(Uno.UI.FeatureConfiguration.ScrollViewer.SnapDelay + TimeSpan.FromMilliseconds(200));
		await TestServices.WindowHelper.WaitForIdle();

		GetOffset(scroller, orientation).Should().BeApproximately(100.0, 0.5, "releasing the thumb must snap to the closest snap point");
		intermediateFlags.Count(f => !f).Should().Be(1, "the release must raise a single non-intermediate ViewChanged");
		intermediateFlags[^1].Should().BeFalse("the non-intermediate ViewChanged must close the sequence");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_ScrollBar_Detached_During_ThumbDrag_Then_Later_ViewChanged_Is_Not_Intermediate(bool swapTemplate)
	{
#if HAS_UNO
		using var cleanup = UITestHelper.ResetWindowContent();
		var scroller = await LoadThumbDragSutAsync(new Border { Width = 2000, Height = 2000 });
		RaiseScroll(scroller, Orientation.Vertical, ScrollEventType.ThumbTrack, 20.0);
		await TestServices.WindowHelper.WaitForIdle();

		// Either way the ScrollViewer detaches from the ScrollBar, so its EndScroll never comes.
		if (swapTemplate)
		{
			var template = scroller.Template;
			scroller.Template = null;
			await TestServices.WindowHelper.WaitForIdle();
			scroller.Template = template;
			await TestServices.WindowHelper.WaitForIdle();
		}
		else
		{
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			await UITestHelper.Load(scroller);
		}

		var intermediateFlags = new List<bool>();
		scroller.ViewChanged += (_, e) => intermediateFlags.Add(e.IsIntermediate);
		scroller.ChangeView(null, 200, null, disableAnimation: true);
		await TestServices.WindowHelper.WaitForIdle();

		intermediateFlags.Should().NotBeEmpty();
		intermediateFlags.Should().OnlyContain(f => !f, "the interrupted thumb drag is over");
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ScrollBarThumbDragged_Before_Delayed_Snap_Then_Content_Stays_Under_Thumb()
	{
#if HAS_UNO
		using var cleanup = UITestHelper.ResetWindowContent();
		var panel = new StackPanel();
		for (var i = 0; i < 20; i++)
		{
			panel.Children.Add(new Border { Width = 100, Height = 100 });
		}

		var scroller = await LoadThumbDragSutAsync(panel);
		scroller.VerticalSnapPointsType = SnapPointsType.Mandatory;
		await TestServices.WindowHelper.WaitForIdle();

		// Arms the delayed snapping, which is still pending when the drag starts.
		scroller.ChangeView(null, 100, null, disableAnimation: true);
		RaiseScroll(scroller, Orientation.Vertical, ScrollEventType.ThumbTrack, 340.0);
		await Task.Delay(Uno.UI.FeatureConfiguration.ScrollViewer.SnapDelay + TimeSpan.FromMilliseconds(500));
		await TestServices.WindowHelper.WaitForIdle();

		scroller.VerticalOffset.Should().BeApproximately(340.0, 0.5, "a snap scheduled before the drag must not move the content away from the thumb");
#else
		await Task.CompletedTask;
#endif
	}

#if HAS_UNO
	private static async Task<ScrollViewer> LoadThumbDragSutAsync(FrameworkElement content)
	{
		ScrollViewer scroller = new()
		{
			Width = 300,
			Height = 300,
			HorizontalScrollMode = ScrollMode.Enabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
			VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
			Content = content,
		};
		await UITestHelper.Load(scroller);

		return scroller;
	}

	private static void RaiseScroll(ScrollViewer scroller, Orientation orientation, ScrollEventType type, double value)
	{
		ScrollEventArgs args = new() { ScrollEventType = type, NewValue = value };
		if (orientation == Orientation.Vertical)
		{
			scroller.OnVerticalScrollBarScrolled(scroller, args);
		}
		else
		{
			scroller.OnHorizontalScrollBarScrolled(scroller, args);
		}
	}

	private static double GetOffset(ScrollViewer scroller, Orientation orientation)
		=> orientation == Orientation.Vertical ? scroller.VerticalOffset : scroller.HorizontalOffset;
#endif

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_EffectiveViewportShiftIsSubPixel_Then_MeasureIsSkipped()
	{
#if HAS_UNO
		using var cleanup = UITestHelper.ResetWindowContent();
		// Parity guard: the repeater port on master already has this tolerance.
		// WinUI tolerates viewport jitter below 0.01px (ViewportManager.cpp,
		// UpdateViewport's roundingTolerance) so a fractional scroll tick doesn't re-measure the
		// whole repeater. Drives ItemsRepeater.RaiseEffectiveViewportChanged directly so the test
		// doesn't depend on the compositor producing an exact sub-pixel viewport.
		var items = Enumerable.Range(0, 50).Select(i => new ItemModel(i, 40, ColorForIndex(i))).ToArray();
		var source = new ObservableCollection<ItemModel>(items);
		var layout = new CountingStackLayout { Orientation = Orientation.Vertical };
		var template = (DataTemplate)XamlReader.Load(ItemTemplateXaml);

		ItemsRepeater repeater = new()
		{
			ItemsSource = source,
			Layout = layout,
			ItemTemplate = template,
			// Cache buffer growth (ViewportManager.RegisterCacheBuildWork) schedules its own
			// idle-driven InvalidateMeasure calls independent of viewport changes; disabling it keeps
			// the measure count in this test attributable only to the viewport deltas under test.
			HorizontalCacheLength = 0,
			VerticalCacheLength = 0,
		};

		ScrollViewer scroller = new()
		{
			Width = 300,
			Height = 600,
			Content = repeater,
		};

		var sut = new SutHandle(scroller, repeater, source);
		await LoadAsync(sut);

		// Seed a known viewport so the deltas below are measured from a fixed starting point.
		repeater.RaiseEffectiveViewportChanged(new EffectiveViewportChangedEventArgs(new Rect(0, 0, 300, 600)));
		repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();
		var countAfterSeed = layout.MeasureCount;

		// Sub-tolerance shift (0.005 < the 0.01 rounding tolerance) must not invalidate measure.
		repeater.RaiseEffectiveViewportChanged(new EffectiveViewportChangedEventArgs(new Rect(0, 0.005, 300, 600)));
		repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		layout.MeasureCount.Should().Be(countAfterSeed,
			"a viewport shift below the 0.01px rounding tolerance must not invalidate measure (WinUI parity)");

		// A real shift must still invalidate measure.
		repeater.RaiseEffectiveViewportChanged(new EffectiveViewportChangedEventArgs(new Rect(0, 5, 300, 600)));
		repeater.UpdateLayout();
		await TestServices.WindowHelper.WaitForIdle();

		layout.MeasureCount.Should().BeGreaterThan(countAfterSeed,
			"a real viewport shift must still invalidate measure");
#else
		Assert.Inconclusive("not applicable for winappsdk: no backdoor available");
#endif
	}

	// ----- helpers -----

	// Mixed-template sample SUT: mimics the studio.live multi-template subagent markdown UI's
	// shape — 5 template types of varying heights cycling through 13 indices. Used by the
	// small-wheel and scrollbar-drag regression tests.
	private static SutHandle CreateMixedTemplateSut(int itemCount, Size viewport)
	{
		var items = Enumerable.Range(0, itemCount)
			.Select(i => new ItemModel(i, MixedTemplateHeight(i), ColorForIndex(i)))
			.ToArray();
		return CreateSut(items, viewport);
	}

	private static double MixedTemplateHeight(int index) => (index % 13) switch
	{
		0 or 1 or 3 or 4 or 6 or 8 or 10 or 11 => 32,  // StatusRow
		2 or 9 => 120,                                  // ContentCard
		5 => 200,                                       // DetailSection
		7 => 80,                                        // InputBubble
		12 => 60,                                       // Banner
		_ => 32,
	};

	private static SutHandle CreateHighVarianceSut(int itemCount, Size viewport)
	{
		var items = Enumerable.Range(0, itemCount)
			.Select(i => new ItemModel(i, (i % 10 == 3) ? 1200 : 40, ColorForIndex(i)))
			.ToArray();
		return CreateSut(items, viewport);
	}

	private static SutHandle CreateHighVarianceHorizontalSut(int itemCount, Size viewport)
	{
		var items = Enumerable.Range(0, itemCount)
			.Select(i => new ItemModel(i, (i % 10 == 3) ? 1200 : 40, ColorForIndex(i)))
			.ToArray();

		var source = new ObservableCollection<ItemModel>(items);
		var template = (DataTemplate)XamlReader.Load(ItemTemplateHorizontalXaml);

		ItemsRepeater repeater = new()
		{
			ItemsSource = source,
			Layout = new StackLayout { Orientation = Orientation.Horizontal },
			ItemTemplate = template,
			// Horizontal mirror of the chat-style layout anchored to the trailing edge.
			HorizontalAlignment = HorizontalAlignment.Right,
		};

		ScrollViewer scroller = new()
		{
			Width = viewport.Width,
			Height = viewport.Height,
			Content = repeater,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
		};

		return new SutHandle(scroller, repeater, source);
	}

	private static SutHandle CreateOrientationChangeSut(int itemCount, Size viewport)
	{
		var source = new ObservableCollection<ItemModel>(
			Enumerable.Range(0, itemCount)
				.Select(i => new ItemModel(i, MixedTemplateHeight(i), ColorForIndex(i))));
		var template = (DataTemplate)XamlReader.Load(ItemTemplateSquareXaml);

		ItemsRepeater repeater = new()
		{
			ItemsSource = source,
			Layout = new StackLayout { Orientation = Orientation.Vertical },
			ItemTemplate = template,
		};

		ScrollViewer scroller = new()
		{
			Width = viewport.Width,
			Height = viewport.Height,
			Content = repeater,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Visible,
			VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
		};

		return new SutHandle(scroller, repeater, source);
	}

#if HAS_UNO
	private static SutHandle CreateSutWithLayoutState(
		IReadOnlyList<ItemModel> items,
		Size viewport,
		StackLayout layout,
		StackLayoutState layoutState)
	{
		var source = new ObservableCollection<ItemModel>(items);
		var template = (DataTemplate)XamlReader.Load(ItemTemplateXaml);
		var repeater = new ItemsRepeater
		{
			LayoutState = layoutState,
			Layout = layout,
			ItemsSource = source,
			ItemTemplate = template,
			VerticalAlignment = VerticalAlignment.Bottom,
		};
		var scroller = new ScrollViewer
		{
			Width = viewport.Width,
			Height = viewport.Height,
			Content = repeater,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
		};

		return new SutHandle(scroller, repeater, source);
	}

	private static StackLayoutState GetStackLayoutState(ItemsRepeater repeater)
	{
		var state = repeater.LayoutState as StackLayoutState;
		state.Should().NotBeNull();
		return state!;
	}
#endif

	private static SutHandle CreateSut(IReadOnlyList<ItemModel> items, Size viewport)
	{
		var source = new ObservableCollection<ItemModel>(items);

		var template = (DataTemplate)XamlReader.Load(ItemTemplateXaml);

		ItemsRepeater repeater = new()
		{
			ItemsSource = source,
			Layout = new StackLayout { Orientation = Orientation.Vertical },
			ItemTemplate = template,
			// Matches the chat-style layout that triggers the real-world bug: when short content
			// is anchored to the bottom, the realization window evolution during scroll-up is what
			// exercises the StackLayout.GetExtent clamp path.
			VerticalAlignment = VerticalAlignment.Bottom,
		};

		ScrollViewer scroller = new()
		{
			Width = viewport.Width,
			Height = viewport.Height,
			Content = repeater,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
		};

		return new SutHandle(scroller, repeater, source);
	}

	private static async Task LoadAsync(SutHandle sut)
	{
		TestServices.WindowHelper.WindowContent = sut.Scroller;
		await TestServices.WindowHelper.WaitForIdle();
		await TestServices.WindowHelper.WaitForLoaded(sut.Repeater);
		await TestServices.WindowHelper.WaitForIdle();
	}

	private static async Task ScrollInStepsAsync(SutHandle sut, double targetOffset, int steps = 6)
	{
		var current = sut.Scroller.VerticalOffset;
		for (var i = 1; i <= steps; i++)
		{
			var next = current + (targetOffset - current) * i / steps;
			sut.Scroller.ChangeView(null, next, null, disableAnimation: true);
			await TestServices.WindowHelper.WaitForIdle();
			sut.Repeater.UpdateLayout();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	private static (int Id, double Y)[] CaptureRealizedRepeaterLocalY(SutHandle sut)
	{
		var realized = EnumerateRepeaterChildren(sut.Repeater)
			.Where(child => child.DataContext is ItemModel && child.ActualHeight > 0 && child.ActualOffset.Y > RecycledElementOffsetYThreshold)
			.Select(child =>
			{
				var item = (ItemModel)child.DataContext;
				return (item.Id, Y: child.TransformToVisual(sut.Repeater).TransformPoint(new Point(0, 0)).Y);
			})
			.ToArray();
		realized.Should().NotBeEmpty("scrolling to the middle of the list must leave realized items to observe");
		return realized;
	}

	private static void AssertRealizedItemsKeepRepeaterLocalY(
		SutHandle sut,
		(int Id, double Y)[] before,
		string changeDescription)
	{
		foreach (var beforeItem in before)
		{
			var element = EnumerateRepeaterChildren(sut.Repeater)
				.FirstOrDefault(child => child.DataContext is ItemModel item && item.Id == beforeItem.Id);
			element.Should().NotBeNull($"item {beforeItem.Id} must remain realized after {changeDescription}");

			var afterY = element!.TransformToVisual(sut.Repeater).TransformPoint(new Point(0, 0)).Y;
			afterY.Should().BeApproximately(beforeItem.Y, OffsetTolerance,
				$"{changeDescription} must not release the held extent origin and move realized item {beforeItem.Id}");
		}
	}

	private static IEnumerable<FrameworkElement> EnumerateRepeaterChildren(ItemsRepeater repeater)
	{
		// Enumerate via VisualTreeHelper (captures all rendered children) AND TryGetElement
		// (captures materialized-but-possibly-recycled elements). Deduplicate by reference.
		var seen = new HashSet<FrameworkElement>();
		var vtCount = VisualTreeHelper.GetChildrenCount(repeater);
		for (var i = 0; i < vtCount; i++)
		{
			if (VisualTreeHelper.GetChild(repeater, i) is FrameworkElement fe && seen.Add(fe))
			{
				yield return fe;
			}
		}
		if (repeater.ItemsSource is System.Collections.IList list)
		{
			for (var i = 0; i < list.Count; i++)
			{
				if (repeater.TryGetElement(i) is FrameworkElement fe && seen.Add(fe))
				{
					yield return fe;
				}
			}
		}
	}

	private static FrameworkElement? FindMaterializedElementForIndex(SutHandle sut, int index)
	{
		var targetId = sut.Source[index].Id;
		return EnumerateRepeaterChildren(sut.Repeater)
			.FirstOrDefault(c => c.DataContext is ItemModel m && m.Id == targetId);
	}

	private static void AssertNoOverlap(SutHandle sut)
	{
		// ItemsRepeater parks recycled/unrealized elements at large negative offsets (Y ≈ -10000)
		// as a hide trick. Filter those out before checking overlap.
		var laidOut = EnumerateRepeaterChildren(sut.Repeater)
			.Where(c => c.ActualHeight > 0 && c.ActualOffset.Y > -1000)
			.Select(c => (Top: c.ActualOffset.Y, Bottom: c.ActualOffset.Y + c.ActualHeight))
			.OrderBy(t => t.Top)
			.ToArray();

		for (var i = 1; i < laidOut.Length; i++)
		{
			var prev = laidOut[i - 1];
			var curr = laidOut[i];
			(curr.Top - prev.Bottom).Should().BeGreaterThanOrEqualTo(-OverlapTolerance,
				$"Items must not overlap, but item@{curr.Top:F2} overlaps previous item bottom@{prev.Bottom:F2}");
		}
	}

	private static void AssertNoOverlapHorizontal(SutHandle sut)
	{
		var laidOut = EnumerateRepeaterChildren(sut.Repeater)
			.Where(c => c.ActualWidth > 0 && c.ActualOffset.X > -1000)
			.Select(c => (Left: c.ActualOffset.X, Right: c.ActualOffset.X + c.ActualWidth))
			.OrderBy(t => t.Left)
			.ToArray();

		for (var i = 1; i < laidOut.Length; i++)
		{
			var prev = laidOut[i - 1];
			var curr = laidOut[i];
			(curr.Left - prev.Right).Should().BeGreaterThanOrEqualTo(-OverlapTolerance,
				$"Items must not overlap, but item@{curr.Left:F2} overlaps previous item right@{prev.Right:F2}");
		}
	}

	private static void AssertAllMaterializedChildrenHaveFiniteOffsets(SutHandle sut)
	{
		foreach (var child in EnumerateRepeaterChildren(sut.Repeater))
		{
			if (child.ActualHeight <= 0)
			{
				continue;
			}

			double.IsFinite(child.ActualOffset.Y).Should().BeTrue(
				"Materialized child must have a finite Y offset");
			double.IsNaN(child.ActualHeight).Should().BeFalse(
				"Materialized child must have a finite height");
		}
	}

	private static Color ColorForIndex(int i)
	{
		var palette = new[]
		{
			Color.FromArgb(0xFF, 0xE5, 0x39, 0x35),
			Color.FromArgb(0xFF, 0xFB, 0x8C, 0x00),
			Color.FromArgb(0xFF, 0xFD, 0xD8, 0x35),
			Color.FromArgb(0xFF, 0x43, 0xA0, 0x47),
			Color.FromArgb(0xFF, 0x1E, 0x88, 0xE5),
			Color.FromArgb(0xFF, 0x5E, 0x35, 0xB1),
			Color.FromArgb(0xFF, 0xD8, 0x1B, 0x60),
		};
		return palette[i % palette.Length];
	}

	private sealed class ItemModel : INotifyPropertyChanged
	{
		private double _height;

		public ItemModel(int id, double height, Color background)
		{
			Id = id;
			_height = height;
			Background = new SolidColorBrush(background);
		}

		public int Id { get; }

		public Brush Background { get; }

		public double Height
		{
			get => _height;
			set
			{
				if (_height != value)
				{
					_height = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Height)));
				}
			}
		}

		public event PropertyChangedEventHandler? PropertyChanged;
	}

	private sealed record SutHandle(ScrollViewer Scroller, ItemsRepeater Repeater, ObservableCollection<ItemModel> Source);

#if HAS_UNO
	// Counts MeasureOverride calls so a test can assert a viewport change did (or didn't) trigger one.
	private sealed class CountingStackLayout : StackLayout
	{
		public int MeasureCount { get; private set; }

		protected internal override Size MeasureOverride(VirtualizingLayoutContext context, Size availableSize)
		{
			MeasureCount++;
			return base.MeasureOverride(context, availableSize);
		}
	}
#endif
}
