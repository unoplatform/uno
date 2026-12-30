using System;
using System.Collections.Generic;
using System.Linq;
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
/// What an ancestor gets when a double-tap lands on one of its descendants. On WinUI only the deepest element runs a gesture recognizer
/// (CInputServices::IsInteractionSupported), and the second press of a double-tap raises DoubleTapped only, never a Tapped.
/// </summary>
[TestClass]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Input injection only
public class Given_UIElement_DoubleTapAncestor
{
	[Flags]
	public enum Handles
	{
		None = 0,
		Tapped = 1,
		DoubleTapped = 2,
		Both = Tapped | DoubleTapped,
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, Handles.Both, false, "")]
	[DataRow(PointerDeviceType.Mouse, Handles.Both, true, "Tapped:handled DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Mouse, Handles.Tapped, false, "DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.Tapped, true, "Tapped:handled DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.DoubleTapped, false, "Tapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.DoubleTapped, true, "Tapped DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Mouse, Handles.None, false, "Tapped DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.None, true, "Tapped DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.Both, false, "")]
	[DataRow(PointerDeviceType.Touch, Handles.Both, true, "Tapped:handled DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Touch, Handles.Tapped, false, "DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.Tapped, true, "Tapped:handled DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.DoubleTapped, false, "Tapped")]
	[DataRow(PointerDeviceType.Touch, Handles.DoubleTapped, true, "Tapped DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Touch, Handles.None, false, "Tapped DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.None, true, "Tapped DoubleTapped")]
	[DataRow(PointerDeviceType.Pen, Handles.Both, false, "")]
	[DataRow(PointerDeviceType.Pen, Handles.None, false, "Tapped DoubleTapped")]
	public async Task When_DoubleTap_On_Child_Then_Ancestor(PointerDeviceType type, Handles childHandles, bool handledEventsToo, string expected)
	{
		var child = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var ancestor = new Border
		{
			Child = child,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (childHandles.HasFlag(Handles.Tapped))
		{
			child.Tapped += (_, e) => e.Handled = true;
		}
		if (childHandles.HasFlag(Handles.DoubleTapped))
		{
			child.DoubleTapped += (_, e) => e.Handled = true;
		}
		var log = LogAncestor(ancestor, handledEventsToo);

		await UITestHelper.Load(ancestor);
		await DoubleTap(type, child);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// The child is not the hit element but sits above it, as in a templated control: it processes the press before its ancestors do.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, Handles.Both, false, "")]
	[DataRow(PointerDeviceType.Mouse, Handles.Both, true, "Tapped:handled DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Mouse, Handles.Tapped, false, "DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.Tapped, true, "Tapped:handled DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.DoubleTapped, false, "Tapped")]
	[DataRow(PointerDeviceType.Mouse, Handles.DoubleTapped, true, "Tapped DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Mouse, Handles.None, false, "Tapped DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.Both, false, "")]
	[DataRow(PointerDeviceType.Touch, Handles.Both, true, "Tapped:handled DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Touch, Handles.Tapped, false, "DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.Tapped, true, "Tapped:handled DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, Handles.DoubleTapped, false, "Tapped")]
	[DataRow(PointerDeviceType.Touch, Handles.DoubleTapped, true, "Tapped DoubleTapped:handled")]
	[DataRow(PointerDeviceType.Touch, Handles.None, false, "Tapped DoubleTapped")]
	public async Task When_DoubleTap_Below_Child_Then_Ancestor(PointerDeviceType type, Handles childHandles, bool handledEventsToo, string expected)
	{
		var hit = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var child = new Border { Child = hit, Padding = new Thickness(10), Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var ancestor = new Border
		{
			Child = child,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (childHandles.HasFlag(Handles.Tapped))
		{
			child.Tapped += (_, e) => e.Handled = true;
		}
		if (childHandles.HasFlag(Handles.DoubleTapped))
		{
			child.DoubleTapped += (_, e) => e.Handled = true;
		}
		var log = LogAncestor(ancestor, handledEventsToo);

		await UITestHelper.Load(ancestor);
		await DoubleTap(type, hit);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// The third press starts a new tap sequence: it is the child's single tap, not a double-tap of the ancestor.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, false, false)]
	[DataRow(PointerDeviceType.Mouse, false, true)]
	[DataRow(PointerDeviceType.Mouse, true, false)]
	[DataRow(PointerDeviceType.Mouse, true, true)]
	[DataRow(PointerDeviceType.Touch, false, false)]
	[DataRow(PointerDeviceType.Touch, true, true)]
	public async Task When_Child_Handles_Both_And_Triple_Tap_Then_Ancestor_Gets_Nothing(PointerDeviceType type, bool hitBelowChild, bool ancestorRightTapped)
	{
		var hit = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var child = hitBelowChild ? new Border { Child = hit, Padding = new Thickness(10) } : hit;
		var ancestor = new Border
		{
			Child = child,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		child.Tapped += (_, e) => e.Handled = true;
		child.DoubleTapped += (_, e) => e.Handled = true;
		var log = LogAncestor(ancestor, handledEventsToo: false);
		if (ancestorRightTapped)
		{
			// Keeps the ancestor's gesture alive once its tap and double-tap are prevented.
			ancestor.RightTapped += (_, _) => log.Add("RightTapped");
		}

		await UITestHelper.Load(ancestor);
		await Tap(type, hit, count: 3);

		var actual = string.Join(" ", log);
		Assert.AreEqual("", actual, $"Log: {actual}");
	}

	// The ancestor's gesture for the second press starts without tap and double-tap, but its manipulation must still run.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	public async Task When_DoubleTap_Below_Child_And_Drag_Then_Ancestor_Manipulates()
	{
		var hit = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var child = new Border { Child = hit, Padding = new Thickness(10) };
		var ancestor = new Border
		{
			Child = child,
			Padding = new Thickness(100),
			Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray),
			ManipulationMode = ManipulationModes.TranslateX,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		child.Tapped += (_, e) => e.Handled = true;
		child.DoubleTapped += (_, e) => e.Handled = true;
		var log = LogAncestor(ancestor, handledEventsToo: false);
		var manipulations = 0;
		ancestor.ManipulationStarted += (_, _) => manipulations++;

		await UITestHelper.Load(ancestor);
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var finger = injector.GetFinger();
		var center = hit.GetAbsoluteCenter();
		finger.Tap(center);
		finger.Press(center);
		finger.MoveTo(new(center.X + 80, center.Y));
		finger.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(1, manipulations);
		var actual = string.Join(" ", log);
		Assert.AreEqual("", actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	public async Task When_DoubleClick_Button_Then_Ancestor_Gets_Tapped_And_DoubleTapped()
	{
		// WinUI: ButtonBase handles neither Tapped nor DoubleTapped.
		var clicks = 0;
		var button = new Button { Content = "Button" };
		button.Click += (_, _) => clicks++;
		var ancestor = new Border
		{
			Child = button,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var log = LogAncestor(ancestor, handledEventsToo: false);

		await UITestHelper.Load(ancestor);
		await DoubleTap(PointerDeviceType.Mouse, button);

		var actual = string.Join(" ", log);
		Assert.AreEqual("Tapped DoubleTapped", actual, $"Log: {actual}");
		Assert.AreEqual(2, clicks);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	public async Task When_DoubleClick_ListViewItem_Then_Ancestor_Gets_Tapped_And_DoubleTapped()
	{
		// WinUI: ListViewBaseItem handles neither Tapped nor DoubleTapped.
		var listView = new ListView { Width = 200, ItemsSource = new[] { "One", "Two" } };
		var ancestor = new Border
		{
			Child = listView,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var log = LogAncestor(ancestor, handledEventsToo: false);

		await UITestHelper.Load(ancestor);
		var item = (ListViewItem)listView.ContainerFromIndex(1);
		await DoubleTap(PointerDeviceType.Mouse, item);

		var actual = string.Join(" ", log);
		Assert.AreEqual("Tapped DoubleTapped", actual, $"Log: {actual}");
		Assert.AreEqual(1, listView.SelectedIndex);
	}

	[Flags]
	public enum Setup
	{
		None = 0,
		FirstHandlesTapped = 1,
		FirstHandlesBoth = 2,
		ContainerTapped = 4,
		ContainerDoubleTappedOnly = 8,
		AncestorRightTapped = 16,
		AncestorContextFlyout = 32,
		InnerTapped = 64,
	}

	// Quick presses on the first child (F), the other child (O) or the ancestor's background (B). Two presses on two different elements are paired as before,
	// and the elements that process such a press keep their own gestures. A press that is part of a double-tap on one element ends the run of taps of the others.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, "FO", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FO", Setup.FirstHandlesTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FO", Setup.ContainerTapped, "container.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped container.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FB", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FB", Setup.FirstHandlesTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FF", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FF", Setup.ContainerTapped, "container.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FF", Setup.ContainerTapped | Setup.InnerTapped, "container.Tapped inner.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FFO", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped first.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FFO", Setup.FirstHandlesBoth | Setup.AncestorContextFlyout, "first.Tapped first.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOF", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped above.DoubleTapped first.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOO", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FFFF", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped first.DoubleTapped first.Tapped first.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FFO", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOF", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "FOO", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "FFFF", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FO", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FO", Setup.FirstHandlesTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FO", Setup.ContainerTapped, "container.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped container.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FB", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FB", Setup.FirstHandlesTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FF", Setup.None, "ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FF", Setup.ContainerTapped, "container.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FF", Setup.ContainerTapped | Setup.InnerTapped, "container.Tapped inner.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FFO", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped first.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FFO", Setup.FirstHandlesBoth | Setup.AncestorContextFlyout, "first.Tapped first.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FOF", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped above.DoubleTapped first.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FOO", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FFFF", Setup.FirstHandlesBoth | Setup.AncestorRightTapped, "first.Tapped first.DoubleTapped first.Tapped first.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FFO", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FOF", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped ancestor.Tapped above.Tapped")]
	[DataRow(PointerDeviceType.Touch, "FOO", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped other.Tapped ancestor.Tapped above.Tapped ancestor.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "FFFF", Setup.ContainerDoubleTappedOnly, "ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped ancestor.Tapped above.Tapped container.DoubleTapped ancestor.DoubleTapped above.DoubleTapped")]
	public async Task When_Taps_Across_Elements_Then_Each_Gets_Its_Events(PointerDeviceType type, string presses, Setup setup, string expected)
	{
		var log = new List<string>();
		var first = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var other = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var container = new StackPanel { Orientation = Orientation.Horizontal, Children = { first, other } };
		var inner = new Border { Child = container };
		var ancestor = new Border
		{
			Child = inner,
			Padding = new Thickness(0, 0, 0, 20),
			Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
		};
		var above = new Border
		{
			Child = ancestor,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};

		if (setup.HasFlag(Setup.FirstHandlesTapped) || setup.HasFlag(Setup.FirstHandlesBoth))
		{
			first.Tapped += (_, e) =>
			{
				log.Add("first.Tapped");
				e.Handled = true;
			};
		}
		if (setup.HasFlag(Setup.FirstHandlesBoth))
		{
			first.DoubleTapped += (_, e) =>
			{
				log.Add("first.DoubleTapped");
				e.Handled = true;
			};
		}
		other.Tapped += (_, _) => log.Add("other.Tapped");
		if (setup.HasFlag(Setup.ContainerTapped))
		{
			container.Tapped += (_, _) => log.Add("container.Tapped");
		}
		if (setup.HasFlag(Setup.ContainerDoubleTappedOnly))
		{
			container.DoubleTapped += (_, _) => log.Add("container.DoubleTapped");
		}
		if (setup.HasFlag(Setup.InnerTapped))
		{
			inner.Tapped += (_, _) => log.Add("inner.Tapped");
		}
		ancestor.Tapped += (_, _) => log.Add("ancestor.Tapped");
		ancestor.DoubleTapped += (_, _) => log.Add("ancestor.DoubleTapped");
		if (setup.HasFlag(Setup.AncestorRightTapped))
		{
			// Keeps the ancestor's gesture alive once its tap and double-tap are prevented, as a ContextFlyout does.
			ancestor.RightTapped += (_, _) => log.Add("ancestor.RightTapped");
		}
		if (setup.HasFlag(Setup.AncestorContextFlyout))
		{
			ancestor.ContextFlyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "Item" } } };
		}
		above.Tapped += (_, _) => log.Add("above.Tapped");
		above.DoubleTapped += (_, _) => log.Add("above.DoubleTapped");

		await UITestHelper.Load(above);

		// Successive presses alternate between 3 and 6 px from the corner, so each one is within the double-tap distance of the two before it.
		var bounds = first.GetAbsoluteBounds();
		var points = presses.Select((press, i) =>
		{
			var offset = i % 2 == 0 ? 3 : 6;
			return press switch
			{
				'F' => new Point(bounds.Right - offset, bounds.Bottom - offset),
				'O' => new Point(bounds.Right + offset, bounds.Bottom - offset),
				_ => new Point(bounds.Right - offset, bounds.Bottom + offset),
			};
		}).ToArray();
		await TapAt(type, points);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// Quick presses on a list item's text (T) and on the presenter just beside the text (S): two parts of one item.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, "TS", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped list.Tapped")]
	[DataRow(PointerDeviceType.Mouse, "TT", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "TTS", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped item.Tapped list.Tapped")]
	[DataRow(PointerDeviceType.Touch, "TS", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped list.Tapped")]
	[DataRow(PointerDeviceType.Touch, "TT", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "TTS", "item.Tapped list.Tapped item.DoubleTapped list.DoubleTapped item.Tapped list.Tapped")]
	public async Task When_Taps_On_ListViewItem_Text_And_Beside_It(PointerDeviceType type, string presses, string expected)
	{
		var log = new List<string>();
		var listView = new ListView { Width = 200, ItemsSource = new[] { "One", "Two" } };
		await UITestHelper.Load(listView);

		var item = (ListViewItem)listView.ContainerFromIndex(0);
		var text = FindDescendant<TextBlock>(item) ?? throw new InvalidOperationException("No TextBlock in the item");
		item.Tapped += (_, _) => log.Add("item.Tapped");
		item.DoubleTapped += (_, _) => log.Add("item.DoubleTapped");
		listView.Tapped += (_, _) => log.Add("list.Tapped");
		listView.DoubleTapped += (_, _) => log.Add("list.DoubleTapped");
		var sources = new List<object>();
		item.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => sources.Add(e.OriginalSource)), true);

		var textBounds = text.GetAbsoluteBounds();
		var onText = new Point(textBounds.Right - 2, textBounds.Y + 2);
		var besideText = new[]
		{
			new Point(onText.X, textBounds.Y - 3),
			new Point(onText.X + 6, onText.Y),
		}.FirstOrDefault(p => VisualTreeHelper.FindElementsInHostCoordinates(p, item).FirstOrDefault() is { } top && top != text);
		Assert.AreNotEqual(default, besideText, $"No point beside the text within the double-tap distance (text {textBounds}, item {item.GetAbsoluteBounds()})");
		var points = presses.Select((press, i) => press == 'T' ? new Point(onText.X - 2 * (i % 2), onText.Y) : besideText).ToArray();
		await TapAt(type, points);

		Assert.AreEqual(presses.Length, sources.Count);
		for (var i = 0; i < presses.Length; i++)
		{
			Assert.AreEqual(presses[i] == 'T', ReferenceEquals(text, sources[i]), $"Source of press {i}: {sources[i]} at {points[i]} (text {textBounds}, item {item.GetAbsoluteBounds()})");
		}
		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A plain TextBlock double-taps on its own. With a RightTapped handler the ancestor's gesture outlives the TextBlock's tap, so the ancestor
	// keeps the first tap: it pairs it with a press below the text, as before, but not with a second press on the text, which the TextBlock double-taps.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, false, false, "text.Tapped ancestor.Tapped other.Tapped ancestor.Tapped")]
	[DataRow(PointerDeviceType.Mouse, true, false, "text.Tapped ancestor.Tapped text.DoubleTapped ancestor.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, false, true, "text.Tapped ancestor.Tapped ancestor.DoubleTapped other.Tapped ancestor.Tapped")]
	[DataRow(PointerDeviceType.Mouse, true, true, "text.Tapped ancestor.Tapped text.DoubleTapped ancestor.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, false, false, "text.Tapped ancestor.Tapped other.Tapped ancestor.Tapped")]
	[DataRow(PointerDeviceType.Touch, true, false, "text.Tapped ancestor.Tapped text.DoubleTapped ancestor.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, false, true, "text.Tapped ancestor.Tapped ancestor.DoubleTapped other.Tapped ancestor.Tapped")]
	[DataRow(PointerDeviceType.Touch, true, true, "text.Tapped ancestor.Tapped text.DoubleTapped ancestor.DoubleTapped")]
	public async Task When_DoubleTap_On_TextBlock_Then_Below_It(PointerDeviceType type, bool bothOnText, bool ancestorRightTapped, string expected)
	{
		var log = new List<string>();
		var text = new TextBlock { Text = "Text" };
		var other = new Border { Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var ancestor = new Border
		{
			Child = new StackPanel { Children = { text, other } },
			Width = 100,
			Background = new SolidColorBrush(Microsoft.UI.Colors.Green),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		text.Tapped += (_, _) => log.Add("text.Tapped");
		text.DoubleTapped += (_, _) => log.Add("text.DoubleTapped");
		other.Tapped += (_, _) => log.Add("other.Tapped");
		ancestor.Tapped += (_, _) => log.Add("ancestor.Tapped");
		ancestor.DoubleTapped += (_, _) => log.Add("ancestor.DoubleTapped");
		if (ancestorRightTapped)
		{
			ancestor.RightTapped += (_, _) => log.Add("ancestor.RightTapped");
		}
		var sources = new List<object>();
		ancestor.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => sources.Add(e.OriginalSource)), true);

		await UITestHelper.Load(ancestor);

		var textBounds = text.GetAbsoluteBounds();
		var firstPress = new Point(textBounds.X + 5, textBounds.Bottom - 2);
		var secondPress = new Point(firstPress.X, bothOnText ? textBounds.Bottom - 4 : textBounds.Bottom + 3);
		await TapAt(type, firstPress, secondPress);

		Assert.AreEqual(2, sources.Count);
		Assert.AreSame(text, sources[0]);
		Assert.AreEqual(bothOnText, ReferenceEquals(sources[0], sources[1]), $"Second source: {sources[1]} at {secondPress} (text {textBounds})");
		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	public async Task When_DoubleClick_ListViewItem_Then_Item_Gets_One_DoubleTapped()
	{
		var listView = new ListView { Width = 200, ItemsSource = new[] { "One", "Two" } };
		await UITestHelper.Load(listView);

		var item = (ListViewItem)listView.ContainerFromIndex(1);
		var itemDoubleTapped = 0;
		var listDoubleTapped = 0;
		item.DoubleTapped += (_, _) => itemDoubleTapped++;
		listView.DoubleTapped += (_, _) => listDoubleTapped++;

		await DoubleTap(PointerDeviceType.Mouse, item);

		Assert.AreEqual(1, itemDoubleTapped, "item");
		Assert.AreEqual(1, listDoubleTapped, "list");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	public async Task When_DoubleClick_TreeViewItem_Text_Then_Item_Gets_One_DoubleTapped()
	{
		var node = new TreeViewNode { Content = "Two" };
		var treeView = new TreeView { Width = 200, RootNodes = { new TreeViewNode { Content = "One" }, node } };
		await UITestHelper.Load(treeView);

		var item = (TreeViewItem)treeView.ContainerFromNode(node);
		var text = FindDescendant<TextBlock>(item, t => t.Text == "Two");
		Assert.IsNotNull(text);
		var log = new List<string>();
		text.DoubleTapped += (_, _) => log.Add("text");
		item.DoubleTapped += (_, _) => log.Add("item");
		treeView.DoubleTapped += (_, _) => log.Add("tree");

		await DoubleTap(PointerDeviceType.Mouse, text);

		var actual = string.Join(" ", log);
		Assert.AreEqual("text item tree", actual, $"Log: {actual}");
	}

	// WinUI tracks the gestures on the element under the press, whatever captures the pointer (PointerInputProcessor::ProcessPointerInput).
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Ancestor_Captures_The_Press_Then_Child_Gets_Its_Gestures(PointerDeviceType type)
	{
		var (child, above, log) = CreateCapturingAncestor();
		await UITestHelper.Load(above);

		await DoubleTap(type, child);

		// Only the capturing element gets the releases.
		Assert.AreEqual(
			"above.Released child.Tapped above.Tapped child.DoubleTapped above.DoubleTapped above.Released",
			string.Join(" ", log));
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Ancestor_Captures_The_Press_Then_Child_Gets_RightTapped()
	{
		var (child, above, log) = CreateCapturingAncestor();
		await UITestHelper.Load(above);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.MoveTo(child.GetAbsoluteCenter());
		mouse.PressRight();
		mouse.ReleaseRight();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("above.Released child.RightTapped above.RightTapped", string.Join(" ", log));
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Ancestor_Captures_The_Press_And_Pointer_Moves_Away_Then_No_Tapped()
	{
		var (child, above, log) = CreateCapturingAncestor();
		await UITestHelper.Load(above);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		var center = child.GetAbsoluteCenter();
		mouse.Press(center);
		mouse.MoveTo(new Point(center.X + 60, center.Y));
		mouse.Release();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("above.Released", string.Join(" ", log));
	}

	private static (FrameworkElement Child, FrameworkElement Above, List<string> Log) CreateCapturingAncestor()
	{
		var log = new List<string>();
		var child = new Border { Width = 50, Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var above = new Grid { Width = 200, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), Children = { child } };
		foreach (var (element, name) in new[] { ((FrameworkElement)child, "child"), (above, "above") })
		{
			element.PointerReleased += (_, _) => log.Add($"{name}.Released");
			element.Tapped += (_, _) => log.Add($"{name}.Tapped");
			element.DoubleTapped += (_, _) => log.Add($"{name}.DoubleTapped");
			element.RightTapped += (_, _) => log.Add($"{name}.RightTapped");
		}

		above.PointerPressed += (_, e) => Assert.IsTrue(above.CapturePointer(e.Pointer));
		return (child, above, log);
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Element_In_Item_Clicked_Then_Gets_Tapped(bool canDragItems)
	{
		var listView = new ListView { Width = 200, CanDragItems = canDragItems, ItemsSource = new[] { "One", "Two" } };
		await UITestHelper.Load(listView);

		var item = (ListViewItem)listView.ContainerFromIndex(1);
		var text = FindDescendant<TextBlock>(item, t => t.Text == "Two");
		Assert.IsNotNull(text);
		var log = new List<string>();
		text.Tapped += (_, _) => log.Add("text");
		item.Tapped += (_, _) => log.Add("item");
		listView.Tapped += (_, _) => log.Add("list");

		await Tap(PointerDeviceType.Mouse, text, count: 1);

		Assert.AreEqual("text item list", string.Join(" ", log));
		Assert.AreEqual(1, listView.SelectedIndex);
	}

	// The first click removes the pressed element during its release, so its former ancestors never see that release and keep their gesture
	// for the pointer. The next click, far from the first, is a plain tap for every element.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow("button", false, "Click | e.Released above.Released e.Tapped above.Tapped")]
	[DataRow("button", true, "Click | e.Released above.Released e.Tapped above.Tapped")]
	[DataRow("remove", false, "Remove | e.Released above.Released e.Tapped above.Tapped")]
	[DataRow("remove", true, "Remove | e.Released above.Released e.Tapped above.Tapped")]
	[DataRow("keep", false, "e.Released above.Released e.Tapped above.Tapped | e.Released above.Released e.Tapped above.Tapped")]
	[DataRow("keep", true, "e.Released above.Released e.Tapped above.Tapped | e.Released above.Released e.Tapped above.Tapped")]
	public async Task When_Release_Is_Lost_Then_Next_Click_Is_A_Tap(string firstClick, bool doubleTappedOnAbove, string expected)
	{
		var log = new List<string>();
		var e = new Grid { Width = 300, Height = 150, Background = new SolidColorBrush(Microsoft.UI.Colors.Green) };
		FrameworkElement clicked;
		if (firstClick == "button")
		{
			var button = new Button { Content = "X", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			button.Click += (_, _) =>
			{
				log.Add("Click");
				e.Children.Remove(button);
			};
			clicked = button;
		}
		else
		{
			var border = new Border { Width = 50, Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			if (firstClick == "remove")
			{
				border.PointerReleased += (_, _) =>
				{
					log.Add("Remove");
					e.Children.Remove(border);
				};
			}
			clicked = border;
		}
		e.Children.Add(clicked);
		var above = new Border { Child = e, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

		e.Tapped += (_, _) => log.Add("e.Tapped");
		above.Tapped += (_, _) => log.Add("above.Tapped");
		if (doubleTappedOnAbove)
		{
			above.DoubleTapped += (_, _) => log.Add("above.DoubleTapped");
		}
		else
		{
			e.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
		}
		e.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => log.Add("e.Released")), true);
		above.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => log.Add("above.Released")), true);

		await UITestHelper.Load(above);

		var firstPress = clicked.GetAbsoluteCenter();
		var bounds = e.GetAbsoluteBounds();
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var mouse = injector.GetPointer(PointerDeviceType.Mouse);
		using (mouse as IDisposable)
		{
			mouse.Tap(firstPress);
			await TestServices.WindowHelper.WaitForIdle();
			log.Add("|");
			mouse.Tap(new Point(bounds.Right - 20, bounds.Bottom - 20));
		}
		await TestServices.WindowHelper.WaitForIdle();

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A DoubleTapped handler that changes the tree: the release then lands on what is left under the pointer. Like on WinUI, where only the
	// hit element tracks the press, none of the elements the press went through gets a Tapped for it.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, "removeHit", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "removeHit", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "removeAncestor", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "removeAncestor", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "reparentHit", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "reparentHit", "hit.Tapped hit.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "ancestorRemovesHit", "mid.Tapped above.Tapped x.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "ancestorRemovesHit", "mid.Tapped above.Tapped x.DoubleTapped")]
	public async Task When_DoubleTapped_Handler_Changes_Tree_Then_Ancestors_Get_No_Tapped(PointerDeviceType type, string change, string expected)
	{
		var log = new List<string>();
		var hit = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var mid = new Grid { Width = 200, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), Children = { hit } };
		var x = new Border { Child = mid };
		var above = new Border { Child = x, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var spare = new Grid { Width = 200, Height = 100 };
		var root = new StackPanel { Children = { above, spare } };

		mid.Tapped += (_, _) => log.Add("mid.Tapped");
		above.Tapped += (_, _) => log.Add("above.Tapped");
		if (change == "ancestorRemovesHit")
		{
			x.DoubleTapped += (_, _) =>
			{
				log.Add("x.DoubleTapped");
				mid.Children.Remove(hit);
			};
		}
		else
		{
			hit.Tapped += (_, e) =>
			{
				log.Add("hit.Tapped");
				e.Handled = true;
			};
			hit.DoubleTapped += (_, e) =>
			{
				log.Add("hit.DoubleTapped");
				e.Handled = true;
				switch (change)
				{
					case "removeHit":
						mid.Children.Remove(hit);
						break;
					case "removeAncestor":
						x.Child = null;
						break;
					case "reparentHit":
						mid.Children.Remove(hit);
						spare.Children.Add(hit);
						break;
				}
			};
		}

		await UITestHelper.Load(root);
		var center = hit.GetAbsoluteCenter();
		await TapAt(type, center, center);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A DoubleTapped handler added between the two presses (here by the first Tapped) gets the double-tap, as with one there from the start.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, true)]
	[DataRow(PointerDeviceType.Touch, true)]
	[DataRow(PointerDeviceType.Mouse, false)]
	[DataRow(PointerDeviceType.Touch, false)]
	public async Task When_DoubleTapped_Handler_Added_Between_Presses_Then_It_Gets_The_DoubleTap(PointerDeviceType type, bool addedOnFirstTap)
	{
		var log = new List<string>();
		var e = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
		var above = new Border { Child = e, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs args) => log.Add("e.DoubleTapped");
		if (!addedOnFirstTap)
		{
			e.DoubleTapped += OnDoubleTapped;
		}
		e.Tapped += (_, _) =>
		{
			log.Add("e.Tapped");
			if (addedOnFirstTap)
			{
				addedOnFirstTap = false;
				e.DoubleTapped += OnDoubleTapped;
			}
		};
		above.Tapped += (_, _) => log.Add("above.Tapped");

		await UITestHelper.Load(above);
		var center = e.GetAbsoluteCenter();
		await TapAt(type, center, center);

		var actual = string.Join(" ", log);
		Assert.AreEqual("e.Tapped above.Tapped e.DoubleTapped", actual, $"Log: {actual}");
	}

	// DoubleTapped handlers added while the presses are processed. Like on WinUI, where only the hit element tracks the gesture,
	// two presses on one element give one DoubleTapped from the deepest element that pairs them, and it bubbles.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse, "hitReleasedAddsHitDT", "e.Tapped above.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "hitReleasedAddsHitDT", "e.Tapped above.Tapped e.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "abovePressedAddsMidDT", "mid.Tapped above.Tapped mid.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "abovePressedAddsMidDT", "mid.Tapped above.Tapped mid.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "hitTappedAddsHitDT", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "hitTappedAddsHitDT", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "fromStart", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "fromStart", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Mouse, "hitTappedAddsAboveDT", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "hitTappedAddsAboveDT", "e.Tapped above.Tapped e.DoubleTapped above.DoubleTapped")]
	// The hit element's recognizer is created between the presses, so it has no record of the first one and can't pair them:
	// the ancestor does. On WinUI the hit element tracks both presses, and its handler runs too.
	[DataRow(PointerDeviceType.Mouse, "aboveTappedAddsHitDT", "above.Tapped above.DoubleTapped")]
	[DataRow(PointerDeviceType.Touch, "aboveTappedAddsHitDT", "above.Tapped above.DoubleTapped")]
	public async Task When_DoubleTapped_Handler_Added_During_Taps_Then_Deepest_Gets_The_DoubleTap(PointerDeviceType type, string scenario, string expected)
	{
		var log = new List<string>();
		var e = new Border { Width = 100, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var mid = new Grid { Width = 200, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), Children = { e } };
		var above = new Border { Child = mid, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var added = false;
		void AddOnce(UIElement element, string name)
		{
			if (!added)
			{
				added = true;
				element.DoubleTapped += (_, _) => log.Add(name + ".DoubleTapped");
			}
		}

		switch (scenario)
		{
			case "hitReleasedAddsHitDT":
				e.Tapped += (_, _) => log.Add("e.Tapped");
				e.PointerReleased += (_, _) => AddOnce(e, "e");
				break;
			case "abovePressedAddsMidDT":
				mid.Tapped += (_, _) => log.Add("mid.Tapped");
				above.PointerPressed += (_, _) => AddOnce(mid, "mid");
				break;
			case "hitTappedAddsHitDT":
				e.Tapped += (_, _) =>
				{
					log.Add("e.Tapped");
					AddOnce(e, "e");
				};
				break;
			case "fromStart":
				e.Tapped += (_, _) => log.Add("e.Tapped");
				AddOnce(e, "e");
				break;
			case "hitTappedAddsAboveDT":
				e.Tapped += (_, _) =>
				{
					log.Add("e.Tapped");
					AddOnce(above, "above");
				};
				e.DoubleTapped += (_, _) => log.Add("e.DoubleTapped");
				break;
			case "aboveTappedAddsHitDT":
				break;
		}
		above.Tapped += (_, _) =>
		{
			log.Add("above.Tapped");
			if (scenario == "aboveTappedAddsHitDT")
			{
				AddOnce(e, "e");
			}
		};
		if (scenario is not ("hitReleasedAddsHitDT" or "abovePressedAddsMidDT" or "hitTappedAddsAboveDT"))
		{
			above.DoubleTapped += (_, _) => log.Add("above.DoubleTapped");
		}

		await UITestHelper.Load(above);
		var center = e.GetAbsoluteCenter();
		await TapAt(type, center, center);

		var actual = string.Join(" ", log);
		Assert.AreEqual(expected, actual, $"Log: {actual}");
	}

	// A press on a child, then one on its parent beside it: the parent and the element above it each pair the two presses across elements, as before,
	// as the parent's double-tap isn't one of two presses on the same element.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27502")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Press_On_Child_Then_On_Parent_Then_Both_Pair_Across_Elements(PointerDeviceType type)
	{
		var log = new List<string>();
		var child = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.Red), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var parent = new Grid { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Green), Children = { child } };
		var above = new Border { Child = parent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		parent.Tapped += (_, _) => log.Add("parent.Tapped");
		parent.DoubleTapped += (_, _) => log.Add("parent.DoubleTapped");
		above.Tapped += (_, _) => log.Add("above.Tapped");
		above.DoubleTapped += (_, _) => log.Add("above.DoubleTapped");
		// Keeps the gesture of the element above alive once its tap and double-tap are prevented.
		above.RightTapped += (_, _) => log.Add("above.RightTapped");

		await UITestHelper.Load(above);
		var bounds = child.GetAbsoluteBounds();
		await TapAt(type, new Point(bounds.Right - 3, bounds.Bottom - 3), new Point(bounds.Right + 3, bounds.Bottom - 3));

		var actual = string.Join(" ", log);
		Assert.AreEqual("parent.Tapped above.Tapped above.DoubleTapped parent.DoubleTapped above.DoubleTapped", actual, $"Log: {actual}");
	}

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

	private static T FindDescendant<T>(DependencyObject parent, Func<T, bool> predicate = null) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			if (child is T match && (predicate is null || predicate(match)))
			{
				return match;
			}
			if (FindDescendant(child, predicate) is { } found)
			{
				return found;
			}
		}
		return null;
	}

	private static List<string> LogAncestor(UIElement ancestor, bool handledEventsToo)
	{
		var log = new List<string>();
		ancestor.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add(e.Handled ? "Tapped:handled" : "Tapped")), handledEventsToo);
		ancestor.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler((_, e) => log.Add(e.Handled ? "DoubleTapped:handled" : "DoubleTapped")), handledEventsToo);
		return log;
	}

	private static Task DoubleTap(PointerDeviceType type, FrameworkElement element)
		=> Tap(type, element, count: 2);

	private static async Task Tap(PointerDeviceType type, FrameworkElement element, int count)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			for (var i = 0; i < count; i++)
			{
				pointer.Tap(element.GetAbsoluteCenter());
			}
		}

		await TestServices.WindowHelper.WaitForIdle();
	}
}
