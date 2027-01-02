using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
#if HAS_UNO_WINUI
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;
#else
using PointerDeviceType = Windows.Devices.Input.PointerDeviceType;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

/// <summary>
/// On WinUI the element under the pointer pairs two quick presses on it into a DoubleTapped unless its IsDoubleTapEnabled is false,
/// whether or not anything listens to DoubleTapped (CInputServices::ProcessPointerMessagesWithInteractionEngine).
/// </summary>
[TestClass]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Input injection only
public class Given_UIElement_IsDoubleTapEnabled
{
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	public void When_Default_Then_Enabled()
	{
		Assert.IsTrue(new Border().IsDoubleTapEnabled);
		Assert.AreEqual(true, UIElement.IsDoubleTapEnabledProperty.GetMetadata(typeof(Border)).DefaultValue);
	}

	// e: the element, with a Tapped handler. p: its parent, listening with handledEventsToo when parentListens.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, null, false, false, 2, "e.Tapped")]
	[DataRow(PointerDeviceType.Touch, null, false, false, 2, "e.Tapped")]
	[DataRow(PointerDeviceType.Pen, null, false, false, 2, "e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, false, false, false, 2, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Touch, false, false, false, 2, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, null, true, false, 2, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, null, true, false, 2, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, false, true, false, 2, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Touch, false, true, false, 2, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, null, false, false, 3, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Touch, null, false, false, 3, "e.Tapped e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, null, false, true, 2, "e.Tapped p.Tapped p.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, null, false, true, 2, "e.Tapped p.Tapped p.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, false, false, true, 2, "e.Tapped p.Tapped e.Tapped p.Tapped")]
	[DataRow(PointerDeviceType.Touch, false, false, true, 2, "e.Tapped p.Tapped e.Tapped p.Tapped")]
	[DataRow(PointerDeviceType.Mouse, null, true, true, 2, "e.Tapped p.Tapped e.DoubleTapped p.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, null, true, true, 2, "e.Tapped p.Tapped e.DoubleTapped p.DoubleTapped")]
	public async Task When_Element_With_Tapped_Handler_Is_Tapped_Quickly(PointerDeviceType type, bool? isDoubleTapEnabled, bool doubleTappedHandler, bool parentListens, int presses, string expected)
	{
		var log = new List<string>();
		var element = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var parent = new Border { Child = element, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		element.Tapped += (_, _) => log.Add("e.Tapped");
		if (doubleTappedHandler)
		{
			element.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
		}
		if (parentListens)
		{
			parent.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add(e.Handled ? "p.Tapped:handled" : "p.Tapped")), handledEventsToo: true);
			parent.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, e) => log.Add(e.Handled ? "p.DoubleTapped:handled" : "p.DoubleTapped")), handledEventsToo: true);
		}

		await UITestHelper.Load(parent);
		var center = element.GetAbsoluteCenter();
		await TapAt(type, Enumerable.Repeat(center, presses).ToArray());

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// Each run of two quick presses is far from the one before, so only the presses within a run can pair.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_IsDoubleTapEnabled_Changes_After_Load(PointerDeviceType type)
	{
		var element = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var tapped = 0;
		element.Tapped += (_, _) => tapped++;

		await UITestHelper.Load(element);
		var bounds = element.GetAbsoluteBounds();
		Point At(double x) => new(bounds.X + x, bounds.Y + 25);
		var counts = new List<int>();
		async Task Run(double x)
		{
			tapped = 0;
			await TapAt(type, At(x), At(x));
			counts.Add(tapped);
		}

		await Run(30);
		element.IsDoubleTapEnabled = false;
		await Run(100);
		element.IsDoubleTapEnabled = true;
		await Run(170);

		var actual = string.Join(" ", counts);
		Assert.AreEqual("1 2 1", actual, $"Tapped per run: {actual}");
	}

	// Like on WinUI, which tracks the presses on the element under the pointer (CInputServices::IsInteractionSupported), the property of
	// that element counts: here the child, which has no handler, inside a parent that listens to Tapped only.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, "", "parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "", "parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "childDisabled", "parent.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "childDisabled", "parent.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "parentDisabled", "parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "parentDisabled", "parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "childTapped", "child.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "childTapped", "child.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "childTapped,childDisabled", "child.Tapped parent.Tapped child.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "childRightTapped", "parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "childRightTapped", "parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "aboveDoubleTapped", "parent.Tapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "aboveDoubleTapped", "parent.Tapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "childTapped,aboveDoubleTapped", "child.Tapped parent.Tapped above.DoubleTapped")]
	public async Task When_Child_Of_Tapped_Only_Parent_Is_Tapped_Quickly(PointerDeviceType type, string setup, string expected)
	{
		var log = new List<string>();
		var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var parent = new Border { Child = child, Padding = new Thickness(10), Background = new SolidColorBrush(Microsoft.UI.Colors.Green) };
		var above = new Border { Child = parent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var options = setup.Split(',');
		child.IsDoubleTapEnabled = !options.Contains("childDisabled");
		parent.IsDoubleTapEnabled = !options.Contains("parentDisabled");
		if (options.Contains("childTapped"))
		{
			child.Tapped += (_, _) => log.Add("child.Tapped");
		}
		if (options.Contains("childRightTapped"))
		{
			child.RightTapped += (_, _) => log.Add("child.RightTapped");
		}
		parent.Tapped += (_, _) => log.Add("parent.Tapped");
		if (options.Contains("aboveDoubleTapped"))
		{
			above.DoubleTapped += (_, _) => log.Add("above.DoubleTapped");
		}

		await UITestHelper.Load(above);
		var center = child.GetAbsoluteCenter();
		await TapAt(type, center, center);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// Quick presses on the first child (F) and the other child (O) of a parent that listens to Tapped only. Like on WinUI, which tracks the presses
	// on each child, presses on two different children stay two taps.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, "FO", false, "parent.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FO", false, "parent.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOF", false, "parent.Tapped parent.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FF", false, "parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FF", false, "parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FO", true, "first.Tapped parent.Tapped other.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FO", true, "first.Tapped parent.Tapped other.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOO", true, "first.Tapped parent.Tapped other.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOF", true, "first.Tapped parent.Tapped other.Tapped parent.Tapped first.Tapped parent.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FOF", true, "first.Tapped parent.Tapped other.Tapped parent.Tapped first.Tapped parent.Tapped")]
	public async Task When_Taps_On_Two_Children_Of_Tapped_Only_Parent(PointerDeviceType type, string presses, bool childrenTapped, string expected)
	{
		var log = new List<string>();
		var first = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var other = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var parent = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Children = { first, other },
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (childrenTapped)
		{
			first.Tapped += (_, _) => log.Add("first.Tapped");
			other.Tapped += (_, _) => log.Add("other.Tapped");
		}
		parent.Tapped += (_, _) => log.Add("parent.Tapped");

		await UITestHelper.Load(parent);

		// Successive presses alternate between 3 and 6 px from the border between the children, within the double-tap distance of each other.
		var bounds = first.GetAbsoluteBounds();
		var points = presses.Select((press, i) =>
		{
			var offset = i % 2 == 0 ? 3 : 6;
			return press == 'F'
				? new Point(bounds.Right - offset, bounds.Bottom - offset)
				: new Point(bounds.Right + offset, bounds.Bottom - offset);
		}).ToArray();
		await TapAt(type, points);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A quick press on another element between two presses on the element ends its run of taps, even when nothing the element
	// listens to sees that press: the third press is a tap.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, true, "a.Tapped b.Tapped a.Tapped")]
	[DataRow(PointerDeviceType.Touch, true, "a.Tapped b.Tapped a.Tapped")]
	[DataRow(PointerDeviceType.Mouse, false, "a.Tapped a.Tapped")]
	[DataRow(PointerDeviceType.Touch, false, "a.Tapped a.Tapped")]
	public async Task When_Element_Then_Elsewhere_Then_Element_Again(PointerDeviceType type, bool otherHasTapped, string expected)
	{
		var log = new List<string>();
		var a = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var b = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var root = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 50,
			Children = { a, b },
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		a.Tapped += (_, _) => log.Add("a.Tapped");
		if (otherHasTapped)
		{
			b.Tapped += (_, _) => log.Add("b.Tapped");
		}

		await UITestHelper.Load(root);
		var onA = a.GetAbsoluteCenter();
		await TapAt(type, onA, b.GetAbsoluteCenter(), onA);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// Button raises Click from the pointer events, so it gets one for each press of a fast pair, while its Tapped handler gets the first only.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, 2, "Click Tapped Click")]
	[DataRow(PointerDeviceType.Mouse, 4, "Click Tapped Click Click Tapped Click")]
	[DataRow(PointerDeviceType.Touch, 2, "Click Tapped Click")]
	public async Task When_Button_With_Tapped_Handler_Is_Clicked_Quickly(PointerDeviceType type, int presses, string expected)
	{
		var log = new List<string>();
		var button = new Button { Content = "Button", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		button.Click += (_, _) => log.Add("Click");
		button.Tapped += (_, _) => log.Add("Tapped");

		await UITestHelper.Load(button);
		var center = button.GetAbsoluteCenter();
		await TapAt(type, Enumerable.Repeat(center, presses).ToArray());

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// The second press of a double-tap is still tracked for the manipulation: tap, then a quick press and drag still drags.
	// "drag: false" is a plain double-tap: its release raises no second Tapped.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, true, null, true, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Mouse, false, null, true, "e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Mouse, true, false, true, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Mouse, false, false, true, "e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, true, null, true, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, false, null, true, "e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, true, false, true, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, false, false, true, "e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Mouse, true, null, false, "e.Tapped")]
	[DataRow(PointerDeviceType.Touch, true, null, false, "e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, true, false, false, "e.Tapped e.Tapped")]
	public async Task When_Tap_Then_Quick_Press_And_Drag_Then_Manipulation_Starts(PointerDeviceType type, bool tappedHandler, bool? isDoubleTapEnabled, bool drag, string expected)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			ManipulationMode = ManipulationModes.TranslateX,
		};
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		if (tappedHandler)
		{
			element.Tapped += (_, _) => log.Add("e.Tapped");
		}
		element.ManipulationStarted += (_, _) => log.Add("e.ManipulationStarted");
		element.ManipulationCompleted += (_, _) => log.Add("e.ManipulationCompleted");

		await UITestHelper.Load(element);
		var bounds = element.GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + 25);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			pointer.Press(start);
			if (drag)
			{
				pointer.MoveTo(start.Offset(120, 0));
			}
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(true, null, "e.Tapped e.DragStarting")]
	[DataRow(false, null, "e.DragStarting")]
	[DataRow(true, false, "e.Tapped e.DragStarting")]
	[DataRow(false, false, "e.DragStarting")]
	public async Task When_Tap_Then_Quick_Drag_On_CanDrag_Element_Then_DragStarting(bool tappedHandler, bool? isDoubleTapEnabled, string expected)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 100,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			CanDrag = true,
		};
		var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Width = 300, Height = 200, Children = { element } };
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		if (tappedHandler)
		{
			element.Tapped += (_, _) => log.Add("e.Tapped");
		}
		element.DragStarting += (_, _) => log.Add("e.DragStarting");

		await UITestHelper.Load(root);
		var start = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(start);
		mouse.Press();
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Press();
		await TestServices.WindowHelper.WaitForIdle();
		for (var i = 1; i <= 5; i++)
		{
			mouse.MoveBy(0, 20);
			await TestServices.WindowHelper.WaitForIdle();
		}
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// The items are Borders with no handlers, so the item container's recognizer is the one that pairs the presses.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(true, null, "lv.Tapped lv.DragItemsStarting")]
	[DataRow(false, null, "lv.DragItemsStarting")]
	[DataRow(true, false, "lv.Tapped lv.DragItemsStarting")]
	[DataRow(false, false, "lv.DragItemsStarting")]
	public async Task When_Tap_Then_Quick_Drag_On_ListView_Item_Then_DragItemsStarting(bool tappedHandler, bool? isDoubleTapEnabled, string expected)
	{
		var log = new List<string>();
		var items = Enumerable.Range(0, 3).Select(_ => new Border { Width = 150, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) }).ToArray();
		if (isDoubleTapEnabled is { } enabled)
		{
			foreach (var item in items)
			{
				item.IsDoubleTapEnabled = enabled;
			}
		}
		var list = new ListView
		{
			Width = 200,
			Height = 300,
			CanDragItems = true,
			ItemsSource = items,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (tappedHandler)
		{
			list.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => log.Add("lv.Tapped")), handledEventsToo: true);
		}
		list.DragItemsStarting += (_, _) => log.Add("lv.DragItemsStarting");

		await UITestHelper.Load(list, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();
		var start = items[0].GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(start);
		mouse.Press();
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Press();
		await TestServices.WindowHelper.WaitForIdle();
		for (var i = 1; i <= 6; i++)
		{
			mouse.MoveBy(0, 15);
			await TestServices.WindowHelper.WaitForIdle();
		}
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A touch hold right after a tap gives the same events as a hold on its own: Holding, the touch right-tap and the context request.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(true, null)]
	[DataRow(false, null)]
	[DataRow(true, false)]
	[DataRow(false, false)]
	public async Task When_Touch_Tap_Then_Quick_Long_Press_Then_Holding_And_RightTapped(bool tappedHandler, bool? isDoubleTapEnabled)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 100,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		if (tappedHandler)
		{
			element.Tapped += (_, _) => log.Add("e.Tapped");
		}
		element.Holding += (_, e) => log.Add($"e.Holding:{e.HoldingState}");
		element.RightTapped += (_, _) => log.Add("e.RightTapped");
		element.ContextRequested += (_, _) => log.Add("e.ContextRequested");

		await UITestHelper.Load(element);
		var center = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var finger = injector.GetFinger();
		using (finger as IDisposable)
		{
			finger.Tap(center);
			await finger.Hold(center, timerOnlyHoldingSource: element);
			await TestServices.WindowHelper.WaitForIdle();
			var actual = string.Join(" ", log);
			log.Clear();

			// The reference hold comes last: a tap right after a hold would share the held press's timestamp (injected touch doesn't advance it) and count as part of it.
			await finger.Hold(center, timerOnlyHoldingSource: element);
			await TestServices.WindowHelper.WaitForIdle();
			var hold = string.Join(" ", log);
			Assert.IsTrue(hold.Contains("e.Holding:Started"), $"A hold on its own: {hold}");

			var expected = (tappedHandler ? "e.Tapped " : "") + hold;
			Assert.AreEqual(expected, actual, $"Log: {actual}");
		}
	}

	// Like WinUI, which resets an element's tracker when its IsDoubleTapEnabled changes (ElementGestureTracker::SetConfiguration).
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, false)]
	[DataRow(PointerDeviceType.Touch, false)]
	[DataRow(PointerDeviceType.Mouse, true)]
	[DataRow(PointerDeviceType.Touch, true)]
	public async Task When_IsDoubleTapEnabled_Turned_On_In_Tapped_Handler(PointerDeviceType type, bool doubleTappedHandler)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 100,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			IsDoubleTapEnabled = false,
		};
		element.Tapped += (_, _) =>
		{
			log.Add("e.Tapped");
			element.IsDoubleTapEnabled = true;
		};
		if (doubleTappedHandler)
		{
			element.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
		}

		await UITestHelper.Load(element);
		var center = element.GetAbsoluteCenter();
		await TapAt(type, center, center);

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.Tapped e.Tapped", actual, $"Log: {actual}");
	}

	// An element with its own DoubleTapped handler: the second press of its double-tap is part of the manipulation too, as any press.
	// move: 0 is a plain double-tap, 2 (mouse) and 5 (touch) stay under the manipulation start threshold.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, null, 120, "e.Tapped e.DoubleTapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, null, 120, "e.Tapped e.DoubleTapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Mouse, null, 0, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, null, 0, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, null, 2, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, null, 5, "e.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, false, 120, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	[DataRow(PointerDeviceType.Touch, false, 120, "e.Tapped e.ManipulationStarted e.ManipulationCompleted")]
	public async Task When_Element_With_DoubleTapped_Handler_Is_Pressed_Again_Then_Manipulation(PointerDeviceType type, bool? isDoubleTapEnabled, int move, string expected)
	{
		var log = new List<string>();
		var starting = 0;
		var element = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			ManipulationMode = ManipulationModes.TranslateX,
		};
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		element.Tapped += (_, _) => log.Add("e.Tapped");
		element.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
		element.ManipulationStarting += (_, _) => starting++;
		element.ManipulationStarted += (_, _) => log.Add("e.ManipulationStarted");
		element.ManipulationCompleted += (_, _) => log.Add("e.ManipulationCompleted");

		await UITestHelper.Load(element);
		var bounds = element.GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + 25);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			await TestServices.WindowHelper.WaitForIdle();
			var startingOfFirstPress = starting;

			pointer.Press(start);
			if (move > 0)
			{
				pointer.MoveTo(new Point(start.X + move, start.Y));
			}
			pointer.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(startingOfFirstPress, starting - startingOfFirstPress, "The second press raises ManipulationStarting as the first.");
		}

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
		Assert.AreEqual(0, element.PointerCaptures?.Count ?? 0, "The press's capture is released.");
	}

	// move: 5 stays in the tap range, under the drag threshold.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(null, 100, "e.Tapped e.DoubleTapped e.DragStarting")]
	[DataRow(null, 5, "e.Tapped e.DoubleTapped")]
	[DataRow(false, 100, "e.Tapped e.DragStarting")]
	public async Task When_CanDrag_Element_With_DoubleTapped_Handler_Is_Pressed_Again_Then_Drag(bool? isDoubleTapEnabled, int move, string expected)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 100,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			CanDrag = true,
		};
		var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Width = 300, Height = 200, Children = { element } };
		if (isDoubleTapEnabled is { } enabled)
		{
			element.IsDoubleTapEnabled = enabled;
		}
		element.Tapped += (_, _) => log.Add("e.Tapped");
		element.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
		element.DragStarting += (_, _) => log.Add("e.DragStarting");

		await UITestHelper.Load(root);
		var start = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(start);
		mouse.Press();
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Press();
		await TestServices.WindowHelper.WaitForIdle();
		for (var i = 1; i <= 5; i++)
		{
			mouse.MoveTo(new Point(start.X, start.Y + move * i / 5));
			await TestServices.WindowHelper.WaitForIdle();
		}
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
		Assert.AreEqual(0, element.PointerCaptures?.Count ?? 0, "The press's capture is released.");
	}

	// The DoubleTapped handler is on the item container, whose recognizer pairs the presses itself.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(null, 90, "lv.Tapped lvi.DoubleTapped lv.DragItemsStarting")]
	[DataRow(null, 5, "lv.Tapped lvi.DoubleTapped")]
	[DataRow(false, 90, "lv.Tapped lv.DragItemsStarting")]
	public async Task When_ListView_Item_With_DoubleTapped_Handler_Is_Pressed_Again_Then_Drag(bool? isDoubleTapEnabled, int move, string expected)
	{
		var log = new List<string>();
		var items = Enumerable.Range(0, 3).Select(_ => new Border { Width = 150, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) }).ToArray();
		if (isDoubleTapEnabled is { } enabled)
		{
			foreach (var item in items)
			{
				item.IsDoubleTapEnabled = enabled;
			}
		}
		var list = new ListView
		{
			Width = 200,
			Height = 300,
			CanDragItems = true,
			ItemsSource = items,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		list.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => log.Add("lv.Tapped")), handledEventsToo: true);
		list.DragItemsStarting += (_, _) => log.Add("lv.DragItemsStarting");

		await UITestHelper.Load(list, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();
		var container = list.ContainerFromIndex(0) as ListViewItem ?? throw new InvalidOperationException("The first item is not realized.");
		container.DoubleTapped += (_, _) => log.Add("lvi.DoubleTapped");
		var start = items[0].GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(start);
		mouse.Press();
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();
		mouse.Press();
		await TestServices.WindowHelper.WaitForIdle();
		for (var i = 1; i <= 6; i++)
		{
			mouse.MoveTo(new Point(start.X, start.Y + move * i / 6));
			await TestServices.WindowHelper.WaitForIdle();
		}
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
		Assert.AreEqual(0, container.PointerCaptures?.Count ?? 0, "The press's capture is released.");
	}

	// A DoubleTapped handler that removes its own element (double-click to delete or open) leaves nothing of the press on it:
	// no capture, no manipulation, and the next press goes to the element now under the pointer.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, true)]
	[DataRow(PointerDeviceType.Touch, true)]
	[DataRow(PointerDeviceType.Mouse, false)]
	[DataRow(PointerDeviceType.Touch, false)]
	public async Task When_DoubleTapped_Handler_Removes_Its_Element_Then_Press_Leaves_Nothing_On_It(PointerDeviceType type, bool doubleTappedHandler)
	{
		var log = new List<string>();
		var below = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var element = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			ManipulationMode = ManipulationModes.TranslateX,
		};
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { below, element } };
		element.Tapped += (_, _) => log.Add("e.Tapped");
		element.ManipulationStarting += (_, _) => log.Add("e.ManipulationStarting");
		element.ManipulationStarted += (_, _) => log.Add("e.ManipulationStarted");
		element.ManipulationDelta += (_, _) => log.Add("e.ManipulationDelta");
		element.ManipulationCompleted += (_, _) => log.Add("e.ManipulationCompleted");
		element.PointerMoved += (_, _) =>
		{
			if (element.Parent is null)
			{
				log.Add("e.PointerMoved");
			}
		};
		var pointerId = 0u;
		element.PointerPressed += (_, e) => pointerId = e.Pointer.PointerId;
		below.PointerPressed += (_, _) => log.Add("below.PointerPressed");
		if (doubleTappedHandler)
		{
			// The element's own handler, so its recognizer pairs the presses with or without IsDoubleTapEnabled's implicit double-tap.
			element.DoubleTapped += (_, _) =>
			{
				log.Add("e.DoubleTapped");
				root.Children.Remove(element);
			};
		}
		else
		{
			// No handler on the element: its double-tap comes from IsDoubleTapEnabled, and the parent's handler removes it.
			root.DoubleTapped += (_, _) =>
			{
				log.Add("e.DoubleTapped");
				root.Children.Remove(element);
			};
		}

		await UITestHelper.Load(root);
		var bounds = element.GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + 25);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			pointer.Press(start);
			await TestServices.WindowHelper.WaitForIdle();
			pointer.MoveTo(new Point(start.X + 120, start.Y));
			pointer.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(0, element.PointerCaptures?.Count ?? 0, "The removed element keeps no capture.");
