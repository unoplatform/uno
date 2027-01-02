#if HAS_UNO // Input injection is not supported by the WinUI test head
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI.Composition.Interactions;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.MUX.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
#if HAS_UNO_WINUI
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;
#else
using PointerDeviceType = Windows.Devices.Input.PointerDeviceType;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

/// <summary>
/// On WinUI every message of a pressed pointer reaches the gesture tracker of its press, and the gestures and manipulations
/// it recognizes come from that tracker's element, whatever the other pointers do (CInputServices::ProcessInteractionPointerMessages).
/// </summary>
[TestClass]
public class Given_UIElement_GesturePress
{
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25805")]
	[DataRow(PointerDeviceType.Touch, 200, "")]
	[DataRow(PointerDeviceType.Mouse, 200, "")]
	[DataRow(PointerDeviceType.Pen, 200, "")]
	[DataRow(PointerDeviceType.Touch, 5, "e.Tapped")]
	[DataRow(PointerDeviceType.Mouse, 5, "e.Tapped")]
	public async Task When_Pressed_Then_Moved_Away_And_Back_Then_Tapped_Only_Within_Range(PointerDeviceType type, int away, string expected)
	{
		var log = new List<string>();
		var (host, element) = CreateElementWithRoom();
		element.Tapped += (_, _) => log.Add("e.Tapped");

		await UITestHelper.Load(host);
		var center = element.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(center);
			pointer.MoveTo(center.Offset(away, 0));
			pointer.MoveTo(center);
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25805")]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Pen)]
	public async Task When_Pressed_Then_Moved_Away_And_Kept_Then_Not_Holding(PointerDeviceType type)
	{
		var log = new List<string>();
		var (host, element) = CreateElementWithRoom();
		element.Holding += (_, e) => log.Add($"e.Holding:{e.HoldingState}");

		await UITestHelper.Load(host);
		var center = element.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(center);
			pointer.MoveTo(center.Offset(200, 0));

			// Well past the 800 ms hold delay, with the pointer away from where it pressed.
			await Task.Delay(1500);
			await TestServices.WindowHelper.WaitForIdle();
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("", actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22352")]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Pen)]
	public async Task When_Held_Then_Moved_Out_Then_Holding_Canceled_From_Held_Element(PointerDeviceType type)
	{
		var log = new List<string>();
		var (host, element) = CreateElementWithRoom();
		element.Holding += (_, e) => log.Add($"{e.HoldingState}({NameOf(e.OriginalSource)})");

		await UITestHelper.Load(host);
		var center = element.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(center);
			await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");

			pointer.MoveTo(center.Offset(200, 0));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual("Started(e) Canceled(e)", string.Join(" ", log), "Moving out should cancel the hold, before any release");
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("Started(e) Canceled(e)", actual, $"Log: {actual}");
	}

	// The first finger holds A. Before its hold is raised, another pointer acts on B: a second finger pressed on it, or the mouse moved over it.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27153")]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Mouse)]
	public async Task When_Held_While_Other_Pointer_On_Other_Element_Then_Hold_From_Held_Element(PointerDeviceType other)
	{
		var log = new List<string>();
		var a = new Border { Name = "A", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var b = new Border { Name = "B", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var host = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 50,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { a, b },
		};
		a.Holding += (_, e) => log.Add($"A.Holding:{e.HoldingState}({NameOf(e.OriginalSource)})");
		b.Holding += (_, e) => log.Add($"B.Holding:{e.HoldingState}({NameOf(e.OriginalSource)})");
		host.AddHandler(UIElement.ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, e) => log.Add($"ContextRequested({NameOf(e.OriginalSource)})")), handledEventsToo: true);

		await UITestHelper.Load(host);

		var touchInjector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var otherInjector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = touchInjector.GetFinger(id: 11);
		var otherPointer = other is PointerDeviceType.Touch ? (IInjectedPointer)otherInjector.GetFinger(id: 22) : otherInjector.GetMouse();
		try
		{
			finger.Press(a.GetAbsoluteBounds().GetCenter());
			await Task.Delay(100);

			if (otherPointer is Mouse mouse)
			{
				mouse.MoveTo(b.GetAbsoluteBounds().GetCenter());
			}
			else
			{
				otherPointer.Press(b.GetAbsoluteBounds().GetCenter());
			}

			await TestServices.WindowHelper.WaitFor(() => log.Any(entry => entry.StartsWith("A.Holding:Started", StringComparison.Ordinal)), timeoutMS: 5000, message: "A's hold should start");
			await TestServices.WindowHelper.WaitForIdle();
		}
		finally
		{
			finger.Release();
			if (otherPointer is not Mouse)
			{
				otherPointer.Release();
			}
			(otherPointer as IDisposable)?.Dispose();
			await TestServices.WindowHelper.WaitForIdle();
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
		}

		// A's hold and its context request: anything B raised for the second finger's own hold comes after.
		var actual = string.Join(" ", log.Take(2));
		Assert.AreEqual("A.Holding:Started(A) ContextRequested(A)", actual, $"Log: {string.Join(" ", log)}");
	}

	// The manipulation is the parent's: like WinUI, its events come from the parent, even though the press hit the child and the pointer left both.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27153")]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Pen)]
	public async Task When_Child_Dragged_Then_Manipulation_From_Manipulated_Element(PointerDeviceType type)
	{
		var log = new List<string>();
		var child = new Border { Name = "child", Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var parent = new Grid { Name = "parent", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), ManipulationMode = ManipulationModes.TranslateX, Children = { child } };
		var host = new Grid { Width = 400, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { parent } };
		parent.HorizontalAlignment = HorizontalAlignment.Left;
		parent.VerticalAlignment = VerticalAlignment.Top;

		void Log(string evt, object source)
		{
			var entry = $"{evt}({NameOf(source)})";
			if (log.LastOrDefault() != entry)
			{
				log.Add(entry);
			}
		}
		parent.ManipulationStarting += (_, e) => Log("Starting", e.OriginalSource);
		parent.ManipulationStarted += (_, e) => Log("Started", e.OriginalSource);
		parent.ManipulationDelta += (_, e) => Log("Delta", e.OriginalSource);
		parent.ManipulationCompleted += (_, e) => Log("Completed", e.OriginalSource);

		await UITestHelper.Load(host);
		var start = child.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(start);
			pointer.MoveTo(start.Offset(150, 0));
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("Starting(parent) Started(parent) Delta(parent) Completed(parent)", actual, $"Log: {actual}");
	}

	// A first finger manipulates an element while a second one taps a button beside it.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/22460")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Manipulating_Then_Other_Finger_Taps_Button_Then_Both_Work(bool inScrollViewer)
	{
		var deltas = 0;
		var completed = 0;
		var clicks = 0;
		var pad = new Border
		{
			Width = 200,
			Height = 200,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Yellow),
			ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY,
		};
		pad.ManipulationDelta += (_, _) => deltas++;
		pad.ManipulationCompleted += (_, _) => completed++;
		var button = new Button { Content = "Hit me", Width = 100, Height = 60 };
		button.Click += (_, _) => clicks++;
		var panel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 50,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { pad, button },
		};
		FrameworkElement root = inScrollViewer
			? new ScrollViewer { Width = 400, Height = 250, Content = new Grid { Height = 600, Children = { panel } } }
			: panel;

		await UITestHelper.Load(root);

		var injector1 = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var injector2 = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger1 = injector1.GetFinger(id: 101);
		using var finger2 = injector2.GetFinger(id: 102);

		finger1.Press(pad.GetAbsoluteBounds().GetCenter());
		finger1.MoveBy(30, 0);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsTrue(deltas > 0, "The first finger should manipulate the pad");

		finger2.Press(button.GetAbsoluteBounds().GetCenter());
		await TestServices.WindowHelper.WaitForIdle();
		finger2.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var deltasBefore = deltas;
		finger1.MoveBy(30, 0);
		await TestServices.WindowHelper.WaitForIdle();
		var keptManipulating = deltas > deltasBefore;
		finger1.Release();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = $"clicks={clicks} keptManipulating={keptManipulating} completed={completed}";
		Assert.AreEqual("clicks=1 keptManipulating=True completed=1", actual);
	}

