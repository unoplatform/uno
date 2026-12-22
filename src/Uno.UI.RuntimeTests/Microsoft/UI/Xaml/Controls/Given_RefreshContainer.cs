using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_RefreshContainer
	{
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Stretch_Child()
		{
			var grid = new Grid();
			var refreshContainer = new Microsoft.UI.Xaml.Controls.RefreshContainer();
			var child = new Border()
			{
				Background = new SolidColorBrush(Colors.Red),
				HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
				VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
			};
			var grandChild = new Border()
			{
				Background = new SolidColorBrush(Colors.Blue),
				Width = 10,
				Height = 10,
			};

			child.Child = grandChild;
			refreshContainer.Content = child;
			grid.Children.Add(refreshContainer);

			WindowHelper.WindowContent = grid;

			await WindowHelper.WaitForLoaded(grandChild);
			await WindowHelper.WaitForLoaded(refreshContainer);

			await WindowHelper.WaitForIdle();

			Assert.IsGreaterThan(50, child.ActualWidth);
			Assert.IsGreaterThan(50, child.ActualHeight);
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresFullWindow]
		public async Task When_Child_Empty_List()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var grid = new Grid() { Background = new SolidColorBrush(Colors.Red) };
			grid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
			grid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
			var leftStrip = new Border()
			{
				Background = new SolidColorBrush(Colors.Red),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Stretch
			};
			var rightStrip = new Border()
			{
				Background = new SolidColorBrush(Colors.Red),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Stretch
			};
			var refreshContainer = new Microsoft.UI.Xaml.Controls.RefreshContainer();
			var listView = new ListView();
			refreshContainer.Content = listView;
			refreshContainer.RefreshRequested += OnRefreshRequested;
			grid.Children.Add(refreshContainer);
			grid.Children.Add(leftStrip);
			grid.Children.Add(rightStrip);
			Grid.SetColumnSpan(refreshContainer, 3);
			Grid.SetColumn(leftStrip, 0);
			Grid.SetColumn(rightStrip, 2);

			// The left and right strip are in place to ensure they cover
			// the sides of refresh container, where the refresh indicator
			// would potentially show up in case it was not positioned
			// correctly in the middle.

			WindowHelper.WindowContent = grid;

			await WindowHelper.WaitForLoaded(grid);

			await WindowHelper.WaitForIdle();

			var screenshotBefore = await TakeScreenshot(grid);

			await WindowHelper.WaitForIdle();
			var screenshotBeforeVerify = await TakeScreenshot(grid);
			await ImageAssert.AreEqualAsync(screenshotBefore, screenshotBeforeVerify);

			Deferral deferral = null;
			refreshContainer.RequestRefresh();

			// The indicator animates in over a few frames: wait for it to show rather than for a fixed time, which a
			// slower renderer spreads over more than the 200 ms this used to allow.
			var animateIn = global::System.Diagnostics.Stopwatch.StartNew();
			RawBitmap screenshotAfter;
			do
			{
				await Task.Delay(100);
				screenshotAfter = await TakeScreenshot(grid);
			}
			while (animateIn.ElapsedMilliseconds < 5000 && await AreSame(screenshotBefore, screenshotAfter));
			await ImageAssert.AreNotEqualAsync(screenshotBefore, screenshotAfter);
			deferral.Complete();

			void OnRefreshRequested(
				Microsoft.UI.Xaml.Controls.RefreshContainer sender,
				Microsoft.UI.Xaml.Controls.RefreshRequestedEventArgs args)
			{
				deferral = args.GetDeferral(); // Keep refreshing
			}
		}