#if HAS_UNO
			AssertKeepsNothingOfThePress(element, pointerId, "The removed element");
#endif

			pointer.Tap(new Point(start.X + 60, start.Y));
		}
		await TestServices.WindowHelper.WaitForIdle();

		// The first press's ManipulationStarting is raised while the element is in the tree; the press that removes it raises none.
		var actual = string.Join(" ", log);
		Assert.AreEqual("e.ManipulationStarting e.Tapped e.DoubleTapped below.PointerPressed", actual, $"Log: {actual}");
	}

	// A list's DoubleTapped handler that deletes the item (double-click to delete or open): the item's container, which armed its drag
	// for the press before the handler ran (the item's Border pairs the presses itself), keeps nothing of the press once removed.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_ListView_Item_Removed_By_DoubleTapped_Handler_Then_Its_Container_Keeps_Nothing(PointerDeviceType type)
	{
		var log = new List<string>();
		var items = new ObservableCollection<Border>(Enumerable.Range(0, 3).Select(_ => new Border { Width = 150, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) }));
		foreach (var item in items)
		{
			item.Tapped += (_, _) => log.Add("b.Tapped");
		}
		var list = new ListView
		{
			Width = 200,
			Height = 300,
			CanDragItems = true,
			ItemsSource = items,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		list.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, _) =>
		{
			log.Add("lv.DoubleTapped");
			items.RemoveAt(0);
		}), handledEventsToo: true);
		list.DragItemsStarting += (_, _) => log.Add("lv.DragItemsStarting");
		var pointerId = 0u;
		list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => pointerId = e.Pointer.PointerId), handledEventsToo: true);

		await UITestHelper.Load(list, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();
		var container = list.ContainerFromIndex(0) as ListViewItem ?? throw new InvalidOperationException("The first item is not realized.");
		var start = items[0].GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			pointer.Press(start);
			await TestServices.WindowHelper.WaitForIdle();
			for (var i = 1; i <= 6; i++)
			{
				pointer.MoveTo(new Point(start.X, start.Y + 90 * i / 6));
				await TestServices.WindowHelper.WaitForIdle();
			}
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("b.Tapped lv.DoubleTapped", actual, $"Log: {actual}");
#if HAS_UNO
		AssertKeepsNothingOfThePress(container, pointerId, "The removed item's container");
#endif
	}

	// The hit element's PointerPressed handler removes its parent, which then gets the same press on the route computed before:
	// a parent that is no longer in the live tree takes no capture and starts no manipulation for it.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Element_Removed_By_Earlier_Handler_Of_The_Press_Then_It_Keeps_Nothing(PointerDeviceType type)
	{
		var log = new List<string>();
		var below = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var child = new Border { Width = 100, Height = 50, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Microsoft.UI.Colors.Green) };
		var container = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			ManipulationMode = ManipulationModes.TranslateX,
			Child = child,
		};
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { below, container } };
		container.Tapped += (_, _) => log.Add("c.Tapped");
		container.ManipulationStarting += (_, _) => log.Add("c.ManipulationStarting");
		container.ManipulationStarted += (_, _) => log.Add("c.ManipulationStarted");
		container.ManipulationDelta += (_, _) => log.Add("c.ManipulationDelta");
		container.ManipulationCompleted += (_, _) => log.Add("c.ManipulationCompleted");
		var pointerId = 0u;
		child.PointerPressed += (_, e) =>
		{
			log.Add("child.PointerPressed");
			pointerId = e.Pointer.PointerId;
			root.Children.Remove(container);
		};
		below.PointerPressed += (_, _) => log.Add("below.PointerPressed");

		await UITestHelper.Load(root);
		var bounds = child.GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + 25);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(start);
			await TestServices.WindowHelper.WaitForIdle();
			pointer.MoveTo(new Point(start.X + 120, start.Y));
			pointer.Release();
			await TestServices.WindowHelper.WaitForIdle();