	// The press hits the child, but the release lands over the parent, 2 px away: in the tap range of every device.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false, "Tapped(child)")]
	[DataRow(true, "RightTapped(child) ContextRequested(child)")]
	public async Task When_Pressed_On_Child_Then_Released_Over_Parent_Then_Gesture_From_Child(bool rightButton, string expected)
	{
		var log = new List<string>();
		var (host, parent, _) = CreateNested();
		LogTaps(parent, log);

		await UITestHelper.Load(host);
		var origin = parent.GetAbsoluteBounds().GetLocation();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		Press(mouse, origin.Offset(49, 47), rightButton);
		mouse.MoveTo(origin.Offset(51, 47));
		mouse.ReleaseAny();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// E.g. a list that updates an item during the press. The gesture must still come from the live tree: an ancestor's ContextFlyout relies on it.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false, false, "Tapped(parent)")]
	[DataRow(false, true, "Tapped(parent)")]
	[DataRow(true, false, "RightTapped(parent) ContextRequested(parent)")]
	[DataRow(true, true, "RightTapped(parent) ContextRequested(parent)")]
	public async Task When_Pressed_Child_Removed_Then_Gesture_From_Element_Under_Pointer(bool rightButton, bool handlersOnHost, string expected)
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		LogTaps(handlersOnHost ? host : parent, log);

		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		Press(mouse, child.GetAbsoluteBounds().GetCenter(), rightButton);
		parent.Children.Remove(child);
		mouse.ReleaseAny();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Held_Child_Removed_Then_Hold_From_Parent()
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		LogTaps(parent, log);
		parent.Holding += (_, e) => log.Add($"{e.HoldingState}({NameOf(e.OriginalSource)})");

		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();
		finger.Press(child.GetAbsoluteBounds().GetCenter());
		parent.Children.Remove(child);
		await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("Started(parent) ContextRequested(parent)", actual, $"Log: {actual}");
	}

