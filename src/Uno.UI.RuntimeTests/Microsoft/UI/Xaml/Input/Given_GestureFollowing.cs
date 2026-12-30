// Skia only: the WinAppSDK test head doesn't define HAS_INPUT_INJECTOR, so injected-input tests don't run there.
#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using AccentColorOverride = Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents.Given_Hyperlink.AccentColorOverride;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

/// <summary>
/// On WinUI, the PointerReleased of a touch or pen hold reports that a RightTapped follows (PointerRoutedEventArgs.GestureFollowing):
/// the controls skip their release action and run it when the RightTapped is not handled (https://github.com/unoplatform/uno/issues/25673).
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_GestureFollowing
{
	private static InputInjector Injector => InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");

	[TestMethod]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Pen)]
	public async Task When_Hold_Button_Then_Click_Raised_After_RightTapped(PointerDeviceType device)
	{
		var events = new List<string>();
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => events.Add("Click");
		button.PointerReleased += (_, _) => events.Add("PointerReleased");
		button.RightTapped += (_, _) => events.Add("RightTapped");

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		var pointer = Injector.GetPointer(device);
		using var scope = pointer as IDisposable;
		await pointer.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "PointerReleased", "RightTapped", "Click" }, events, string.Join(", ", events));
		Assert.IsFalse(button.IsPressed);
	}

	[TestMethod]
	public async Task When_Hold_Button_And_No_Listener_Then_Click_Raised_Once()
	{
		var clicks = 0;
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => clicks++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		using var finger = Injector.GetFinger();
		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
		Assert.IsFalse(button.IsPressed);
	}

	[TestMethod]
	public async Task When_Hold_Button_And_Ancestor_Listens_To_RightTapped_Then_Click_Raised_Once()
	{
		var clicks = 0;
		var rightTapped = 0;
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		var host = new Border { Child = button };
		button.Click += (_, _) => clicks++;
		host.RightTapped += (_, _) => rightTapped++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		using var finger = Injector.GetFinger();
		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
		Assert.AreEqual(1, rightTapped);
	}

	[TestMethod]
	public async Task When_Hold_Button_And_RightTapped_Handled_Then_No_Click()
	{
		var clicks = 0;
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		var host = new Border { Child = button };
		button.Click += (_, _) => clicks++;
		host.RightTapped += (_, e) => e.Handled = true;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		using var finger = Injector.GetFinger();
		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, clicks);
		Assert.IsFalse(button.IsPressed);

		// The hold must not leave the button in a state where the next tap is lost.
		finger.Press(button.GetAbsoluteCenter());
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
	}

	[TestMethod]
	public async Task When_Tap_Button_Then_Click_Raised_On_Release_Without_RightTapped()
	{
		var events = new List<string>();
		var button = new Button { Content = "Tap me", Width = 150, Height = 60 };
		button.Click += (_, _) => events.Add("Click");
		button.RightTapped += (_, _) => events.Add("RightTapped");

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		using var finger = Injector.GetFinger();
		finger.Press(button.GetAbsoluteCenter());
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "Click" }, events, string.Join(", ", events));
	}

	[TestMethod]
	public async Task When_Hold_Moved_Out_Of_Tap_Range_Then_Click_Raised_On_Release()
	{
		var events = new List<string>();
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => events.Add("Click");
		button.PointerReleased += (_, _) => events.Add("PointerReleased");

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		var center = button.GetAbsoluteCenter();
		using var finger = Injector.GetFinger();
		finger.Press(center);
		finger.MoveTo(new Point(center.X + 40, center.Y), steps: 4, stepOffsetInMilliseconds: 250);
		finger.MoveTo(center, steps: 4, stepOffsetInMilliseconds: 250);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		// No RightTapped follows: the button handles the release itself (PointerReleased isn't raised to the handlers, unlike for a hold).
		CollectionAssert.AreEqual(new[] { "Click" }, events, string.Join(", ", events));
	}

	[TestMethod]
	public async Task When_Hold_ComboBox_Then_Opens()
	{
		var combo = new ComboBox { Width = 200, ItemsSource = new[] { "a", "b", "c" } };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(combo);

		try
		{
			using var finger = Injector.GetFinger();
			await finger.Hold(combo.GetAbsoluteCenter());
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsTrue(combo.IsDropDownOpen);
		}
		finally
		{
			combo.IsDropDownOpen = false;
		}
	}

	[TestMethod]
	public async Task When_Hold_MenuFlyoutItem_Then_Click_Raised_Once()
	{
		var clicks = 0;
		var item = new MenuFlyoutItem { Text = "Item" };
		item.Click += (_, _) => clicks++;
		var flyout = new MenuFlyout { Items = { item } };
		var button = new Button { Content = "Open", Flyout = flyout };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		try
		{
			flyout.ShowAt(button);
			await UITestHelper.WaitFor(() => item.IsLoaded && item.ActualHeight > 0, message: "The menu item did not load.");

			using var finger = Injector.GetFinger();
			await finger.Hold(item.GetAbsoluteCenter());
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks);
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	public async Task When_Hold_CalendarDatePicker_Then_Opens()
	{
		var picker = new CalendarDatePicker { Width = 200 };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(picker);

		try
		{
			using var finger = Injector.GetFinger();
			await finger.Hold(picker.GetAbsoluteCenter());
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsTrue(picker.IsCalendarOpen);
		}
		finally
		{
			picker.IsCalendarOpen = false;
		}
	}

	[TestMethod]
	[DataRow(PointerDeviceType.Touch, false)]
	[DataRow(PointerDeviceType.Touch, true)]
	[DataRow(PointerDeviceType.Pen, false)]
	public async Task When_Hold_Slider_Then_Value_Set_And_Next_Interaction_Works(PointerDeviceType device, bool isRightTappedHandled)
	{
		var slider = new Slider { Width = 300, Minimum = 0, Maximum = 100, Value = 0 };
		var host = new Border { Child = slider };
		var rightTapped = 0;
		host.RightTapped += (_, e) =>
		{
			rightTapped++;
			e.Handled = isRightTappedHandled;
		};

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		var bounds = slider.GetAbsoluteBounds();
		var middle = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
		var pointer = Injector.GetPointer(device);
		using var scope = pointer as IDisposable;

		await pointer.Hold(middle);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, rightTapped);
		Assert.IsTrue(slider.Value is > 30 and < 70, $"Value: {slider.Value}");
		if (!isRightTappedHandled)
		{
			Assert.AreEqual(slider.Value, slider.IntermediateValue);
		}

		// The hold must not leave the pointer captured or the slider pressed.
		var value = slider.Value;
		pointer.Press(new Point(bounds.X + bounds.Width * 0.9, middle.Y));
		pointer.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(slider.Value > value + 20, $"Value: {slider.Value}");
	}

	[TestMethod]
	public async Task When_Two_Fingers_Hold_With_Holding_Timers_Then_Both_Releases_Report_RightTapped()
	{
		var holding = 0;
		var tapped = 0;
		var following = new Dictionary<string, GestureModes>();
		var first = new Button { Content = "First", Width = 150, Height = 60 };
		var second = new Button { Content = "Second", Width = 150, Height = 60 };
		first.PointerReleased += (_, e) => following["first"] = e.GestureFollowing;
		second.PointerReleased += (_, e) => following["second"] = e.GestureFollowing;
		first.Tapped += (_, _) => tapped++;
		second.Tapped += (_, _) => tapped++;
		var host = new StackPanel { Children = { first, second } };
		host.Holding += (_, e) => holding += e.HoldingState is Microsoft.UI.Input.HoldingState.Started ? 1 : 0;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		var injector = Injector;
		using var finger1 = injector.GetFinger(id: 1);
		using var finger2 = injector.GetFinger(id: 2);

		// Only the holding timers see the holds: the pointer timestamps do not advance.
		finger1.Press(first.GetAbsoluteCenter());
		finger2.Press(second.GetAbsoluteCenter());
		await UITestHelper.WaitFor(() => holding == 2, timeoutMS: 5000, message: "Both holds did not raise Holding.");

		finger1.Release();
		finger2.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(GestureModes.RightTapped, following["first"]);
		Assert.AreEqual(GestureModes.RightTapped, following["second"]);
		Assert.AreEqual(0, tapped, "A hold is not a tap.");
	}

	[TestMethod]
	public async Task When_Tap_Then_Hold_And_DoubleTapped_Listened_Then_Release_Does_Not_Report_RightTapped()
	{
		var following = new List<GestureModes>();
		var rightTapped = 0;
		var button = new Button { Content = "Tap then hold", Width = 150, Height = 60 };
		button.DoubleTapped += (_, _) => { };
		button.PointerReleased += (_, e) => following.Add(e.GestureFollowing);
		button.RightTapped += (_, _) => rightTapped++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(button);

		using var finger = Injector.GetFinger();
		var center = button.GetAbsoluteCenter();
		finger.Press(center);
		finger.Release();
		finger.Press(center);
		finger.MoveTo(center, steps: 0, stepOffsetInMilliseconds: 1000);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		// The second press is recognized as a double tap on down: nothing is left to raise for it, so no RightTapped is predicted nor raised.
		Assert.IsFalse(following.Contains(GestureModes.RightTapped), string.Join(", ", following));
		Assert.AreEqual(0, rightTapped);
	}

	[TestMethod]
	public async Task When_Ancestor_DoubleTapped_Across_Children_Then_Hold_On_Second_Reports_RightTapped()
	{
		var doubleTapped = 0;
		var rightTapped = 0;
		var clicks = 0;
		var following = new List<GestureModes>();
		var first = new Button { Content = "First", Width = 150, Height = 60 };
		var second = new Button { Content = "Second", Width = 150, Height = 60 };
		second.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => following.Add(e.GestureFollowing)), handledEventsToo: true);
		second.RightTapped += (_, e) =>
		{
			rightTapped++;
			e.Handled = true;
		};
		second.Click += (_, _) => clicks++;
		var host = new StackPanel { Orientation = Orientation.Horizontal, Children = { first, second } };
		host.DoubleTapped += (_, _) => doubleTapped++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		// On both sides of the edge the buttons share, within the multi-tap range of each other.
		var bounds = second.GetAbsoluteBounds();
		var y = bounds.Y + bounds.Height / 2;

		using var finger = Injector.GetFinger();
		finger.Press(new Point(bounds.X - 3, y));
		finger.Release();
		finger.Press(new Point(bounds.X + 3, y));
		finger.MoveTo(new Point(bounds.X + 3, y), steps: 0, stepOffsetInMilliseconds: 1000);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(1, doubleTapped, "The two presses are a double tap for the ancestor.");
		CollectionAssert.AreEqual(new[] { GestureModes.RightTapped }, following, string.Join(", ", following));
		Assert.AreEqual(1, rightTapped);
		Assert.AreEqual(0, clicks, "A handled RightTapped suppresses the click.");
	}

	[TestMethod]
	public async Task When_Child_Tapped_Then_Parent_Held_Then_Release_Reports_RightTapped()
	{
		var doubleTapped = 0;
		var rightTapped = 0;
		var following = new List<GestureModes>();
		var child = new Border { Width = 50, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left };
		var parent = new Grid { Width = 150, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), Children = { child } };
		parent.DoubleTapped += (_, _) => doubleTapped++;
		parent.PointerReleased += (_, e) => following.Add(e.GestureFollowing);
		var host = new Border { Child = parent };
		host.RightTapped += (_, _) => rightTapped++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		var bounds = child.GetAbsoluteBounds();
		var y = bounds.Y + bounds.Height / 2;

		using var finger = Injector.GetFinger();
		finger.Press(new Point(bounds.Right - 3, y));
		finger.Release();
		finger.Press(new Point(bounds.Right + 3, y));
		finger.MoveTo(new Point(bounds.Right + 3, y), steps: 0, stepOffsetInMilliseconds: 1000);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		// The parent double taps across two elements, which leaves the hold of the pressed one pending.
		Assert.AreEqual(1, doubleTapped);
		CollectionAssert.AreEqual(new[] { GestureModes.None, GestureModes.RightTapped }, following, string.Join(", ", following));
		Assert.AreEqual(1, rightTapped);
	}

	[TestMethod]
	public async Task When_Hold_Hyperlink_Then_RightTapped_Not_Raised_On_The_TextBlock()
	{
		var events = new List<string>();
		var hyperlink = new Hyperlink();
		hyperlink.Inlines.Add(new Run { Text = "A hyperlink to hold" });
		var text = new TextBlock { HorizontalAlignment = HorizontalAlignment.Left };
		text.Inlines.Add(hyperlink);
		var host = new Border { Child = text };
		text.RightTapped += (_, e) => events.Add($"RightTapped from {e.OriginalSource}");

		// Pressing the hyperlink caches its pressed brush, which Given_Hyperlink expects with the default accent.
		using var accent = new AccentColorOverride();
		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		using var finger = Injector.GetFinger();
		await finger.Hold(text.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		// Uno-specific: WinUI raises a RightTapped for this hold and doesn't navigate (its links navigate on Tapped). Uno's hyperlinks
		// navigate on release, so their press completes the gesture instead, and no RightTapped follows.
		CollectionAssert.AreEqual(Array.Empty<string>(), events, string.Join(", ", events));
	}

	[TestMethod]
	public async Task When_Hold_ListViewItem_And_Moved_Out_Of_Tap_Range_Then_No_ItemClick()
	{
		var itemClicks = 0;
		var list = new ListView
		{
			IsItemClickEnabled = true,
			SelectionMode = ListViewSelectionMode.Single,
			ItemsSource = new[] { "0", "1", "2" },
		};
		list.ItemClick += (_, _) => itemClicks++;

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(list);

		var center = ((FrameworkElement)list.ContainerFromIndex(1)).GetAbsoluteCenter();
		using var finger = Injector.GetFinger();
		finger.Press(center);
		finger.MoveTo(new Point(center.X + 40, center.Y), steps: 4, stepOffsetInMilliseconds: 250);
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, itemClicks);
		Assert.AreEqual(-1, list.SelectedIndex);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Hold_Button_In_Item_Then_Click_Raised_Once_Without_ItemClick_And_Button_Keeps_Focus(bool isListBox)
	{
		var clicks = 0;
		var itemClicks = 0;
		Selector list = isListBox ? new ListBox() : new ListView { IsItemClickEnabled = true, SelectionMode = ListViewSelectionMode.Single };
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => clicks++;
		list.Items.Add(button);
		if (list is ListView listView)
		{
			listView.ItemClick += (_, _) => itemClicks++;
		}

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(list);

		using var finger = Injector.GetFinger();
		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
		Assert.AreEqual(0, itemClicks);
		Assert.AreSame(button, FocusManager.GetFocusedElement(list.XamlRoot!));
	}

	[TestMethod]
	public async Task When_Hold_Focused_Button_After_Tap_Outside_Then_Keeps_Focus()
	{
		var clicks = 0;
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => clicks++;
		var empty = new Border { Width = 150, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
		var scrollViewer = new ScrollViewer { Content = new StackPanel { Children = { button, empty } } };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(scrollViewer);

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		// The ScrollViewer handles this release and leaves the focus alone, the pointer manager still sees an unhandled press outside.
		using var finger = Injector.GetFinger();
		finger.Press(empty.GetAbsoluteCenter());
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreSame(button, FocusManager.GetFocusedElement(scrollViewer.XamlRoot!));

		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
		Assert.AreSame(button, FocusManager.GetFocusedElement(scrollViewer.XamlRoot!));
	}

	[TestMethod]
	public async Task When_Hold_Button_Content_And_Ancestor_Listens_Then_Content_Gets_RightTapped_First()
	{
		var events = new List<string>();
		var content = new Border { Width = 100, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var button = new Button { Content = content, Width = 150, Height = 60 };
		var host = new Border { Child = button };
		content.RightTapped += (_, e) =>
		{
			events.Add("Content");
			e.Handled = true;
		};
		host.RightTapped += (_, _) => events.Add("Host");
		button.Click += (_, _) => events.Add("Click");

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);

		using var finger = Injector.GetFinger();
		await finger.Hold(content.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "Content" }, events, string.Join(", ", events));
	}

	[TestMethod]
	[DataRow(PointerDeviceType.Touch)]
	[DataRow(PointerDeviceType.Pen)]
	public async Task When_Hold_ListViewItem_Then_It_Is_Focused_Only_With_Pen(PointerDeviceType device)
	{
		var button = new Button { Content = "Focused", Width = 150, Height = 60 };
		var list = new ListView { ItemsSource = new[] { "0", "1", "2" } };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { button, list } });

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var item = (ListViewItem)list.ContainerFromIndex(1);
		var pointer = Injector.GetPointer(device);
		using var scope = pointer as IDisposable;
		await pointer.Hold(item.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreSame(device == PointerDeviceType.Pen ? (object)item : button, FocusManager.GetFocusedElement(list.XamlRoot!));
	}

	[TestMethod]
	public async Task When_Hold_ListViewItem_With_Pen_Leaving_And_Reentering_It_Then_Focused()
	{
		var button = new Button { Content = "Focused", Width = 150, Height = 60 };
		var list = new ListView { ItemsSource = new[] { "0", "1", "2" } };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { button, list } });

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var item = (ListViewItem)list.ContainerFromIndex(1);
		var bounds = item.GetAbsoluteBounds();
		var nearEdge = new Point(bounds.X + bounds.Width / 2, bounds.Bottom - 2);
		using var pen = Injector.GetPen();
		pen.Press(nearEdge);
		pen.MoveTo(new Point(nearEdge.X, bounds.Bottom + 3), steps: 0, stepOffsetInMilliseconds: 1000);
		pen.MoveTo(nearEdge, steps: 0, stepOffsetInMilliseconds: 0);
		pen.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreSame(item, FocusManager.GetFocusedElement(list.XamlRoot!));
	}

	[TestMethod]
	public async Task When_Two_Fingers_Hold_ListBoxItem_Then_Focused_On_First_Release()
	{
		var button = new Button { Content = "Focused", Width = 150, Height = 60 };
		var list = new ListBox { ItemsSource = new[] { "0", "1", "2" } };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { button, list } });

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var item = (ListBoxItem)list.ContainerFromIndex(1);
		var center = item.GetAbsoluteCenter();
		var injector = Injector;
		using var finger1 = injector.GetFinger(id: 1);
		using var finger2 = injector.GetFinger(id: 2);
		finger1.Press(center);
		finger2.Press(new Point(center.X + 5, center.Y));
		finger1.MoveTo(center, steps: 0, stepOffsetInMilliseconds: 1000);
		finger1.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreSame(item, FocusManager.GetFocusedElement(list.XamlRoot!));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Flyout_Opened_From_Item_Content_RightTapped_Then_Stays_Open(bool isPenHold)
	{
		var flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "Item" } } };
		var content = new Border { Width = 100, Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		content.RightTapped += (_, _) => flyout.ShowAt(content);
		var list = new ListView();
		list.Items.Add(content);

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(list);

		try
		{
			var injector = Injector;
			if (isPenHold)
			{
				using var pen = injector.GetPen();
				await pen.Hold(content.GetAbsoluteCenter());
			}
			else
			{
				using var mouse = injector.GetMouse();
				mouse.PressRight(content.GetAbsoluteCenter());
				mouse.ReleaseRight();
			}

			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsTrue(flyout.IsOpen);
		}
		finally
		{
			flyout.Hide();
		}
	}

	[TestMethod]
	public async Task When_Hold_Outside_The_Focused_Control_Then_It_Loses_Focus()
	{
		var button = new Button { Content = "Focused", Width = 150, Height = 60 };
		var empty = new Border { Width = 150, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };

		using var cleanup = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { button, empty } });

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		using var finger = Injector.GetFinger();
		await finger.Hold(empty.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreNotSame(button, FocusManager.GetFocusedElement(button.XamlRoot!));
	}
}
#endif