#if HAS_UNO
		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ListViewNestedAndSwipeUpAndDown_Then_ScrollList()
		{
			var sut = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = new ListView { ItemsSource = Enumerable.Range(0, 50).Select(i => new Border { Height = 50, Width = 100, Background = new SolidColorBrush(i % 2 is 0 ? Colors.Chartreuse : Colors.DeepPink) }) }
			};

			var rect = await UITestHelper.Load(sut);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			// The default ItemContainerTransitions include an EntranceThemeTransition, so the items fade in on load, as on WinUI.
			await AssertTopPixelEventually(sut, Colors.Chartreuse);

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));

			// Slowly swipe up (scroll down - no inertia).
			// Swipe past one 50px item: the distance travelled before the manipulation is recognized is
			// absorbed and never applied to the scroll (#20473), so a 50px swipe would fall short.
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y - 80),
				steps: 30,
				stepOffsetInMilliseconds: 16);

			await UITestHelper.WaitForIdle();

			await AssertTopPixelEventually(sut, Colors.DeepPink);

			// Slowly swipe down (scroll up - no inertia)
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y + 80),
				steps: 30,
				stepOffsetInMilliseconds: 16);

			await UITestHelper.WaitForIdle();

			await AssertTopPixelEventually(sut, Colors.Chartreuse);
		}

		// The content settles on the compositor after the gesture; on slow frames idle comes before the last frame.
		private static async Task AssertTopPixelEventually(FrameworkElement sut, Color expected)
		{
			var deadline = DateTime.UtcNow.AddSeconds(10);
			RawBitmap screenshot;
			while (true)
			{
				screenshot = await UITestHelper.ScreenShot(sut);
				if (screenshot.GetPixel(50, 1) == expected || DateTime.UtcNow > deadline)
				{
					break;
				}

				await Task.Delay(50);
			}

			ImageAssert.HasPixels(screenshot, ExpectedPixels.At(50, 1).Pixel(expected));
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ListViewNestedAndSwipeDown_Then_RefreshRequested()
		{
			var sut = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = new ListView { ItemsSource = Enumerable.Range(0, 50).Select(i => new Border { Height = 50, Width = 100, Background = new SolidColorBrush(i % 2 is 0 ? Colors.Chartreuse : Colors.DeepPink) }) }
			};

			var requested = 0;
			sut.RefreshRequested += (snd, e) =>
			{
				requested++;
				e.GetDeferral().Complete();
			};

			var rect = await UITestHelper.Load(sut);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));

			// Slowly swipe down (scroll up - no inertia).
			// Sampled at a realistic ~60Hz: RefreshInfoProviderImpl throttles InteractionRatioChanged to
			// one event in six, so a coarser drag does not produce enough samples for the visualizer to
			// observe the ratio crossing its execution ratio.
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y + 100),
				steps: 30,
				stepOffsetInMilliseconds: 16);

			await UITestHelper.WaitForIdle();

			Assert.AreEqual(1, requested);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ListViewNestedAndFlickDown_Then_RefreshRequested()
		{
			var sut = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = new ListView { ItemsSource = Enumerable.Range(0, 50).Select(i => new Border { Height = 50, Width = 100, Background = new SolidColorBrush(i % 2 is 0 ? Colors.Chartreuse : Colors.DeepPink) }) }
			};

			var requested = 0;
			sut.RefreshRequested += (snd, e) =>
			{
				requested++;
				e.GetDeferral().Complete();
			};

			var rect = await UITestHelper.Load(sut);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));

			// Fast swipe down (scroll up - with inertia)
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y + 200),
				steps: 1,
				stepOffsetInMilliseconds: 1);

			await UITestHelper.WaitForIdle();

			Assert.AreEqual(1, requested);
		}

		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#else
		[Ignore("This test is flaky on CI, see #9080")]
#endif
		public async Task When_ListViewNestedAndSwipeUpThenFlickDown_Then_ScrollThenShowIndicatorButDoNotRequest()
		{
			var sut = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = new ListView
				{
					SelectionMode = ListViewSelectionMode.None,
					ItemsSource = Enumerable
						.Range(0, 50)
						.Select(i => new Border
						{
							Height = 50,
							Width = 100,
							Background = new SolidColorBrush(i % 2 is 0 ? Colors.Chartreuse : Colors.DeepPink),
							Child = new TextBlock { Text = i.ToString() },
						})
				}
			};

			var requested = 0;
			sut.RefreshRequested += (snd, e) =>
			{
				requested++;
				e.GetDeferral().Complete();
			};

			var rect = await UITestHelper.Load(sut);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));

			// Slowly swipe up (scroll down - no inertia)
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y - 95),
				steps: 5,
				stepOffsetInMilliseconds: 300);

			await UITestHelper.WaitForIdle();
			var intermediate = await UITestHelper.ScreenShot(sut);
			var intermediatePixel = intermediate[50, 1];
			Assert.IsTrue(intermediatePixel == Colors.DeepPink); // Check for the refresh container style

			// Fast swipe down (scroll up - with inertia)
			finger.Drag(
				from: rect.GetCenter(),
				to: new(rect.GetCenter().X, rect.GetCenter().Y + 600),
				steps: 1,
				stepOffsetInMilliseconds: 1);

			await UITestHelper.WaitForIdle();

			var result = await UITestHelper.ScreenShot(sut);
			var pixel = result[50, 1];
			Assert.IsTrue(pixel != Colors.Chartreuse && pixel != Colors.DeepPink); // Check for the refresh container style
			Assert.AreEqual(0, requested);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_ListViewNestedAndTapItem_Then_ItemSelected()
		{
			ListView lv;
			var sut = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = lv = new ListView { ItemsSource = Enumerable.Range(0, 50).Select(i => new Border { Height = 50, Width = 100, Background = new SolidColorBrush(i % 2 is 0 ? Colors.Chartreuse : Colors.DeepPink) }) }
			};

			var rect = await UITestHelper.Load(sut);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));

			Assert.AreEqual(-1, lv.SelectedIndex);

			// Tap
			finger.Press(rect.GetCenter());
			finger.Release(rect.GetCenter());

			await UITestHelper.WaitForIdle();

			Assert.AreNotEqual(-1, lv.SelectedIndex);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif !__SKIA__
		[Ignore("native implementations are not covered.")]
