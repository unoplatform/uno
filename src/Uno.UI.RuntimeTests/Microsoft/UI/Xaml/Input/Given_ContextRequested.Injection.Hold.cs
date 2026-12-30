#if __SKIA__
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using SamplesApp.UITests;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

public partial class Given_ContextRequested_Injection
{
	// The menu opens while the finger is still down and covers it: the lift lands on the menu, not on the element which recognized the hold.
	[TestMethod]
	[DataRow("ContextFlyout", "none", false)]
	[DataRow("ContextFlyout", "none", true)]
	[DataRow("ContextFlyout", "never", false)]
	[DataRow("ContextFlyout", "selectable", false)]
	[DataRow("ContextFlyout", "wasSelectable", false)]
	[DataRow("ContextFlyout", "wasSelectable", true)]
	[DataRow("ShowAt", "none", false)]
	[DataRow("ShowAt", "never", false)]
	[DataRow("ShowAt", "selectable", false)]
	[DataRow("ShowAt", "wasSelectable", false)]
	[DataRow("ShowAt", "wasSelectable", true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Touch_Hold_Opens_Menu_Then_Lift_In_Place_Keeps_It_Open(string menu, string child, bool rightToLeft)
	{
		var (root, border, _, _, holdings, taps) = await LoadHoldTarget(menu, child, rightToLeft);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");

		using (var finger = injector.GetFinger())
		{
			finger.Press(border.GetAbsoluteBounds().GetCenter());
			await UITestHelper.WaitFor(() => IsAnyPopupOpen(root), timeoutMS: 5000, message: "The hold did not open a menu.");
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			Assert.IsTrue(IsAnyPopupOpen(root), $"The menu closed when the finger was lifted in place. Holding: {string.Join(", ", holdings)}");
			Assert.AreEqual(HoldingState.Completed, holdings.LastOrDefault(), $"Holding: {string.Join(", ", holdings)}");
			// A plain text child passes its release up to the owner, and a touch hold then right-taps, as on WinUI.
			var expectedTaps = child is "never" or "wasSelectable" ? new[] { "owner.RightTapped(Touch)", "parent.RightTapped(Touch)" } : [];
			CollectionAssert.AreEqual(expectedTaps, taps, $"Taps: {string.Join(", ", taps)}");
		}
		finally
		{
			CloseAllPopups(root);
		}
	}

	// A hold is judged by where the contact ends: the owner doesn't see the moves made over the menu. A hold that slides away
	// and comes back within the tap range completes, where WinUI cancels it on the slide.
	[TestMethod]
	[DataRow(false, false)]
	[DataRow(true, false)]
	[DataRow(false, true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Touch_Hold_Opens_Menu_Then_Moves_It_Ends_By_Where_It_Is_Lifted(bool rightToLeft, bool comesBack)
	{
		var (root, border, _, _, holdings, taps) = await LoadHoldTarget("ContextFlyout", "none", rightToLeft);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");

		using (var finger = injector.GetFinger())
		{
			var center = border.GetAbsoluteBounds().GetCenter();
			finger.Press(center);
			await UITestHelper.WaitFor(() => IsAnyPopupOpen(root), timeoutMS: 5000, message: "The hold did not open a menu.");
			finger.MoveTo(new Point(center.X + 120, center.Y));
			if (comesBack)
			{
				finger.MoveTo(center);
			}
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			Assert.AreEqual(comesBack ? HoldingState.Completed : HoldingState.Canceled, holdings.LastOrDefault(), $"Holding: {string.Join(", ", holdings)}");
			Assert.AreEqual(comesBack, IsAnyPopupOpen(root), "The menu is open only when the hold ends where it started.");
			Assert.AreEqual(0, taps.Count, $"A hold is not a tap: {string.Join(", ", taps)}");
		}
		finally
		{
			CloseAllPopups(root);
		}
	}

	// The Button captures the pointer, so the child which recognized the hold never gets the release itself.
	[TestMethod]
	[DataRow("touch")]
	[DataRow("pen")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Hold_On_Child_Of_Button_Then_Lift_In_Place_Completes(string device)
	{
		var child = new Border { Width = 150, Height = 50, Background = new SolidColorBrush(Colors.LightGray) };
		var button = new Button { Content = child, Width = 200, Height = 80 };
		var holdings = new List<HoldingState>();
		child.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) => holdings.Add(e.HoldingState)), handledEventsToo: true);
		var taps = new List<string>();
		TrackTaps(child, "child", taps);
		var root = new Grid { Width = 400, Height = 300, Children = { button } };
		await UITestHelper.Load(root);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");

		var pointer = device == "touch" ? (IInjectedPointer)injector.GetFinger() : injector.GetPen();
		try
		{
			pointer.Press(child.GetAbsoluteBounds().GetCenter());
			await UITestHelper.WaitFor(() => holdings.Contains(HoldingState.Started), timeoutMS: 5000, message: "No hold started.");
			pointer.Release();
		}
		finally
		{
			(pointer as IDisposable)?.Dispose();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(HoldingState.Completed, holdings.LastOrDefault(), $"Holding: {string.Join(", ", holdings)}");
		Assert.AreEqual(0, taps.Count, $"A hold is not a tap: {string.Join(", ", taps)}");
	}

	// The ListViewItem captures the pointer; the text block's own selection menu opens on the hold and stays open.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Touch_Hold_On_Selectable_TextBlock_In_ListViewItem_Then_Its_Menu_Stays_Open()
	{
		var textBlock = new TextBlock { Text = "some text some text", IsTextSelectionEnabled = true };
		var list = new ListView { Width = 300, Height = 200, Items = { new ListViewItem { Content = textBlock } } };
		var root = new Grid { Width = 400, Height = 300, Children = { list } };
		await UITestHelper.Load(root);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");

		using (var finger = injector.GetFinger())
		{
			finger.Press(textBlock.GetAbsoluteBounds().GetCenter());
			await UITestHelper.WaitFor(() => IsAnyPopupOpen(root), timeoutMS: 5000, message: "The hold did not open a menu.");
			finger.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			Assert.IsTrue(IsAnyPopupOpen(root), "The text block's menu closed when the finger was lifted in place.");
		}
		finally
		{
			CloseAllPopups(root);
		}
	}

	// RichEditBox captures the pen, so its release reaches the box wherever it lands and the hold opens the menu.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Pen_Hold_On_RichEditBox_Lifted_Over_Sibling_Then_Menu_Opens()
	{
		var box = new RichEditBox { Width = 250, Height = 40, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		box.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "some text some text");
		var sibling = new Border { Width = 40, Height = 40, Margin = new Thickness(248, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Colors.LightGray) };
		var holdings = new List<HoldingState>();
		box.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) => holdings.Add(e.HoldingState)), handledEventsToo: true);
		var root = new Grid { Width = 400, Height = 300, Children = { box, sibling } };
		await UITestHelper.Load(root);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");

		var bounds = box.GetAbsoluteBounds();
		var press = new Point(bounds.Right - 5, bounds.Top + 20);
		using (var pen = injector.GetPen())
		{
			pen.Press(press);
			await UITestHelper.WaitFor(() => holdings.Contains(HoldingState.Started), timeoutMS: 5000, message: "No hold started.");
			pen.MoveTo(new Point(press.X + 6, press.Y));
			pen.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			Assert.IsTrue(IsAnyPopupOpen(root), $"Holding: {string.Join(", ", holdings)}");
			Assert.AreEqual(HoldingState.Completed, holdings.LastOrDefault(), $"Holding: {string.Join(", ", holdings)}");
		}
		finally
		{
			CloseAllPopups(root);
		}
	}

