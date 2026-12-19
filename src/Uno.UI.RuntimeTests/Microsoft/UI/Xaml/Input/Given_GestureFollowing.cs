#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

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
	public async Task When_Hold_Button_In_ListViewItem_Then_Click_Raised_Once_Without_ItemClick()
	{
		var clicks = 0;
		var itemClicks = 0;
		var list = new ListView { IsItemClickEnabled = true, SelectionMode = ListViewSelectionMode.Single };
		var button = new Button { Content = "Hold me", Width = 150, Height = 60 };
		button.Click += (_, _) => clicks++;
		list.Items.Add(button);
		list.ItemClick += (_, _) => itemClicks++;

		await UITestHelper.Load(list);

		using var finger = Injector.GetFinger();
		await finger.Hold(button.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, clicks);
		Assert.AreEqual(0, itemClicks);
	}
}
#endif