#endif
		public async Task When_Revert_During_Overpan()
		{
			// Test validates that:
			// 1. State remains in InteractionTrackerInteractingState while touch is held
			// 2. State transitions only after user releases touch
			// 3. Scroll position are correctly reset

			var setup = new RefreshContainer
			{
				Width = 100,
				Height = 300,
				Content = new ListView
				{
					ItemsSource = Enumerable.Range(0, 50).Select(i => new Border
					{
						Height = 50,
						Width = 100,
						Background = new SolidColorBrush(i % 2 is 0 ? Colors.SkyBlue : Colors.Pink)
					})
				}
			};
			var rect = await UITestHelper.Load(setup);

			var refreshRequested = 0;
			setup.RefreshRequested += (snd, e) =>
			{
				refreshRequested++;
				e.GetDeferral().Complete();
			};

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var finger = injector.GetFinger();

			var rv = setup.Visualizer ?? throw new InvalidOperationException("RefreshVisualizer");
			var it = rv.InteractionTracker ?? throw new InvalidOperationException("InteractionTracker");

			var lv = setup.Content as ListView ?? throw new InvalidOperationException("ListView");
			var sv = lv.FindFirstDescendant<ScrollViewer>() ?? throw new InvalidOperationException("ScrollViewer");
			var presenter = sv.Content as ItemsPresenter ?? throw new InvalidOperationException("ItemsPresenter");

			// Make sure to abort any pending direct manip
			finger.Tap(rect.Location.Offset(-1, -1));
			await UITestHelper.WaitForIdle();

			// Perform a pull gesture with overpan (pull down beyond threshold)
			var pullDistanceThreshold = rv.ActualHeight * 1.5; // with 50% margin, so we have some to scroll back while still over the threshold
			var coords = rect.GetCenter();

			// [BEGIN DRAG] Start the drag gesture
			finger.Press(coords);
			await Task.Delay(50); // Small delay to ensure press is registered

			// [DRAG DOWN] Drag down with overpan
			var steps = 10;
			for (int i = 1; i <= 10; i++)
			{
				coords = coords with { Y = coords.Y + (pullDistanceThreshold / steps) };
				finger.MoveTo(coords);
				await Task.Delay(10); // Small delay between steps to simulate realistic gesture
			}
			await Task.Delay(100);

			// Verify content position has changed (overpan occurred)
			var currentVerticalOffset = setup.TransformToVisual(presenter).TransformPoint(default).Y;
			Assert.IsLessThan(0, currentVerticalOffset, "content position should have changed due to overpan gesture");

			// At this point, touch is still held and we should be in InteractionTrackerInteractingState & in Pending state
			Assert.IsInstanceOfType<InteractionTrackerInteractingState>(it.State, "InteractionTracker should be in InteractingState while touch is held");
			Assert.AreEqual(RefreshVisualizerState.Pending, rv.State, "RefreshVisualizer should be in the Pending state after overpan pull gesture");

			// [DRAG UP] Revert the drag slightly but remain over the threshold
			for (int i = 1; i <= 5; i++)
			{
				coords = coords with { Y = coords.Y - 2 };
				finger.MoveTo(coords);
				await Task.Delay(10); // Small delay between steps to simulate realistic gesture
			}
			await Task.Delay(100);

			// At this point, touch is still held and we should STILL be in InteractionTrackerInteractingState & in Pending state (same as before)
			Assert.IsInstanceOfType<InteractionTrackerInteractingState>(it.State, "InteractionTracker should be in InteractingState while touch is held");
			Assert.AreEqual(RefreshVisualizerState.Pending, rv.State, "RefreshVisualizer should still be in the Pending state after overpan pull gesture");

			// [END DRAG] Release the touch
			finger.Release(coords);

			// Wait until InteractionTracker transitions away from InteractingState
			await UITestHelper.WaitFor(
				() => it.State is not InteractionTrackerInteractingState,
				timeoutMS: 5000, // particularly for ios
				message: "InteractionTracker should have transitioned away from InteractingState after touch release"
			);

			// Then wait for SV to animate back to valid position
			await UITestHelper.WaitFor(
				() => setup.TransformToVisual(presenter).TransformPoint(default).Y >= 0,
				message: "Scroll position should be recovered to valid position (>= 0)"
			);

			// Check if refresh was requested and the state is back to Idle
			Assert.AreEqual(1, refreshRequested, "Refresh should have been requested exactly once");
			Assert.AreEqual(RefreshVisualizerState.Idle, rv.State, "RefreshVisualizer should be back to Idle state after refresh completion");
		}
#endif

		private static async Task<bool> AreSame(RawBitmap expected, RawBitmap actual)
		{
			try
			{
				await ImageAssert.AreEqualAsync(actual, expected);
				return true;
			}
			catch (AssertFailedException)
			{
				return false;
			}
		}

		private Task<RawBitmap> TakeScreenshot(FrameworkElement SUT)
			=> UITestHelper.ScreenShot(SUT);
	}
}