#if HAS_UNO
			AssertKeepsNothingOfThePress(container, pointerId, "The removed parent");
#endif

			pointer.Tap(start);
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("child.PointerPressed below.PointerPressed", actual, $"Log: {actual}");
	}

	// Removed and put back in the same place between two quick taps (a dispatcher callback, a container recycled in place):
	// like WinUI, which drops an element's tracker when it leaves the tree, the second tap doesn't pair with the first.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Element_Removed_And_Readded_Between_Taps_Then_No_DoubleTap(PointerDeviceType type)
	{
		var log = new List<string>();
		var element = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { element } };
		element.PointerPressed += (_, _) => log.Add("e.PointerPressed");
		element.Tapped += (_, _) => log.Add("e.Tapped");

		await UITestHelper.Load(root);
		var start = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			root.Children.Remove(element);
			root.Children.Add(element);
			await TestServices.WindowHelper.WaitForIdle(); // Layout of the re-added element; injected input keeps its own clock.
			pointer.Tap(start);
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.PointerPressed e.Tapped e.PointerPressed e.Tapped", actual, $"Log: {actual}");
	}

	// The element's own Tapped handler brings it to the front (Remove then Add): it is back in the tree once the press is processed,
	// so, like on WinUI where it keeps its tracker, the next quick press still makes a double-tap.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Tapped_Handler_Brings_Element_To_Front_Then_DoubleTap_Still_Pairs(PointerDeviceType type)
	{
		var log = new List<string>();
		var element = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var other = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { other, element } };
		element.Tapped += (_, _) =>
		{
			log.Add("e.Tapped");
			root.Children.Remove(element);
			root.Children.Add(element);
		};
		element.PointerPressed += (_, _) => log.Add("e.PointerPressed");

		await UITestHelper.Load(root);
		var start = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(start);
			await TestServices.WindowHelper.WaitForIdle(); // Layout of the re-added element; injected input keeps its own clock.
			pointer.Tap(start);
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.PointerPressed e.Tapped e.PointerPressed", actual, $"Log: {actual}"); // The second press is a double-tap, not a Tapped.
	}

	// The element leaves the tree during its manipulation (removed, or moved to the front with Remove then Add): the manipulation ends there
	// with no delta and no ManipulationCompleted, then or at the next press, which starts a new one. WinUI raises nothing either when it drops
	// the element's tracker (CInputServices::CleanPointerElementObject); an element back in the tree keeps its tracker there, but no more moves.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse, false)]
	[DataRow(PointerDeviceType.Touch, false)]
	[DataRow(PointerDeviceType.Mouse, true)]
	[DataRow(PointerDeviceType.Touch, true)]
	public async Task When_Element_Leaves_Tree_During_Manipulation_Then_It_Ends_Silently(PointerDeviceType type, bool readd)
	{
		var log = new List<string>();
		var element = new Border
		{
			Width = 200,
			Height = 50,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			ManipulationMode = ManipulationModes.TranslateX,
		};
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { element } };
		var phase = 0; // 0: first drag before the leave, 1: after the leave, 2: second drag
		element.ManipulationStarted += (_, _) => log.Add("e.ManipulationStarted");
		element.ManipulationDelta += (_, _) =>
		{
			if (phase == 0)
			{
				log.Add("e.ManipulationDelta");
				phase = 1;
				root.Children.Remove(element);
				if (readd)
				{
					root.Children.Add(element);
				}
			}
			else if (phase == 1)
			{
				log.Add("e.ManipulationDelta(late)");
			}
		};
		element.ManipulationCompleted += (_, e) => log.Add(e.IsInertial ? "e.ManipulationCompleted(inertial)" : "e.ManipulationCompleted");

		await UITestHelper.Load(root);
		var bounds = element.GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + 25);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			await Drag(pointer, start);
			phase = 2;
			log.Add("|");

			if (!readd)
			{
				root.Children.Add(element);
			}
			await TestServices.WindowHelper.WaitForIdle();
			await Drag(pointer, start);
		}

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.ManipulationStarted e.ManipulationDelta | e.ManipulationStarted e.ManipulationCompleted", actual, $"Log: {actual}");
	}

	// A container recycled during its manipulation (its item removed by a ManipulationDelta handler): like an element that leaves the tree,
	// its manipulation ends without a ManipulationCompleted, and the container's next press starts a new one.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_ListView_Container_Recycled_During_Manipulation_Then_It_Ends_Silently(PointerDeviceType type)
	{
		var log = new List<string>();
		var items = new ObservableCollection<string>(Enumerable.Range(0, 3).Select(i => $"Item {i}"));
		var list = new ListView
		{
			Width = 300,
			Height = 300,
			ItemsSource = items,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			ItemContainerStyle = new Style(typeof(ListViewItem)) { Setters = { new Setter(UIElement.ManipulationModeProperty, ManipulationModes.TranslateX) } },
		};
		var phase = 0; // 0: first drag before the removal, 1: after it, 2: second drag
		var listened = new HashSet<ListViewItem>();
		// The container's own handlers: a recycled container can be out of the list when it raises.
		ListViewItem FirstContainer()
		{
			var container = list.ContainerFromIndex(0) as ListViewItem ?? throw new InvalidOperationException("The first item is not realized.");
			if (listened.Add(container))
			{
				container.ManipulationStarted += (_, _) => log.Add("lvi.ManipulationStarted");
				container.ManipulationDelta += (_, _) =>
				{
					if (phase == 0)
					{
						log.Add("lvi.ManipulationDelta");
						phase = 1;
						items.RemoveAt(0);
					}
					else if (phase == 1)
					{
						log.Add("lvi.ManipulationDelta(late)");
					}
				};
				container.ManipulationCompleted += (_, _) => log.Add("lvi.ManipulationCompleted");
			}

			return container;
		}

		await UITestHelper.Load(list, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();
		var bounds = FirstContainer().GetAbsoluteBounds();
		var start = new Point(bounds.X + 20, bounds.Y + bounds.Height / 2);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			await Drag(pointer, start);
			phase = 2;
			log.Add("|");

			items.Insert(0, "New item");
			await TestServices.WindowHelper.WaitForIdle();
			FirstContainer();
			await Drag(pointer, start);
		}

		var actual = string.Join(" ", log);
		Assert.AreEqual("lvi.ManipulationStarted lvi.ManipulationDelta | lvi.ManipulationStarted lvi.ManipulationCompleted", actual, $"Log: {actual}");
	}

	// The element leaves the tree during a touch hold, from its Holding handler or after it: like on WinUI, the hold ends with no Holding
	// (Canceled), then or at the next press, and the next hold on the element is a new one.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Element_Leaves_Tree_During_Hold_Then_It_Ends_Silently(bool fromHoldingHandler)
	{
		var log = new List<string>();
		var element = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { element } };
		var left = false;
		element.Holding += (_, e) =>
		{
			log.Add($"e.Holding:{e.HoldingState}");
			if (fromHoldingHandler && !left)
			{
				left = true;
				root.Children.Remove(element);
			}
		};
		element.Tapped += (_, _) => log.Add("e.Tapped");
		element.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");

		await UITestHelper.Load(root);
		var center = element.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var finger = injector.GetFinger();
		using (finger as IDisposable)
		{
			finger.Press(center);
			await UITestHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The element did not raise Holding.");
			if (!fromHoldingHandler)
			{
				root.Children.Remove(element);
			}
			await TestServices.WindowHelper.WaitForIdle();
			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();
			log.Add("|");

			root.Children.Add(element);
			await TestServices.WindowHelper.WaitForIdle();
			await finger.Hold(center, timerOnlyHoldingSource: element);
			await TestServices.WindowHelper.WaitForIdle();
		}

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.Holding:Started | e.Holding:Started e.Holding:Completed", actual, $"Log: {actual}");
	}

