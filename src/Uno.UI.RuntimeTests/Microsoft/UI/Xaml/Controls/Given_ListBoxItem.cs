using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ListBoxItem
{
	[TestMethod]
	public async Task When_Selected_And_Selection_Not_Active_Then_SelectedUnfocused()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			list.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Normal", GetCommonState(items[0]));
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));

			list.SelectedIndex = 2;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Normal", GetCommonState(items[1]));
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[2]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // IsSelectionActive can't be set on WinUI.
	public async Task When_Selection_Active_Changed_Then_Selected_Items_Follow()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			list.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));

#if HAS_UNO
			list.IsSelectionActive = true;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Selected", GetCommonState(items[1]));

			list.IsSelectionActive = false;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));
#endif
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Selected_Item_Focused_Then_Selection_Not_Active()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			list.SelectedIndex = 1;
			items[1].Focus(FocusState.Pointer);
			await WindowHelper.WaitForIdle();

			// Only the ListBox itself being focused activates the selection, not one of its items.
			Assert.AreEqual(FocusState.Pointer, items[1].FocusState);
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Disabled_Then_Disabled_Unless_Content_Is_Control(bool contentIsControl)
	{
		var (list, items) = CreateList();
		items[1].Content = contentIsControl ? new Button { Content = "Button" } : "Text";

		try
		{
			await UITestHelper.Load(list);

			items[1].IsEnabled = false;
			await WindowHelper.WaitForIdle();

			// A Control content shows its own disabled state, so the item stays Normal.
			Assert.AreEqual(contentIsControl ? "Normal" : "Disabled", GetCommonState(items[1]));

			// The template has no SelectedDisabled state, so the disabled state is kept.
			items[1].IsSelected = true;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(contentIsControl ? "Normal" : "Disabled", GetCommonState(items[1]));

			items[1].IsEnabled = true;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR && !WINAPPSDK
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI's InputInjector rejects the DevTools mouse input (E_INVALIDARG).
	public async Task When_Mouse_Over_Pressed_And_Released_Then_States_Follow()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(items[1].GetAbsoluteCenter());
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("PointerOver", GetCommonState(items[1]));

			mouse.Press();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Pressed", GetCommonState(items[1]));
			Assert.AreEqual(-1, list.SelectedIndex);

			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, list.SelectedIndex);
			Assert.AreEqual("SelectedPointerOver", GetCommonState(items[1]));
			Assert.AreEqual(FocusState.Pointer, items[1].FocusState);

			// The item, not the ListBox, got the focus, so the selection isn't active.
			mouse.MoveTo(items[1].GetAbsoluteCenter() with { Y = items[1].GetAbsoluteCenter().Y + 200 });
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR && !WINAPPSDK
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI's InputInjector rejects the DevTools mouse input (E_INVALIDARG).
	public async Task When_Pressed_And_Exited_Then_Not_Selected()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.Press(items[1].GetAbsoluteCenter());
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Pressed", GetCommonState(items[1]));

			// Without capture, leaving the item ends the press.
			mouse.MoveTo(items[2].GetAbsoluteCenter());
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Normal", GetCommonState(items[1]));

			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(-1, list.SelectedIndex);
			Assert.AreEqual("PointerOver", GetCommonState(items[2]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR && !WINAPPSDK
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI's InputInjector rejects the DevTools mouse input (E_INVALIDARG).
	public async Task When_Right_Clicked_Then_Not_Selected()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// Only a left press arms the item, so the RightTapped which follows has nothing to perform.
			mouse.PressRight(items[1].GetAbsoluteCenter());
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("PointerOver", GetCommonState(items[1]));

			mouse.ReleaseRight();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(-1, list.SelectedIndex);
			Assert.AreEqual("PointerOver", GetCommonState(items[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
#if WINAPPSDK
	[Ignore("KeyboardHelper raises the key events on Uno only.")]
#endif
	public async Task When_Focused_Then_Focused_Index_Follows()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			items[2].Focus(FocusState.Keyboard);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(FocusState.Keyboard, items[2].FocusState);
			Assert.AreEqual("Normal", GetCommonState(items[2]));

			// The ListBox moves the focus from the focused item.
			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(FocusState.Keyboard, items[3].FocusState);
			Assert.AreEqual(3, list.SelectedIndex);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Collapsed_And_Shown_Then_State_Reset()
	{
		var (list, items) = CreateList();

		try
		{
			await UITestHelper.Load(list);

			items[1].IsSelected = true;
			await WindowHelper.WaitForIdle();

			items[1].Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			items[1].Visibility = Visibility.Visible;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("SelectedUnfocused", GetCommonState(items[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static (ListBox List, ListBoxItem[] Items) CreateList()
	{
		var items = Enumerable.Range(0, 5).Select(i => new ListBoxItem { Content = $"Item {i}" }).ToArray();
		var list = new ListBox { Width = 200 };
		foreach (var item in items)
		{
			list.Items.Add(item);
		}

		return (list, items);
	}

	private static string GetCommonState(ListBoxItem item)
	{
		var root = (FrameworkElement)VisualTreeHelper.GetChild(item, 0);
		var group = VisualStateManager.GetVisualStateGroups(root).Single(g => g.Name == "CommonStates");

		return group.CurrentState?.Name ?? "Normal";
	}
}