	// The list reuses the container of the pressed item for another one: the gesture must come from the item under the pointer, not from that one.
	[TestMethod]
	[RunsOnUIThread]
	[CombinatorialData]
	public async Task When_Pressed_Item_Recycled_Then_Gesture_From_Item_Under_Pointer(
		[CombinatorialValues("ListView", "GridView", "ItemsRepeater", "FlipView", "TabView")] string control,
		bool rightButton,
		bool newSource)
	{
		var log = new List<string>();
		var (host, items, setSource) = CreateItems(control);
		LogItems(host, log);

		await UITestHelper.Load(host);
		var (item, position) = GetPressedItem(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		Press(mouse, position, rightButton);
		RecyclePressedItem(items, setSource, item, newSource);
		await TestServices.WindowHelper.WaitForIdle();
		var under = ItemAt(position, host);
		mouse.ReleaseAny();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreNotEqual(item, under, "The pressed item should have been replaced");
		var expected = rightButton ? $"RightTapped({under}) ContextRequested({under})" : $"Tapped({under})";
		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Pressed: {item}. Log: {actual}");
	}

	// The finger doesn't move after the change: the last event it raised is still the press of the recycled item.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("ListView")]
	[DataRow("ItemsRepeater")]
	public async Task When_Held_Item_Recycled_Then_Hold_From_Item_Under_Pointer(string control)
	{
		var log = new List<string>();
		var (host, items, setSource) = CreateItems(control);
		host.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) => log.Add($"{e.HoldingState}({ItemOf(e.OriginalSource)})")), handledEventsToo: true);

		await UITestHelper.Load(host);
		var (item, position) = GetPressedItem(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();
		finger.Press(position);
		RecyclePressedItem(items, setSource, item, newSource: false);
		await TestServices.WindowHelper.WaitForIdle();
		var under = ItemAt(position, host);
		await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");

		Assert.AreNotEqual(item, under, "The pressed item should have been replaced");
		Assert.AreEqual($"Started({under})", log[0], $"Pressed: {item}. Got {log[0]}, expected {under}");
	}

	// These controls give the container of the pressed item to another one while it stays in the tree.
	[TestMethod]
	[RunsOnUIThread]
	[CombinatorialData]
	public async Task When_Pressed_Item_Reused_In_Tree_Then_Gesture_From_Item_Under_Pointer(
		[CombinatorialValues("CalendarView", "DatePicker")] string control,
		[CombinatorialValues("Tapped", "RightTapped", "Holding")] string gesture)
	{
		var log = new List<string>();
		var (view, change) = control is "CalendarView" ? await LoadCalendar() : await LoadYearSelector();
		view.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"Tapped({DateOf(e.OriginalSource)})")), handledEventsToo: true);
		view.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler((_, e) => log.Add($"RightTapped({DateOf(e.OriginalSource)})")), handledEventsToo: true);
		view.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) => log.Add($"Holding({DateOf(e.OriginalSource)})")), handledEventsToo: true);

		var items = view.GetAllChildren().OfType<Control>().Where(item => item is CalendarViewDayItem or LoopingSelectorItem).ToList();
		var viewport = items[0].FindFirstParent<ScrollViewer>().GetAbsoluteBounds();
		var pressed = items.Where(item => viewport.Contains(item.GetAbsoluteBounds().GetCenter())).OrderBy(item => item.GetAbsoluteBounds().Top).ElementAt(control is "CalendarView" ? 0 : 2);
		var date = DateOf(pressed);
		var position = pressed.GetAbsoluteBounds().GetCenter();
		string under;

		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var pointer = gesture is "Holding" ? (IInjectedPointer)injector.GetFinger() : injector.GetMouse();
			using (pointer as IDisposable)
			{
				if (pointer is Mouse mouse)
				{
					Press(mouse, position, rightButton: gesture is "RightTapped");
				}
				else
				{
					pointer.Press(position);
				}

				change();
				await TestServices.WindowHelper.WaitFor(() => DateOf(pressed) != date, message: "The pressed container should be reused");
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsTrue(pressed.IsLoaded, "The pressed container should still be in the tree");
				under = DateOf(VisualTreeHelper.HitTest(position, view.XamlRoot.VisualTree.RootElement).element);
				Assert.AreNotEqual("none", under, "Another item should be under the pointer");

				if (gesture is "Holding")
				{
					await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");
				}
				else
				{
					pointer.Release();
					await TestServices.WindowHelper.WaitForIdle();
				}
			}

			var actual = log.FirstOrDefault();
			Assert.AreEqual($"{gesture}({under})", actual, $"Pressed: {date}, whose container is now {DateOf(pressed)}. Log: {string.Join(" ", log)}");
		}
		finally
		{
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false, "parent.Tapped(parent)")]
	[DataRow(true, "parent.RightTapped(parent) parent.ContextRequested(parent)")]
	public async Task When_Pressed_Child_Moved_To_Other_Parent_Then_Gesture_From_Element_Under_Pointer(bool rightButton, string expected)
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		var other = new Grid { Name = "other", Width = 100, Height = 100, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		host.Children.Add(other);
		LogTaps(parent, log, "parent.");
		LogTaps(other, log, "other.");

		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		Press(mouse, child.GetAbsoluteBounds().GetCenter(), rightButton);
		parent.Children.Remove(child);
		other.Children.Add(child);
		await TestServices.WindowHelper.WaitForIdle();
		mouse.ReleaseAny();
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Popup_Reopened_Elsewhere_During_Press_Then_No_Gesture(bool rightButton)
	{
		var log = new List<string>();
		var (_, parent, child) = CreateNested();
		((Grid)parent.Parent).Children.Remove(parent);
		var popup = new Popup { Child = parent };
		var host = new Grid { Name = "host", Width = 400, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { popup } };
		LogTaps(parent, log);
		LogTaps(host, log, "host.");

		await UITestHelper.Load(host);
		popup.IsOpen = true;
		await TestServices.WindowHelper.WaitForLoaded(parent);
		await TestServices.WindowHelper.WaitForIdle();
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			Press(mouse, child.GetAbsoluteBounds().GetCenter(), rightButton);
			popup.IsOpen = false;
			await TestServices.WindowHelper.WaitForIdle();
			popup.HorizontalOffset = 200;
			popup.IsOpen = true;
			await TestServices.WindowHelper.WaitForLoaded(parent);
			await TestServices.WindowHelper.WaitForIdle();
			mouse.ReleaseAny();
			await TestServices.WindowHelper.WaitForIdle();
		}
		finally
		{
			popup.IsOpen = false;
		}

		var actual = string.Join(" ", log);
		Assert.AreEqual("", actual, $"Log: {actual}");
	}

	// The move is in the tap range: the press goes on, but the last element it hit is gone too.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Held_Child_And_Last_Hit_One_Removed_Then_Hold_From_Parent()
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		var sibling = new Border { Name = "sibling", Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
		parent.Children.Add(sibling);
		LogTaps(parent, log);
		parent.Holding += (_, e) => log.Add($"{e.HoldingState}({NameOf(e.OriginalSource)})");

		await UITestHelper.Load(host);
		var origin = parent.GetAbsoluteBounds().GetLocation();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();
		finger.Press(origin.Offset(48, 25));
		finger.MoveTo(origin.Offset(52, 25));
		parent.Children.Remove(child);
		parent.Children.Remove(sibling);
		await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("Started(parent) ContextRequested(parent)", actual, $"Log: {actual}");
	}

	// The pressed element is gone, and the last pointer event is another pointer's.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Held_Child_Removed_And_Mouse_Over_Other_Element_Then_Hold_From_Parent()
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		var other = new Border { Name = "other", Width = 100, Height = 100, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		host.Children.Add(other);
		LogTaps(parent, log);
		LogTaps(other, log, "other.");
		parent.Holding += (_, e) => log.Add($"{e.HoldingState}({NameOf(e.OriginalSource)})");

		await UITestHelper.Load(host);

		var touchInjector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var mouseInjector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = touchInjector.GetFinger();
		using var mouse = mouseInjector.GetMouse();
		finger.Press(child.GetAbsoluteBounds().GetCenter());
		parent.Children.Remove(child);
		mouse.MoveTo(other.GetAbsoluteBounds().GetCenter());
		await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual("Started(parent) ContextRequested(parent)", actual, $"Log: {actual}");
	}

	// Each row uses its own pointer id: one left with a manipulation that gets no input stays so for the whole run.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Entered", 201)]
	[DataRow("Pressed", 202)]
	[DataRow("Moved", 203)]
	public async Task When_Touch_Redirected_Then_Same_Id_Still_Pans(string redirectFrom, int id)
	{
		var (border, sv, tracker, source) = await LoadTrackerAndScrollViewer();
		PointerEventHandler redirect = (_, e) => source.TryRedirectForManipulation(e.GetCurrentPoint(null));
		switch (redirectFrom)
		{
			case "Entered":
				border.PointerEntered += redirect;
				break;
			case "Pressed":
				border.PointerPressed += redirect;
				break;
			case "Moved":
				border.PointerMoved += redirect;
				break;
		}

		for (var i = 0; i < 2; i++)
		{
			var position = tracker.Position;
			Pan((uint)id, border.GetAbsoluteBounds().GetCenter(), 60, 0);
			await TestServices.WindowHelper.WaitForIdle();
			if (redirectFrom is not "Moved") // Too late for this press: the tracker never gets its down.
			{
				Assert.AreNotEqual(position, tracker.Position, $"The tracker should have moved (pan {i})");
			}

			var offset = sv.VerticalOffset;
			Pan((uint)id, sv.GetAbsoluteBounds().GetCenter(), 0, -60);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsGreaterThan(offset, sv.VerticalOffset, $"The ScrollViewer should have scrolled (pan {i})");
		}
	}

	// E.g. on Android, where only one of the touches of a cancelled gesture is reported.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Touch_Release_Lost_Then_Same_Id_Still_Pans()
	{
		const uint id = 205;
		var (_, sv, _, _) = await LoadTrackerAndScrollViewer();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		injector.GetFinger(id).Press(sv.GetAbsoluteBounds().GetCenter());

		Pan(id, sv.GetAbsoluteBounds().GetCenter(), 0, -60);
		await TestServices.WindowHelper.WaitForIdle();
		Assert.IsGreaterThan(0, sv.VerticalOffset, "The ScrollViewer should have scrolled");
	}

	// The previous press ends as a cancel would: a manipulation that started completes, one still starting is dropped,
	// and the next release of that pointer no longer reaches the element.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Pressed", "|B B.Started B.Completed |A A.Started A.Completed")]
	[DataRow("Pressed_Then_Other_Id", "|B B.Started B.Completed |A A.Started A.Completed")]
	[DataRow("Started", "A.Started |B A.Completed B.Started B.Completed |A A.Started A.Completed")]
	[DataRow("Two_Fingers", "A.Started |B A.Completed B.Started B.Completed |Second")]
	public async Task When_Touch_Release_Lost_Then_Next_Press_Ends_Previous_Press(string lost, string expected)
	{
		var id = lost switch
		{
			"Pressed" => 206u,
			"Pressed_Then_Other_Id" => 207u,
			"Started" => 209u,
			_ => 211u,
		};
		var log = new List<string>();
		Border Create(string name)
		{
			var element = new Border { Name = name, Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), ManipulationMode = ManipulationModes.TranslateX };
			element.ManipulationStarted += (_, _) => log.Add($"{name}.Started");
			element.ManipulationCompleted += (_, _) => log.Add($"{name}.Completed");
			element.Tapped += (_, _) => log.Add($"{name}.Tapped");
			element.RightTapped += (_, _) => log.Add($"{name}.RightTapped");
			element.Holding += (_, e) => log.Add($"{name}.Holding({e.HoldingState})");
			return element;
		}
		var a = Create("A");
		var b = Create("B");
		var isOnB = false;
		a.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, _) => { if (isOnB) { log.Add("A.Moved"); } }), handledEventsToo: true);
		a.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => { if (isOnB) { log.Add("A.Released"); } }), handledEventsToo: true);
		var host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { a, b } };
		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = a.GetAbsoluteBounds().GetCenter();
		var second = default(Finger);
		if (lost is "Two_Fingers")
		{
			second = injector.GetFinger(id + 1);
			second.Press(new Point(center.X + 20, center.Y));
		}

		var lostFinger = injector.GetFinger(id);
		lostFinger.Press(center);
		if (lost is "Started")
		{
			lostFinger.MoveBy(30, 0);
		}

		// The old press no longer holds A: none of B's messages reach it, and A is no longer pressed by that pointer.
		log.Add("|B");
		isOnB = true;
		using (var finger = injector.GetFinger(id))
		{
			finger.Press(b.GetAbsoluteBounds().GetCenter());
			if (a.IsPressed(id))
			{
				log.Add("A.StillPressed");
			}
			finger.MoveBy(40, 0);
			finger.Release();
		}
		isOnB = false;
		await TestServices.WindowHelper.WaitForIdle();

		if (second is null)
		{
			log.Add("|A");
			Drag(a, lost is "Pressed_Then_Other_Id" ? id + 1 : id);
		}
		else
		{
			log.Add("|Second");
			second.MoveBy(-30, 0);
			second.Release();
			second.Dispose();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, string.Join(" ", log));

		static void Drag(FrameworkElement element, uint id)
		{
			using var finger = InputInjector.TryCreate()!.GetFinger(id);
			finger.Press(element.GetAbsoluteBounds().GetCenter());
			finger.MoveBy(40, 0);
			finger.Release();
		}
	}

	// The element that captured the pointer loses it, as on a cancel: it doesn't take the next press of that id.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Button", "|B A.CaptureLost B.Released B.Tapped")]
	[DataRow("ToggleSwitch", "|B A.CaptureLost B.Released B.Tapped")]
	[DataRow("CapturePointer", "|B A.CaptureLost B.Released")]
	public async Task When_Touch_Release_Lost_On_Captured_Element_Then_Next_Press_Not_Taken(string element, string expected)
	{
		var id = element switch
		{
			"Button" => 214u,
			"ToggleSwitch" => 215u,
			_ => 216u,
		};
		var log = new List<string>();
		var isOnB = false;
		FrameworkElement a = element switch
		{
			"Button" => new Button { Content = "A", Width = 100, Height = 100 },
			"ToggleSwitch" => new ToggleSwitch(),
			_ => new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) },
		};
		switch (a)
		{
			case Button button:
				button.Click += (_, _) => log.Add("A.Click");
				break;
			case ToggleSwitch toggle:
				toggle.Toggled += (_, _) => log.Add("A.Toggled");
				break;
			default:
				a.PointerPressed += (_, e) => a.CapturePointer(e.Pointer);
				break;
		}
		a.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => log.Add("A.CaptureLost")), handledEventsToo: true);
		a.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, _) => { if (isOnB) { log.Add("A.Moved"); } }), handledEventsToo: true);
		a.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => log.Add("A.Released")), handledEventsToo: true);
		var b = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		b.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => log.Add("B.Released")), handledEventsToo: true);
		b.Tapped += (_, _) => log.Add("B.Tapped");
		var host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { a, b } };
		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var bounds = a.GetAbsoluteBounds();
		injector.GetFinger(id).Press(new Point(bounds.X + 30, bounds.Y + bounds.Height / 2));
		await TestServices.WindowHelper.WaitForIdle();

		log.Add("|B");
		isOnB = true;
		using (var finger = injector.GetFinger(id))
		{
			finger.Press(b.GetAbsoluteBounds().GetCenter());
			if (element is "CapturePointer")
			{
				finger.MoveBy(40, 0);
			}
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, string.Join(" ", log));
	}

	// A handler run when the old press ends can remove the element the new press hit: the press then goes to what is there now.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Touch_Release_Lost_And_Its_End_Removes_Element_Under_Next_Press_Then_Press_Not_Dropped()
	{
		const uint id = 217;
		var log = new List<string>();
		var a = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), ManipulationMode = ManipulationModes.TranslateX };
		var b = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { a, b } };
		var root = new Grid { Name = "root", Width = 400, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		a.ManipulationStarted += (_, _) => log.Add("A.Started");
		a.ManipulationCompleted += (_, _) =>
		{
			log.Add("A.Completed");
			host.Children.Remove(b);
		};
		root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => log.Add("root.Pressed")), handledEventsToo: true);
		root.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"root.Tapped({(e.OriginalSource as FrameworkElement)?.Name})")), handledEventsToo: true);
		await UITestHelper.Load(root);
		var bCenter = b.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var lostFinger = injector.GetFinger(id);
		lostFinger.Press(a.GetAbsoluteBounds().GetCenter());
		lostFinger.MoveBy(30, 0);
		await TestServices.WindowHelper.WaitForIdle();

		log.Add("|B");
		using (var finger = injector.GetFinger(id))
		{
			finger.Press(bCenter);
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("root.Pressed A.Started |B A.Completed root.Pressed root.Tapped(root)", string.Join(" ", log));
	}

	// A hold of the lost press ends with it: a started one is canceled, and a pending one never starts.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Pending", 227, "|B B.Tapped")]
	[DataRow("Started", 228, "A.Holding(Started) |B A.Holding(Canceled) B.Tapped")]
	public async Task When_Touch_Release_Lost_During_Hold_Then_Next_Press_Ends_Hold(string lost, int id, string expected)
	{
		var log = new List<string>();
		Border Create(string name)
		{
			var element = new Border { Name = name, Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
			element.Holding += (_, e) => log.Add($"{name}.Holding({e.HoldingState})");
			element.Tapped += (_, _) => log.Add($"{name}.Tapped");
			return element;
		}
		var a = Create("A");
		var b = Create("B");
		var host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { a, b } };
		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = a.GetAbsoluteBounds().GetCenter();
		var ended = false;
		try
		{
			injector.GetFinger((uint)id).Press(center);
			if (lost is "Started")
			{
				await TestServices.WindowHelper.WaitFor(() => log.Count > 0, timeoutMS: 5000, message: "The hold should start");
			}

			log.Add("|B");
			using (var finger = injector.GetFinger((uint)id))
			{
				finger.Press(b.GetAbsoluteBounds().GetCenter());
				finger.Release();
			}
			ended = true;
			await Task.Delay(1500); // Past the hold delay
			await TestServices.WindowHelper.WaitForIdle();
		}
		finally
		{
			if (!ended)
			{
				injector.GetFinger((uint)id).Release(center);
			}
		}

		Assert.AreEqual(expected, string.Join(" ", log));
	}

	// The manipulation completes where the lost press left it, not where the next press of that pointer is.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Touch_Release_Lost_While_Manipulating_Then_Completed_Where_It_Was()
	{
		const uint id = 229;
		var log = new List<string>();
		var a = new Border { Name = "A", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), ManipulationMode = ManipulationModes.TranslateX };
		var b = new Border { Name = "B", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		a.ManipulationStarted += (_, _) => log.Add("A.Started");
		a.ManipulationCompleted += (_, e) => log.Add($"A.Completed({e.Cumulative.Translation.X:0})");
		b.Tapped += (_, _) => log.Add("B.Tapped");
		var host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { a, b } };
		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = a.GetAbsoluteBounds().GetCenter();
		var ended = false;
		try
		{
			var lostFinger = injector.GetFinger(id);
			lostFinger.Press(center);
			lostFinger.MoveBy(30, 0);
			await TestServices.WindowHelper.WaitForIdle();

			log.Add("|B");
			using (var finger = injector.GetFinger(id))
			{
				finger.Press(b.GetAbsoluteBounds().GetCenter());
				finger.Release();
			}
			ended = true;
			await TestServices.WindowHelper.WaitForIdle();
		}
		finally
		{
			if (!ended)
			{
				injector.GetFinger(id).Release(center);
			}
		}

		Assert.AreEqual("A.Started |B A.Completed(30) B.Tapped", string.Join(" ", log));
	}

	// A press that a light-dismiss flyout lets through is a press of the element under it, also for the gestures it raises.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Press_Passed_Through_Flyout_Overlay_Then_Gesture_From_Element_Under_It()
	{
		var (host, element) = CreateElementWithRoom();
		var anchor = new Border { Name = "anchor", Width = 20, Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
		host.Children.Add(anchor);
		var log = new List<string>();
		host.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"Tapped({NameOf(e.OriginalSource)})")), handledEventsToo: true);
		// So the release no longer hits the pressed element: the tap still comes from it.
		element.PointerPressed += (_, _) => element.Margin = new Thickness(150, 0, 0, 0);
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 40 }, Placement = FlyoutPlacementMode.Bottom, OverlayInputPassThroughElement = host };
		await UITestHelper.Load(host);
		try
		{
			flyout.ShowAt(anchor);
			await TestServices.WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The flyout should open");
			await TestServices.WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.Press(element.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitForIdle();
			mouse.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("Tapped(e)", string.Join(" ", log));
		}
		finally
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// Like WinUI, a hold raised from a move (past the hold delay before the timers ticked) is raised once, from the deepest element.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Hold_Recognized_From_Move_Off_Pressed_Child_Then_Raised_Once_From_Child()
	{
		var log = new List<string>();
		var (host, parent, child) = CreateNested();
		parent.Children.Add(new Border { Name = "sibling", Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(50, 0, 0, 0) });
		child.Holding += (_, e) => log.Add($"child.Holding:{e.HoldingState}({NameOf(e.OriginalSource)})");
		parent.Holding += (_, e) => log.Add($"parent.Holding:{e.HoldingState}({NameOf(e.OriginalSource)})");
		host.AddHandler(UIElement.ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, e) => log.Add($"ContextRequested({NameOf(e.OriginalSource)})")), handledEventsToo: true);
		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger(222);
		var bounds = child.GetAbsoluteBounds();
		finger.Press(new Point(bounds.Right - 3, bounds.Y + 25));
		// Synchronous: the holding timers can't tick before this move, whose timestamp is past the hold delay, onto the sibling.
		finger.MoveBy(6, 0, steps: 1, stepOffsetInMilliseconds: 900);
		log.Add("|afterMove");
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(1200);
		log.Add("|release");
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(
			"child.Holding:Started(child) parent.Holding:Started(child) ContextRequested(child) |afterMove |release child.Holding:Canceled(child) parent.Holding:Canceled(child)",
			string.Join(" ", log));
	}

	// Like WinUI, the menu a hold opened is undone only when the pointer is cancelled or taken (PointerInputProcessor::ProcessPointerInput).
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(0, false)]
	[DataRow(14, false)]
	[DataRow(0, true)]
	[DataRow(14, true)]
	public async Task When_Hold_Opened_Menu_Then_Released_Then_Menu_Stays_Open(int move, bool inPopup)
	{
		var (host, element) = CreateElementWithRoom();
		var flyout = AttachMenu(element);
		var log = new List<string>();
		element.ContextCanceled += (_, _) => log.Add("ContextCanceled");
		var popup = inPopup ? new Popup { Child = host, IsLightDismissEnabled = true } : null;
		await UITestHelper.Load<FrameworkElement>(popup is null ? host : new Grid { Width = 600, Height = 400, Children = { popup } });
		try
		{
			if (popup is not null)
			{
				popup.IsOpen = true;
				await TestServices.WindowHelper.WaitForLoaded(element);
				await TestServices.WindowHelper.WaitForIdle();
			}

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger(218);
			finger.Press(element.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The hold should open the menu");
			if (move > 0)
			{
				finger.MoveBy(move, 0); // Out of the tap range
				await TestServices.WindowHelper.WaitForIdle();
			}
			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsTrue(flyout.IsOpen, "The menu should stay open once the finger is lifted");
			Assert.AreEqual("", string.Join(" ", log));
		}
		finally
		{
			flyout.Hide();
			if (popup is not null)
			{
				popup.IsOpen = false;
			}
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Border", 219, false, "Started Canceled")]
	[DataRow("Captured", 230, true, "Started Canceled")] // Unlike WinUI, which keeps the menu open while an element has the pointer captured
	[DataRow("Button", 236, false, "Started Canceled")] // It loses its capture to the menu, which takes the focus
	[DataRow("ToggleButton", 237, false, "Started Canceled")]
	[DataRow("RepeatButton", 238, false, "Started Canceled")]
	[DataRow("Button_Menu_Without_Focus", 239, true, "Started Canceled")] // It keeps its capture
	[DataRow("Button_Second_Hold", 240, false, "Started Completed Started Canceled")] // The first hold's menu was closed after its release
	public async Task When_Hold_Opened_Menu_Then_Panned_Then_Menu_Closes(string kind, int id, bool capturedWhileOpen, string expectedHold)
	{
		var (host, border) = CreateElementWithRoom();
		FrameworkElement element = border;
		if (kind is "Captured")
		{
			border.PointerPressed += (_, e) => border.CapturePointer(e.Pointer);
		}
		else if (kind.StartsWith("Button", StringComparison.Ordinal) || kind is "ToggleButton" or "RepeatButton")
		{
			element = kind switch
			{
				"ToggleButton" => new ToggleButton(),
				"RepeatButton" => new RepeatButton(),
				_ => new Button(),
			};
			((ContentControl)element).Content = kind;
			element.Width = element.Height = 100;
			border.Child = element;
		}
		MenuFlyout flyout;
		if (kind is "Button_Menu_Without_Focus")
		{
			flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "one" } } };
			element.ContextRequested += (_, e) =>
			{
				e.Handled = true;
				flyout.ShowAt(element, new FlyoutShowOptions { ShowMode = FlyoutShowMode.Transient });
			};
		}
		else
		{
			flyout = AttachMenu(element);
		}
		var hold = new List<string>();
		element.Holding += (_, e) => hold.Add($"{e.HoldingState}");
		var sv = new ScrollViewer { Width = 400, Height = 300, Content = new StackPanel { Children = { host, new Border { Height = 3000 } } } };
		await UITestHelper.Load(sv);
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger((uint)id);
			if (kind is "Button_Second_Hold")
			{
				finger.Press(element.GetAbsoluteBounds().GetCenter());
				await TestServices.WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The first hold should open the menu");
				finger.Release();
				await TestServices.WindowHelper.WaitForIdle();
				flyout.Hide();
				await TestServices.WindowHelper.WaitFor(() => !flyout.IsOpen, message: "The menu should close");
				await TestServices.WindowHelper.WaitForIdle();
			}
			finger.Press(element.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The hold should open the menu");
			await TestServices.WindowHelper.WaitForIdle();
			var captured = element.PointerCaptures?.Count > 0;
			for (var i = 0; i < 8; i++)
			{
				finger.MoveBy(0, -10);
				await TestServices.WindowHelper.WaitForIdle();
			}
			var whilePanning = $"open={flyout.IsOpen} scrolled={sv.VerticalOffset > 0}";
			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(
				$"captured={capturedWhileOpen} open=False scrolled=True {expectedHold}",
				$"captured={captured} {whilePanning} {string.Join(" ", hold)}");
		}
		finally
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Hold_Opened_Menu_On_ListViewItem_Then_List_Panned_Then_Menu_Closes()
	{
		var list = new ListView { Width = 300, Height = 300, ItemsSource = Enumerable.Range(0, 50).Select(i => $"Item {i}").ToArray() };
		await UITestHelper.Load(list);
		var item = (ListViewItem)list.ContainerFromIndex(1);
		var flyout = AttachMenu(item);
		var sv = list.FindFirstDescendant<ScrollViewer>() ?? throw new InvalidOperationException("No ScrollViewer in the ListView");
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger(241);
			finger.Press(item.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The hold should open the menu");
			for (var i = 0; i < 8; i++)
			{
				finger.MoveBy(0, -10);
				await TestServices.WindowHelper.WaitForIdle();
			}
			var whilePanning = $"open={flyout.IsOpen} scrolled={sv.VerticalOffset > 0}";
			finger.Release();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("open=False scrolled=True", whilePanning);
		}
		finally
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// The last row: the hold of an earlier press ended with its release, so a later pan takes nothing from it.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Release", "")]
	[DataRow("Pan", "ContextCanceled")]
	[DataRow("Cancel", "ContextCanceled")]
	[DataRow("Drag", "ContextCanceled")]
	[DataRow("Moved_Then_Released_Then_Pan", "")]
	public async Task When_Hold_Request_Handled_Without_Menu_Then_ContextCanceled_Only_If_Pointer_Taken(string then, string expected)
	{
		const uint id = 220;
		var (host, element) = CreateElementWithRoom();
		var log = new List<string>();
		var requested = false;
		var dragStarted = false;
		element.CanDrag = then is "Drag";
		element.DragStarting += (_, _) => dragStarted = true;
		element.ContextRequested += (_, e) => (requested, e.Handled) = (true, true);
		host.ContextCanceled += (_, _) => log.Add("ContextCanceled");
		var sv = new ScrollViewer { Width = 400, Height = 300, Content = new StackPanel { Children = { host, new Border { Height = 3000 } } } };
		await UITestHelper.Load<FrameworkElement>(then is "Drag" ? host : sv);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = element.GetAbsoluteBounds().GetCenter();
		var finger = injector.GetFinger(id);
		finger.Press(center);
		await TestServices.WindowHelper.WaitFor(() => requested, timeoutMS: 5000, message: "The hold should request the menu");
		if (then is "Pan")
		{
			await PanUp(finger);
		}
		if (then is "Moved_Then_Released_Then_Pan")
		{
			finger.MoveBy(14, 0); // Out of the tap range: the hold is canceled, but the pointer stays with the element.
			await TestServices.WindowHelper.WaitForIdle();
		}
		if (then is "Drag")
		{
			// Injected timestamps only advance by the given offsets: a touch drag starts only once the finger rested past the hold delay.
			finger.MoveBy(1, 0, steps: 1, stepOffsetInMilliseconds: 1000);
			finger.MoveBy(100, 0, steps: 10, stepOffsetInMilliseconds: 10);
			await TestServices.WindowHelper.WaitFor(() => dragStarted, timeoutMS: 5000, message: "Moving after the hold should start a drag");
			await Task.Delay(200);
		}
		if (then is "Cancel")
		{
			InjectCancel(injector, id, center);
		}
		else
		{
			finger.Release();
			finger.Dispose();
		}
		await TestServices.WindowHelper.WaitForIdle();

		if (then is "Moved_Then_Released_Then_Pan")
		{
			using var other = injector.GetFinger(id);
			other.Press(center);
			await PanUp(other);
			other.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsGreaterThan(0, sv.VerticalOffset, "The ScrollViewer should have scrolled");
		}

		Assert.AreEqual(expected, string.Join(" ", log));
	}

	// The request of a hold whose release never came ends with that press: a later pan has nothing to undo.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Touch_Release_Lost_After_Hold_Request_Then_Next_Pan_Raises_No_ContextCanceled()
	{
		const uint id = 231;
		var (host, element) = CreateElementWithRoom();
		var log = new List<string>();
		var requested = false;
		element.ContextRequested += (_, e) => (requested, e.Handled) = (true, true);
		host.ContextCanceled += (_, e) => log.Add($"ContextCanceled({NameOf(e.OriginalSource)})");
		var sv = new ScrollViewer { Width = 400, Height = 300, Content = new StackPanel { Children = { host, new Border { Height = 3000 } } } };
		await UITestHelper.Load(sv);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = element.GetAbsoluteBounds().GetCenter();
		injector.GetFinger(id).Press(center);
		await TestServices.WindowHelper.WaitFor(() => requested, timeoutMS: 5000, message: "The hold should request the menu");

		using (var finger = injector.GetFinger(id))
		{
			finger.Press(center.Offset(200, 0));
			await PanUp(finger);
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsGreaterThan(0, sv.VerticalOffset, "The ScrollViewer should have scrolled");
		Assert.AreEqual("", string.Join(" ", log));
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Touch_Release_Lost_After_Hold_Opened_Menu_Then_Scrolling_Other_Flyout_Keeps_It_Open()
	{
		const uint id = 232;
		var (host, element) = CreateElementWithRoom();
		var menu = AttachMenu(element);
		var content = new ScrollViewer { Width = 100, Height = 100, Content = new Border { Width = 100, Height = 2000, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) } };
		var other = new Flyout { Content = content };
		await UITestHelper.Load(host);
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			injector.GetFinger(id).Press(element.GetAbsoluteBounds().GetCenter());
			await TestServices.WindowHelper.WaitFor(() => menu.IsOpen, timeoutMS: 5000, message: "The hold should open the menu");
			menu.Hide();
			await TestServices.WindowHelper.WaitFor(() => !menu.IsOpen, message: "The menu should close");
			await TestServices.WindowHelper.WaitForIdle();

			other.ShowAt(element);
			await TestServices.WindowHelper.WaitFor(() => other.IsOpen, message: "The other flyout should open");
			await TestServices.WindowHelper.WaitForLoaded(content);
			await TestServices.WindowHelper.WaitForIdle();
			using (var finger = injector.GetFinger(id))
			{
				finger.Press(content.GetAbsoluteBounds().GetCenter());
				await PanUp(finger);
				finger.Release();
			}
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("open=True scrolled=True", $"open={other.IsOpen} scrolled={content.VerticalOffset > 0}");
		}
		finally
		{
			menu.Hide();
			other.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// Another pointer pressed and released during the hold doesn't end it: the pan still undoes the request.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Mouse", 233)]
	[DataRow("Finger", 234)]
	public async Task When_Other_Pointer_Released_During_Hold_Then_Pan_Raises_ContextCanceled(string other, int id)
	{
		var (host, element) = CreateElementWithRoom();
		var log = new List<string>();
		var requested = false;
		element.ContextRequested += (_, e) => (requested, e.Handled) = (true, true);
		host.ContextCanceled += (_, e) => log.Add($"ContextCanceled({NameOf(e.OriginalSource)})");
		var sv = new ScrollViewer { Width = 400, Height = 300, Content = new StackPanel { Children = { host, new Border { Height = 3000 } } } };
		await UITestHelper.Load(sv);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var center = element.GetAbsoluteBounds().GetCenter();
		using (var finger = injector.GetFinger((uint)id))
		{
			finger.Press(center);
			await TestServices.WindowHelper.WaitFor(() => requested, timeoutMS: 5000, message: "The hold should request the menu");
			if (other is "Mouse")
			{
				using var mouse = injector.GetMouse();
				mouse.Press(center.Offset(200, 0));
				mouse.Release();
			}
			else
			{
				using var second = injector.GetFinger(235);
				second.Press(center.Offset(200, 0));
				second.Release();
			}
			await PanUp(finger);
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("ContextCanceled(e)", string.Join(" ", log));
	}

	// The press of an element that got no release, as its container collapsed during the press, still ends with that release or cancel,
	// also when a direct manipulation took the pointer: no hold of that press is raised later.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("Released", 223)]
	[DataRow("Canceled", 224)]
	[DataRow("Redirected_Then_Released", 225)]
	[DataRow("Redirected_Then_Canceled", 226)]
	public async Task When_Container_Collapsed_While_Pressed_Then_Press_Ends_Without_Late_Hold(string then, int id)
	{
		var (host, element) = CreateElementWithRoom();
		var container = new Grid { Name = "container", Background = new SolidColorBrush(Microsoft.UI.Colors.Green) };
		host.Children.Remove(element);
		container.Children.Add(element);
		host.Children.Add(container);
		var flyout = AttachMenu(host);
		var log = new List<string>();
		container.Holding += (_, e) => log.Add($"container.Holding:{e.HoldingState}");
		var redirected = then.StartsWith("Redirected", StringComparison.Ordinal);
		VisualInteractionSource source = null;
		element.PointerPressed += (_, e) =>
		{
			container.Visibility = Visibility.Collapsed;
			source?.TryRedirectForManipulation(e.GetCurrentPoint(null));
		};
		await UITestHelper.Load(host);
		if (redirected)
		{
			var visual = ElementCompositionPreview.GetElementVisual(host);
			var tracker = InteractionTracker.Create(visual.Compositor);
			tracker.MinPosition = new(-1000);
			tracker.MaxPosition = new(1000);
			source = VisualInteractionSource.Create(visual);
			source.PositionXSourceMode = InteractionSourceMode.EnabledWithoutInertia;
			source.PositionYSourceMode = InteractionSourceMode.EnabledWithoutInertia;
			tracker.InteractionSources.Add(source);
			await TestServices.WindowHelper.WaitForIdle();
		}

		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var center = element.GetAbsoluteBounds().GetCenter();
			var finger = injector.GetFinger((uint)id);
			finger.Press(center);
			if (redirected)
			{
				// Enough to start the direct manipulation, still in the tap range: the container's hold stays pending.
				finger.MoveBy(10, 0, steps: 1);
				center = center.Offset(10, 0);
			}
			if (then.EndsWith("Canceled", StringComparison.Ordinal))
			{
				InjectCancel(injector, (uint)id, center);
			}
			else
			{
				finger.Release();
				finger.Dispose();
			}
			await Task.Delay(1500); // Past the hold delay
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual("open=False", $"open={flyout.IsOpen} {string.Join(" ", log)}".Trim());
		}
		finally
		{
			flyout.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// Pressing doesn't take an explicit capture that no earlier press of that pointer left behind.
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Captured_From_PointerEntered_Then_Press_Keeps_Capture()
	{
		var (host, element) = CreateElementWithRoom();
		var log = new List<string>();
		element.PointerEntered += (_, e) => element.CapturePointer(e.Pointer);
		element.PointerCaptureLost += (_, _) => log.Add("Lost");
		element.PointerReleased += (_, _) => log.Add("Released");
		await UITestHelper.Load(host);
		var center = element.GetAbsoluteBounds().GetCenter();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using (var finger = injector.GetFinger(221))
		{
			finger.Press(center);
			finger.MoveTo(center.Offset(200, 0));
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("Released Lost", string.Join(" ", log));
	}

	private static async Task PanUp(Finger finger)
	{
		for (var i = 0; i < 6; i++)
		{
			finger.MoveBy(0, -6);
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	private static void Pan(uint id, Point from, double x, double y)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger(id);
		finger.Press(from);
		finger.MoveBy(x, y);
		finger.Release();
	}

	private static async Task<(Border border, ScrollViewer sv, InteractionTracker tracker, VisualInteractionSource source)> LoadTrackerAndScrollViewer()
	{
		var border = new Border { Width = 200, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var sv = new ScrollViewer
		{
			Width = 150,
			Height = 200,
			IsScrollInertiaEnabled = false,
			Content = new Border { Width = 150, Height = 3000, Background = new SolidColorBrush(Microsoft.UI.Colors.Green) },
		};
		var root = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { border, sv } };
		await UITestHelper.Load(root);

		var visual = ElementCompositionPreview.GetElementVisual(border);
		var tracker = InteractionTracker.Create(visual.Compositor);
		tracker.MinPosition = new(-1000);
		tracker.MaxPosition = new(1000);
		var source = VisualInteractionSource.Create(visual);
		source.PositionXSourceMode = InteractionSourceMode.EnabledWithoutInertia;
		source.PositionYSourceMode = InteractionSourceMode.EnabledWithoutInertia;
		tracker.InteractionSources.Add(source);
		await TestServices.WindowHelper.WaitForIdle();

		return (border, sv, tracker, source);
	}

	// More items than fit, so that the container of a removed item is reused for one that comes into view.
	// The press hits that container rather than its content, which can be created again for the new item.
	private static (Grid host, ObservableCollection<string> items, Action<object> setSource) CreateItems(string control)
	{
		var items = new ObservableCollection<string>(Enumerable.Range(0, 60).Select(i => $"i{i}"));
		var template = (DataTemplate)XamlReader.Load(
			$$"""
			<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<Border Width="100" Height="40" Background="LightGray" IsHitTestVisible="{{control is "ItemsRepeater"}}">
					<TextBlock Text="{Binding}" />
				</Border>
			</DataTemplate>
			""");
		FrameworkElement view;
		Action<object> setSource;
		switch (control)
		{
			case "ItemsRepeater":
				var repeater = new ItemsRepeater { ItemTemplate = template };
				view = new ScrollViewer { Content = repeater };
				setSource = source => repeater.ItemsSource = source;
				break;
			case "TabView":
				var tabs = new TabView { IsAddTabButtonVisible = false };
				view = tabs;
				setSource = source => tabs.TabItemsSource = source;
				break;
			default:
				ItemsControl list = control switch
				{
					"ListView" => new ListView(),
					"GridView" => new GridView(),
					"FlipView" => new FlipView(),
					_ => throw new ArgumentOutOfRangeException(nameof(control)),
				};
				list.ItemTemplate = template;
				view = list;
				setSource = source => list.ItemsSource = source;
				break;
		}
		setSource(items);

		var host = new Grid { Name = "host", Width = 300, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { view } };
		return (host, items, setSource);
	}

	private static (string item, Point position) GetPressedItem(Grid host)
	{
		// The second item, or the first if only that one is visible (FlipView).
		var pressed = GetVisibleItems(host).Where(item => item.name is "i0" or "i1").MaxBy(item => item.name);
		return (pressed.name, pressed.bounds.GetCenter());
	}

	private static void RecyclePressedItem(ObservableCollection<string> items, Action<object> setSource, string pressed, bool newSource)
	{
		if (newSource)
		{
			setSource(Enumerable.Range(0, 60).Select(i => $"n{i}").ToList());
		}
		else
		{
			items.Remove(pressed);
		}
	}

	private static async Task<(FrameworkElement view, Action change)> LoadCalendar()
	{
		var calendar = new CalendarView { MinDate = new DateTimeOffset(new DateTime(2020, 1, 1)), MaxDate = new DateTimeOffset(new DateTime(2030, 1, 1)) };
		await UITestHelper.Load(new Grid { Width = 320, Height = 380, Children = { calendar } });
		calendar.SetDisplayDate(new DateTimeOffset(new DateTime(2025, 6, 1)));
		await TestServices.WindowHelper.WaitForIdle();

		return (calendar, () => calendar.SetDisplayDate(new DateTimeOffset(new DateTime(2025, 7, 1))));
	}

	private static async Task<(FrameworkElement view, Action change)> LoadYearSelector()
	{
		var picker = new DatePicker { UseNativeStyle = false, SelectedDate = new DateTimeOffset(new DateTime(2024, 6, 15)) };
		await UITestHelper.Load(picker);
		await DateTimePickerHelper.OpenDateTimePicker(picker);
		var (_, _, selector) = await DateTimePickerHelper.GetDayMonthYearLoopingSelectorsFromOpenFlyout();
		await TestServices.WindowHelper.WaitForIdle();
		var scrollViewer = selector.GetAllChildren().OfType<ScrollViewer>().First();

		return (selector, () => scrollViewer.ChangeView(null, scrollViewer.VerticalOffset - 30 * selector.ItemHeight, null, disableAnimation: true));
	}

	// The day of the calendar, or the year of the picker, the element belongs to.
	private static string DateOf(object element)
	{
		for (var current = element as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
		{
			switch (current)
			{
				case CalendarViewDayItem day:
					return day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
				case LoopingSelectorItem { Content: DatePickerFlyoutItem year }:
					return year.PrimaryText;
			}
		}

		return "none";
	}

	private static void LogItems(UIElement host, List<string> log)
	{
		host.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"Tapped({ItemOf(e.OriginalSource)})")), handledEventsToo: true);
		host.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler((_, e) => log.Add($"RightTapped({ItemOf(e.OriginalSource)})")), handledEventsToo: true);
		host.AddHandler(UIElement.ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, e) => log.Add($"ContextRequested({ItemOf(e.OriginalSource)})")), handledEventsToo: true);
	}

	private static string ItemAt(Point position, Grid host)
		=> GetVisibleItems(host).Where(item => item.bounds.Contains(position)).Select(item => item.name).SingleOrDefault("none");

	private static IEnumerable<(string name, Rect bounds)> GetVisibleItems(Grid host)
		=> from container in host.GetAllChildren().OfType<FrameworkElement>()
		   where container is SelectorItem || VisualTreeHelper.GetParent(container) is ItemsRepeater
		   let bounds = container.GetAbsoluteBounds()
		   where container.DataContext is string && host.GetAbsoluteBounds().Contains(bounds.GetCenter())
		   select ((string)container.DataContext, bounds);

	private static string ItemOf(object element)
		=> (element as FrameworkElement)?.DataContext as string ?? NameOf(element);

	private static void LogTaps(UIElement element, List<string> log, string prefix = "")
	{
		element.Tapped += (_, e) => log.Add($"{prefix}Tapped({NameOf(e.OriginalSource)})");
		element.RightTapped += (_, e) => log.Add($"{prefix}RightTapped({NameOf(e.OriginalSource)})");
		element.ContextRequested += (_, e) => log.Add($"{prefix}ContextRequested({NameOf(e.OriginalSource)})");
	}

	private static void Press(Mouse mouse, Point position, bool rightButton)
	{
		if (rightButton)
		{
			mouse.PressRight(position);
		}
		else
		{
			mouse.Press(position);
		}
	}

	// A 50x50 child without handlers, at the top left of a 100x100 parent.
	private static (Grid host, Grid parent, Border child) CreateNested()
	{
		var child = new Border { Name = "child", Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var parent = new Grid { Name = "parent", Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { child } };
		var host = new Grid { Name = "host", Width = 400, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { parent } };

		return (host, parent, child);
	}

	// A 100x100 element, with 300 px of room on its right still in the host.
	private static (Grid host, Border element) CreateElementWithRoom()
	{
		var element = new Border
		{
			Name = "e",
			Width = 100,
			Height = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var host = new Grid
		{
			Name = "host",
			Width = 400,
			Height = 200,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { element },
		};

		return (host, element);
	}

	private static MenuFlyout AttachMenu(UIElement element)
	{
		var flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "one" }, new MenuFlyoutItem { Text = "two" } } };
		element.ContextFlyout = flyout;
		return flyout;
	}

	private static void InjectCancel(InputInjector injector, uint id, Point at)
		=> injector.InjectTouchInput(
		[
			new InjectedInputTouchInfo
			{
				PointerInfo = new InjectedInputPointerInfo
				{
					PointerId = id,
					PixelLocation = new() { PositionX = (int)at.X, PositionY = (int)at.Y },
					PointerOptions = InjectedInputPointerOptions.Update | InjectedInputPointerOptions.Canceled,
				},
			},
		]);

	private static string NameOf(object element)
		=> element is FrameworkElement { Name: { Length: > 0 } name } ? name : element?.GetType().Name ?? "null";
}
#endif