#if HAS_UNO
	// A list that shows a hold look (CanReorderItems) whose held item is removed while the finger is down: its container is recycled and
	// its gesture dropped without a Holding Canceled, so the recycle clears the list's hold state, else the other items would keep the look.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27529")]
	public async Task When_Held_ListView_Item_Removed_Then_List_Leaves_Hold_Look()
	{
		var items = new ObservableCollection<string>(Enumerable.Range(0, 3).Select(i => $"Item {i}"));
		var list = new ListView
		{
			Width = 300,
			Height = 300,
			ItemsSource = items,
			CanReorderItems = true,
			AllowDrop = true,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};

		await UITestHelper.Load(list, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();
		var container = list.ContainerFromIndex(0) as ListViewItem ?? throw new InvalidOperationException("The first item is not realized.");
		var center = container.GetAbsoluteCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var finger = injector.GetFinger();
		using (finger as IDisposable)
		{
			finger.Press(center);
			await UITestHelper.WaitFor(() => list.GetIsHolding(), timeoutMS: 5000, message: "The list did not enter its hold look.");
			items.RemoveAt(0);
			await TestServices.WindowHelper.WaitForIdle();
			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();
		}

		Assert.IsFalse(list.GetIsHolding(), "The list keeps the hold look of an item that was removed.");
	}
#endif

	private static async Task Drag(IInjectedPointer pointer, Point start)
	{
		pointer.Press(start);
		for (var i = 1; i <= 6; i++)
		{
			pointer.MoveTo(new Point(start.X + 20 * i, start.Y));
			await TestServices.WindowHelper.WaitForIdle();
		}
		pointer.Release();
		await TestServices.WindowHelper.WaitForIdle();
	}

#if HAS_UNO
	// No capture, no pressed or pointer-over state, and no gesture or manipulation left in the element's recognizer.
	private static void AssertKeepsNothingOfThePress(UIElement element, uint pointerId, string name)
	{
		Assert.AreEqual(0, element.PointerCaptures?.Count ?? 0, $"{name} keeps no capture.");
		Assert.IsFalse(element.IsPressed(pointerId), $"{name} is not left pressed.");
		if (!element.IsActiveInVisualTree)
		{
			// A recycled container can be back under the pointer, where pointer-over is right.
			Assert.IsFalse(element.IsPointerOver, $"{name} is not left pointer-over.");
		}

		var field = typeof(UIElement).GetField("_gestures", BindingFlags.NonPublic | BindingFlags.Instance)
			?? throw new InvalidOperationException("UIElement._gestures not found.");
		if (field.GetValue(element) is { } recognizer)
		{
			var isActive = recognizer.GetType().GetProperty("IsActive")
				?? throw new InvalidOperationException("GestureRecognizer.IsActive not found.");
			Assert.IsFalse((bool)isActive.GetValue(recognizer)!, $"{name} tracks no gesture or manipulation.");
		}
	}
#endif

	private static async Task TapAt(PointerDeviceType type, params Point[] presses)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			foreach (var press in presses)
			{
				pointer.Tap(press);
			}
		}
		await TestServices.WindowHelper.WaitForIdle();
	}
}