	[TestMethod]
	[DataRow("mouse", "none")]
	[DataRow("mouse", "wasSelectable")]
	[DataRow("pen", "none")]
	[DataRow("pen", "wasSelectable")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_Mouse_Or_Pen_Opens_Context_Menu_Then_It_Stays_Open(string device, string child)
	{
		var (root, border, _, flyout, _, _) = await LoadHoldTarget("ContextFlyout", child, rightToLeft: false);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init InputInjector");
		var center = border.GetAbsoluteBounds().GetCenter();

		if (device == "mouse")
		{
			using var mouse = injector.GetMouse();
			mouse.PressRight(center);
			mouse.ReleaseRight();
		}
		else
		{
			using var pen = injector.GetPen();
			await pen.Hold(center);
		}
		await UITestHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "The context menu did not open.");
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			Assert.IsTrue(flyout.IsOpen);
		}
		finally
		{
			CloseAllPopups(root);
		}
	}

	[TestMethod]
	[DataRow("none", false, false)]
	[DataRow("Holding", true, false)]
	[DataRow("RightTapped", false, true)]
	[DataRow("ContextRequested", true, true)]
	[DataRow("ContextFlyout", true, true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_TextBlock_Selection_Disabled_Then_Context_Menu_Gestures_Are_Released(string keptBy, bool keepsHold, bool keepsRightTap)
	{
		var sut = new TextBlock { Text = "some text", IsTextSelectionEnabled = true };
		switch (keptBy)
		{
			case "Holding": sut.Holding += (_, _) => { }; break;
			case "RightTapped": sut.RightTapped += (_, _) => { }; break;
			case "ContextRequested": sut.ContextRequested += (_, _) => { }; break;
			case "ContextFlyout": sut.ContextFlyout = new Flyout { Content = new Button { Content = "item" } }; break;
		}
		await UITestHelper.Load(sut);

		var enabled = GetGestureSettings(sut);
		Assert.AreEqual(GestureSettings.Hold | GestureSettings.RightTap, enabled & (GestureSettings.Hold | GestureSettings.RightTap), $"Enabled: {enabled}");

		sut.IsTextSelectionEnabled = false;

		var disabled = GetGestureSettings(sut);
		Assert.AreEqual(keepsHold, disabled.HasFlag(GestureSettings.Hold), $"Disabled: {disabled}");
		Assert.AreEqual(keepsRightTap, disabled.HasFlag(GestureSettings.RightTap), $"Disabled: {disabled}");
		Assert.AreEqual(enabled & (GestureSettings.Tap | GestureSettings.DoubleTap), disabled & (GestureSettings.Tap | GestureSettings.DoubleTap), $"Enabled: {enabled}, disabled: {disabled}");
	}

	// Selection is on by default for a RichTextBlock: it starts off here so that turning it on runs the path that enables the gestures.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27288")]
	public async Task When_RichTextBlock_Selection_Disabled_Then_Context_Menu_Gestures_Are_Released()
	{
		var paragraph = new Paragraph();
		paragraph.Inlines.Add(new Run { Text = "some text" });
		var sut = new RichTextBlock { IsTextSelectionEnabled = false, Blocks = { paragraph } };
		await UITestHelper.Load(sut);

		sut.IsTextSelectionEnabled = true;
		var enabled = GetGestureSettings(sut);
		Assert.AreEqual(GestureSettings.Hold | GestureSettings.RightTap, enabled & (GestureSettings.Hold | GestureSettings.RightTap), $"Enabled: {enabled}");

		sut.IsTextSelectionEnabled = false;
		var disabled = GetGestureSettings(sut);
		Assert.AreEqual(GestureSettings.None, disabled & (GestureSettings.Hold | GestureSettings.RightTap), $"Disabled: {disabled}");
	}

	private static async Task<(Grid root, Border border, TextBlock textBlock, Flyout flyout, List<HoldingState> holdings, List<string> taps)> LoadHoldTarget(string menu, string child, bool rightToLeft)
	{
		var flyout = new Flyout { Content = new Button { Content = "item" } };
		var border = new Border { Width = 300, Height = 60, Background = new SolidColorBrush(Colors.LightGray) };
		TextBlock textBlock = null;
		if (child != "none")
		{
			textBlock = new TextBlock
			{
				Text = rightToLeft ? "טקסט כלשהו טקסט כלשהו" : "some text some text",
				IsTextSelectionEnabled = child is "selectable" or "wasSelectable",
			};
			border.Child = textBlock;
		}

		if (menu == "ContextFlyout")
		{
			border.ContextFlyout = flyout;
		}
		else
		{
			border.Holding += (_, e) =>
			{
				if (e.HoldingState == HoldingState.Started)
				{
					flyout.ShowAt(border);
				}
			};
		}

		var holdings = new List<HoldingState>();
		border.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) => holdings.Add(e.HoldingState)), handledEventsToo: true);

		var root = new Grid
		{
			Width = 400,
			Height = 300,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			Children = { border },
		};

		var taps = new List<string>();
		TrackTaps(border, "owner", taps);
		TrackTaps(root, "parent", taps);
		await UITestHelper.Load(root);

		if (child == "wasSelectable")
		{
			textBlock!.IsTextSelectionEnabled = false;
		}

		return (root, border, textBlock, flyout, holdings, taps);
	}

	private static void TrackTaps(UIElement element, string name, List<string> taps)
	{
		element.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => taps.Add($"{name}.Tapped({e.PointerDeviceType})")), handledEventsToo: true);
		element.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler((_, e) => taps.Add($"{name}.RightTapped({e.PointerDeviceType})")), handledEventsToo: true);
		element.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, e) => taps.Add($"{name}.DoubleTapped({e.PointerDeviceType})")), handledEventsToo: true);
	}

	private static bool IsAnyPopupOpen(UIElement root)
		=> VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Count > 0;

	private static void CloseAllPopups(UIElement root)
	{
		foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot))
		{
			popup.IsOpen = false;
		}
	}

	// No recognizer yet means no gestures, but a renamed field must fail the test rather than read as None.
	private static GestureSettings GetGestureSettings(UIElement element)
		=> (typeof(UIElement).GetField("_gestures", BindingFlags.NonPublic | BindingFlags.Instance)
			?? throw new InvalidOperationException("UIElement._gestures was not found.")).GetValue(element) is GestureRecognizer recognizer
			? recognizer.GestureSettings
			: GestureSettings.None;
}
#endif
