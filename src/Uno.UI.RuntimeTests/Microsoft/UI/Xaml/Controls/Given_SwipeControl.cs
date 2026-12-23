using System;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using SamplesApp.UITests;
using Uno.Extensions;
using Uno.Testing;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
public class Given_SwipeControl : SampleControlUITestBase
{
#if HAS_UNO
	[TestMethod]
	[PlatformSensitive]
	[CombinatorialData]
	[RunsOnUIThread]
	[InjectedPointer(Windows.Devices.Input.PointerDeviceType.Touch)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)] // Requires pointer injection
	public async Task When_Reveal_Mode(EdgeTransitionLocation itemsLocation)
	{
		// Create a SwipeControl with SwipeItems in Reveal mode, based on the paramter
		var swipeControl = new SwipeControl();
		swipeControl.Content = "Hi";
		swipeControl.Width = 200;
		swipeControl.Height = 200;
		swipeControl.Background = new SolidColorBrush(Colors.White);

		var swipeItems = new SwipeItems
		{
			Mode = SwipeMode.Reveal
		};
		var starIcon = new FontIconSource() { Glyph = "\uE735" };
		swipeItems.Add(new SwipeItem { Text = "Item1", Background = new SolidColorBrush(Colors.Red), Foreground = new SolidColorBrush(Colors.Green), IconSource = starIcon });
		swipeItems.Add(new SwipeItem { Text = "Item2", Background = new SolidColorBrush(Colors.Blue), Foreground = new SolidColorBrush(Colors.Pink), IconSource = starIcon });
		switch (itemsLocation)
		{
			case EdgeTransitionLocation.Left:
				swipeControl.LeftItems = swipeItems;
				break;
			case EdgeTransitionLocation.Top:
				swipeControl.TopItems = swipeItems;
				break;
			case EdgeTransitionLocation.Right:
				swipeControl.RightItems = swipeItems;
				break;
			case EdgeTransitionLocation.Bottom:
				swipeControl.BottomItems = swipeItems;
				break;
		}
		TestServices.WindowHelper.WindowContent = swipeControl;
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);

		var screenshotBefore = await UITestHelper.ScreenShot(swipeControl);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var finger = injector.GetFinger();

		var rect = swipeControl.GetAbsoluteBoundsRect();
		finger.Tap(rect.Location.Offset(-1, -1)); // Cancel any input

		var targetCoords = itemsLocation switch
		{
			EdgeTransitionLocation.Left => new Point((float)rect.Right - 1, (float)rect.GetCenter().Y),
			EdgeTransitionLocation.Top => new Point((float)rect.GetCenter().X, (float)rect.Bottom - 1),
			EdgeTransitionLocation.Right => new Point((float)rect.X + 1, (float)rect.GetCenter().Y),
			EdgeTransitionLocation.Bottom => new Point((float)rect.GetCenter().X, (float)rect.Y + 1),
			_ => throw new NotSupportedException("Unknown EdgeTransitionLocation"),
		};

		finger.Drag(
			from: rect.GetCenter(),
			to: targetCoords,
			steps: 5,
			stepOffsetInMilliseconds: 100);

		finger.Release();

		await UITestHelper.WaitForIdle();

		await Task.Delay(500); // Allow time for the animation to complete

		var screenshotAfter = await UITestHelper.ScreenShot(swipeControl);

		var swipeStackPanelChild = (StackPanel)VisualTreeUtils.FindVisualChildByName(swipeControl, "SwipeContentStackPanel");

		var itemNonStretchDimension = itemsLocation is EdgeTransitionLocation.Left or EdgeTransitionLocation.Right
			? swipeStackPanelChild.ActualWidth / 2
			: swipeStackPanelChild.ActualHeight / 2;

		Assert.IsGreaterThan(0, itemNonStretchDimension);

		var firstItemRect = itemsLocation switch
		{
			EdgeTransitionLocation.Left => new Rect(0, 0, itemNonStretchDimension, swipeControl.ActualHeight),
			EdgeTransitionLocation.Top => new Rect(0, 0, swipeControl.ActualWidth, itemNonStretchDimension),
			EdgeTransitionLocation.Right => new Rect(swipeControl.ActualWidth - 2 * itemNonStretchDimension, 0, itemNonStretchDimension, swipeControl.ActualHeight),
			EdgeTransitionLocation.Bottom => new Rect(0, swipeControl.ActualHeight - 2 * itemNonStretchDimension, swipeControl.ActualWidth, itemNonStretchDimension),
			_ => throw new NotSupportedException("Unknown EdgeTransitionLocation"),
		};

		var secondItemRect = itemsLocation switch
		{
			EdgeTransitionLocation.Left => new Rect(itemNonStretchDimension, 0, itemNonStretchDimension, swipeControl.ActualHeight),
			EdgeTransitionLocation.Top => new Rect(0, itemNonStretchDimension, swipeControl.ActualWidth, itemNonStretchDimension),
			EdgeTransitionLocation.Right => new Rect(swipeControl.ActualWidth - itemNonStretchDimension, 0, itemNonStretchDimension, swipeControl.ActualHeight),
			EdgeTransitionLocation.Bottom => new Rect(0, swipeControl.ActualHeight - itemNonStretchDimension, swipeControl.ActualWidth, itemNonStretchDimension),
			_ => throw new NotSupportedException("Unknown EdgeTransitionLocation"),
		};

		ImageAssert.HasColorAt(screenshotAfter, new(firstItemRect.X + 4, firstItemRect.Y + 4), Colors.Red);
		ImageAssert.HasColorAt(screenshotAfter, new(secondItemRect.X + 4, secondItemRect.Y + 4), Colors.Blue);

		var drawingRectangleFirst = new System.Drawing.Rectangle((int)firstItemRect.X, (int)firstItemRect.Y, (int)firstItemRect.Width, (int)firstItemRect.Height);
		var drawingRectangleSecond = new System.Drawing.Rectangle((int)secondItemRect.X, (int)secondItemRect.Y, (int)secondItemRect.Width, (int)secondItemRect.Height);
		ImageAssert.HasColorInRectangle(screenshotAfter, drawingRectangleFirst, Colors.Green);
		ImageAssert.HasColorInRectangle(screenshotAfter, drawingRectangleSecond, Colors.Pink);
	}

	[TestMethod]
	[DataRow(SwipeMode.Reveal)]
	[DataRow(SwipeMode.Execute)]
	[RunsOnUIThread]
	[InjectedPointer(Windows.Devices.Input.PointerDeviceType.Touch)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)] // Requires pointer injection
	public async Task When_Unloaded_During_Swipe_Then_It_Ends_Closed(SwipeMode mode)
	{
		var (swipeControl, content, item) = CreateLeftSwipeControl(mode);
		var invoked = 0;
		item.Invoked += (_, _) => invoked++;
		var root = new StackPanel { Children = { swipeControl } };
		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);

		var finger = GetFinger(swipeControl, out var rect);
		finger.Press(rect.GetCenter());
		finger.MoveTo(new Point(rect.Right - 1, rect.GetCenter().Y), steps: 5, stepOffsetInMilliseconds: 50);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsGreaterThan(0d, GetContentOffset(swipeControl, content), "The swipe didn't start.");
		Assert.IsTrue(ShowsItems(swipeControl), "The swipe didn't create its items.");

		// The content leaves the tree with the finger still down, so its manipulation ends without a ManipulationCompleted.
		root.Children.Remove(swipeControl);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		root.Children.Add(swipeControl);
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);
		await Task.Delay(500); // Let any animation run

		Assert.AreEqual(0d, GetContentOffset(swipeControl, content), "The content stayed swiped.");
		Assert.IsFalse(ShowsItems(swipeControl), "The cut swipe left its items behind the content.");
		Assert.AreEqual(0, invoked, "The cut swipe ran its Execute item.");

		// And the control takes a new swipe.
		finger.Drag(from: rect.GetCenter(), to: new Point(rect.Right - 1, rect.GetCenter().Y), steps: 5, stepOffsetInMilliseconds: 50);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(500);
		if (mode is SwipeMode.Execute)
		{
			Assert.AreEqual(1, invoked, "A new swipe didn't run the Execute item.");
		}
		else
		{
			Assert.IsGreaterThan(0d, GetContentOffset(swipeControl, content), "A new swipe didn't open the control.");
		}
	}

	[TestMethod]
	[DataRow(SwipeMode.Reveal)]
	[DataRow(SwipeMode.Execute)]
	[RunsOnUIThread]
	[InjectedPointer(Windows.Devices.Input.PointerDeviceType.Touch)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)] // Requires pointer injection
	public async Task When_Unloaded_After_Swipe_Then_Swipe_Is_Unchanged(SwipeMode mode)
	{
		var (swipeControl, content, item) = CreateLeftSwipeControl(mode);
		var invoked = 0;
		item.Invoked += (_, _) => invoked++;
		var root = new StackPanel { Children = { swipeControl } };
		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);

		var finger = GetFinger(swipeControl, out var rect);
		finger.Drag(from: rect.GetCenter(), to: new Point(rect.Right - 1, rect.GetCenter().Y), steps: 5, stepOffsetInMilliseconds: 50);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(500); // Let the open animation run
		Assert.IsGreaterThan(0d, GetContentOffset(swipeControl, content), "The swipe didn't open the control.");
		Assert.AreEqual(mode is SwipeMode.Execute ? 1 : 0, invoked);

		root.Children.Remove(swipeControl);
		await TestServices.WindowHelper.WaitForIdle();
		root.Children.Add(swipeControl);
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);
		await Task.Delay(500);

		// Loaded closes the control without animation, as on WinUI; the completed swipe isn't run again.
		Assert.AreEqual(0d, GetContentOffset(swipeControl, content));
		Assert.AreEqual(mode is SwipeMode.Execute ? 1 : 0, invoked);
	}

	[TestMethod]
	[RunsOnUIThread]
	[InjectedPointer(Windows.Devices.Input.PointerDeviceType.Touch)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)] // Requires pointer injection
	public async Task When_Unloaded_While_Closing_Then_It_Still_Closes()
	{
		var (swipeControl, content, _) = CreateLeftSwipeControl(SwipeMode.Reveal);
		var root = new StackPanel { Children = { swipeControl } };
		TestServices.WindowHelper.WindowContent = root;
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);

		var finger = GetFinger(swipeControl, out var rect);
		finger.Drag(from: rect.GetCenter(), to: new Point(rect.Right - 1, rect.GetCenter().Y), steps: 5, stepOffsetInMilliseconds: 50);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(500); // Let the open animation run
		Assert.IsGreaterThan(0d, GetContentOffset(swipeControl, content), "The swipe didn't open the control.");

		swipeControl.Close(); // Waits 250ms, then animates and clears its items
		root.Children.Remove(swipeControl);
		await TestServices.WindowHelper.WaitForIdle();
		root.Children.Add(swipeControl);
		await TestServices.WindowHelper.WaitForLoaded(swipeControl);
		await Task.Delay(1000);

		Assert.AreEqual(0d, GetContentOffset(swipeControl, content));
		Assert.IsFalse(ShowsItems(swipeControl), "Close() didn't clear the items.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[InjectedPointer(Windows.Devices.Input.PointerDeviceType.Touch)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)] // Requires pointer injection
	public async Task When_ListView_Container_Recycled_During_Swipe_Then_It_Ends_Closed()
	{
		var items = new System.Collections.ObjectModel.ObservableCollection<string>(Enumerable.Range(0, 5).Select(i => $"Item {i}"));
		var list = new ListView
		{
			Width = 200,
			Height = 400,
			ItemsSource = items,
			ItemTemplate = new DataTemplate(null, (_, _) =>
			{
				var (swipeControl, _, _) = CreateLeftSwipeControl(SwipeMode.Execute);
				swipeControl.Height = 60;
				return swipeControl;
			}),
		};
		TestServices.WindowHelper.WindowContent = list;
		await TestServices.WindowHelper.WaitForLoaded(list);
		await TestServices.WindowHelper.WaitForIdle();

		var swipeControl = VisualTreeUtils.FindVisualChildByType<SwipeControl>((ListViewItem)list.ContainerFromIndex(0));
		var content = (FrameworkElement)swipeControl.Content;
		var finger = GetFinger(swipeControl, out var rect);
		finger.Press(rect.GetCenter());
		finger.MoveTo(new Point(rect.Right - 1, rect.GetCenter().Y), steps: 5, stepOffsetInMilliseconds: 50);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsGreaterThan(0d, GetContentOffset(swipeControl, content), "The swipe didn't start.");
		Assert.IsTrue(ShowsItems(swipeControl), "The swipe didn't create its items.");

		items.RemoveAt(0); // Recycles the container with the finger still down
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		items.Insert(0, "New item"); // May reuse the recycled container
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(500); // Let any animation run

		Assert.IsFalse(ShowsItems(swipeControl), "The recycled control kept its items behind the content.");
	}

	private static (SwipeControl, FrameworkElement, SwipeItem) CreateLeftSwipeControl(SwipeMode mode)
	{
		var item = new SwipeItem { Text = "Item", Background = new SolidColorBrush(Colors.Red) };
		var content = new TextBlock { Text = "Hi" }; // Transparent, as the default template's content is
		var swipeControl = new SwipeControl
		{
			Content = content,
			Width = 200,
			Height = 100,
			LeftItems = new SwipeItems { Mode = mode },
		};
		swipeControl.LeftItems.Add(item);
		return (swipeControl, content, item);
	}

	private static Finger GetFinger(FrameworkElement element, out Rect rect)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var finger = injector.GetFinger();
		rect = element.GetAbsoluteBoundsRect();
		finger.Tap(rect.Location.Offset(-1, -1)); // Cancel any input
		return finger;
	}

	private static double GetContentOffset(SwipeControl swipeControl, FrameworkElement content)
		=> content.TransformToVisual(swipeControl).TransformPoint(default).X;

	// The created items: the item buttons (Reveal), or the item's background painted behind the content (Execute).
	private static bool ShowsItems(SwipeControl swipeControl)
		=> ((StackPanel)VisualTreeUtils.FindVisualChildByName(swipeControl, "SwipeContentStackPanel")).Children.Count > 0
			|| ((Grid)VisualTreeUtils.FindVisualChildByName(swipeControl, "SwipeContentRoot")).Background is not null;
#endif
}
