using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Private.Infrastructure;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_RadioMenuFlyoutItem
{
	[TestMethod]
	public void When_AutomationPeer_Reports_Toggle_State()
	{
		// RadioMenuFlyoutItem derives from MenuFlyoutItem (not ToggleMenuFlyoutItem), but must still
		// expose the toggle automation surface, matching WinUI's secret ToggleMenuFlyoutItem base.
		var item = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem();

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
		Assert.IsInstanceOfType(peer, typeof(ToggleMenuFlyoutItemAutomationPeer));

		var toggleProvider = (Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(PatternInterface.Toggle);
		Assert.IsNotNull(toggleProvider);
		Assert.AreEqual(Microsoft.UI.Xaml.Automation.ToggleState.Off, toggleProvider.ToggleState);

		item.IsChecked = true;
		Assert.AreEqual(Microsoft.UI.Xaml.Automation.ToggleState.On, toggleProvider.ToggleState);

		// Invoking a radio item checks it; invoking again keeps it checked (radio never toggles off).
		item.IsChecked = false;
		toggleProvider.Toggle();
		Assert.IsTrue(item.IsChecked);
		toggleProvider.Toggle();
		Assert.IsTrue(item.IsChecked);
	}

	[TestMethod]
	public async Task When_Check_Sequence()
	{
		var item1 = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { GroupName = "group1", IsChecked = true };
		var item2 = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { GroupName = "group1" };
		var item3 = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { GroupName = "group1" };

		var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
		menu.Items.Add(item1);
		menu.Items.Add(item2);
		menu.Items.Add(item3);

		var button = new Microsoft.UI.Xaml.Controls.Button
		{
			Content = "Open Menu"
		};
		FlyoutBase.SetAttachedFlyout(button, menu);
		TestServices.WindowHelper.WindowContent = button;
		await TestServices.WindowHelper.WaitForLoaded(button);
		FlyoutBase.ShowAttachedFlyout(button);
		await TestServices.WindowHelper.WaitForLoaded(item1);
		item1.IsChecked = true;
		Assert.IsTrue(item1.IsChecked);
		Assert.IsFalse(item2.IsChecked);
		Assert.IsFalse(item3.IsChecked);
		item2.IsChecked = true;
		Assert.IsFalse(item1.IsChecked);
		Assert.IsTrue(item2.IsChecked);
		Assert.IsFalse(item3.IsChecked);
		item3.IsChecked = true;
		Assert.IsFalse(item1.IsChecked);
		Assert.IsFalse(item2.IsChecked);
		Assert.IsTrue(item3.IsChecked);
		item1.IsChecked = true;
		Assert.IsTrue(item1.IsChecked);
		item1.IsChecked = false;
		Assert.IsFalse(item1.IsChecked);
		item1.IsChecked = true;
		Assert.IsTrue(item1.IsChecked);
	}

	[TestMethod]
	public async Task When_IsChecked_Set_Before_GroupName_In_Xaml()
	{
		// Reproduces https://github.com/unoplatform/uno/issues/19090.
		// When IsChecked="True" appears before GroupName in XAML, the item must still
		// be registered under the correct group so subsequent selections deselect it.
		var menu = (Microsoft.UI.Xaml.Controls.MenuFlyout)XamlReader.Load(
			"""
			<MenuFlyout xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<RadioMenuFlyoutItem Text="Small" GroupName="SizeGroup" />
				<RadioMenuFlyoutItem Text="Medium" IsChecked="True" GroupName="SizeGroup" />
				<RadioMenuFlyoutItem Text="Large" GroupName="SizeGroup" />
			</MenuFlyout>
			""");

		var small = (Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem)menu.Items[0];
		var medium = (Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem)menu.Items[1];
		var large = (Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem)menu.Items[2];

		var button = new Microsoft.UI.Xaml.Controls.Button { Content = "Open Menu" };
		FlyoutBase.SetAttachedFlyout(button, menu);
		TestServices.WindowHelper.WindowContent = button;
		await TestServices.WindowHelper.WaitForLoaded(button);
		FlyoutBase.ShowAttachedFlyout(button);
		await TestServices.WindowHelper.WaitForLoaded(medium);

		Assert.IsFalse(small.IsChecked);
		Assert.IsTrue(medium.IsChecked);
		Assert.IsFalse(large.IsChecked);

		small.IsChecked = true;
		Assert.IsTrue(small.IsChecked);
		Assert.IsFalse(medium.IsChecked);
		Assert.IsFalse(large.IsChecked);

		large.IsChecked = true;
		Assert.IsFalse(small.IsChecked);
		Assert.IsFalse(medium.IsChecked);
		Assert.IsTrue(large.IsChecked);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_IsChecked_Set_Before_GroupName_Does_Not_Affect_Default_Group()
	{
		// Regression test for the stale-entry scenario also tracked upstream at
		// https://github.com/microsoft/microsoft-ui-xaml/issues/11098.
		// Excluded on WinAppSDK until the upstream issue is fixed.
		// When IsChecked is applied before GroupName in XAML, the item used to leak a registration
		// under the empty default group key. An unrelated item with no GroupName would then
		// incorrectly uncheck it.
		var menuA = (Microsoft.UI.Xaml.Controls.MenuFlyout)XamlReader.Load(
			"""
			<MenuFlyout xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<RadioMenuFlyoutItem Text="A" IsChecked="True" GroupName="GroupA" />
				<RadioMenuFlyoutItem Text="B" GroupName="GroupA" />
			</MenuFlyout>
			""");
		var menuB = (Microsoft.UI.Xaml.Controls.MenuFlyout)XamlReader.Load(
			"""
			<MenuFlyout xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
				<RadioMenuFlyoutItem Text="C" />
			</MenuFlyout>
			""");

		var itemA = (Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem)menuA.Items[0];
		var itemC = (Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem)menuB.Items[0];

		var buttonA = new Microsoft.UI.Xaml.Controls.Button { Content = "A" };
		var buttonB = new Microsoft.UI.Xaml.Controls.Button { Content = "B" };
		FlyoutBase.SetAttachedFlyout(buttonA, menuA);
		FlyoutBase.SetAttachedFlyout(buttonB, menuB);

		var panel = new Microsoft.UI.Xaml.Controls.StackPanel();
		panel.Children.Add(buttonA);
		panel.Children.Add(buttonB);
		TestServices.WindowHelper.WindowContent = panel;
		await TestServices.WindowHelper.WaitForLoaded(panel);

		FlyoutBase.ShowAttachedFlyout(buttonA);
		await TestServices.WindowHelper.WaitForLoaded(itemA);
		Assert.IsTrue(itemA.IsChecked);

		FlyoutBase.ShowAttachedFlyout(buttonB);
		await TestServices.WindowHelper.WaitForLoaded(itemC);

		itemC.IsChecked = true;

		Assert.IsTrue(itemA.IsChecked,
			"ItemA must remain checked because it is in GroupA, not the default '' group.");
		Assert.IsTrue(itemC.IsChecked);
	}

	[TestMethod]
	public void When_GroupName_Is_Null_Uses_Default_Group()
	{
		// In WinUI a null string becomes an empty hstring, so null and "" are the same group.
		var item1 = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { IsChecked = true };
		var item2 = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { GroupName = null };

		item2.IsChecked = true;

		Assert.IsTrue(item2.IsChecked);
		Assert.IsFalse(item1.IsChecked);
	}

	[TestMethod]
	public void When_Checked_Item_Invoked_Keeps_OneWay_Binding()
	{
		var source = new Microsoft.UI.Xaml.Controls.ContentControl { IsEnabled = true };
		var item = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { GroupName = nameof(When_Checked_Item_Invoked_Keeps_OneWay_Binding) };
		item.SetBinding(
			Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem.IsCheckedProperty,
			new Microsoft.UI.Xaml.Data.Binding { Source = source, Path = new PropertyPath("IsEnabled"), Mode = Microsoft.UI.Xaml.Data.BindingMode.OneWay });
		Assert.IsTrue(item.IsChecked);

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
		((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
		Assert.IsTrue(item.IsChecked);

		// Invoking an already checked item doesn't write IsChecked, so the binding is still live.
		source.IsEnabled = false;
		Assert.IsFalse(item.IsChecked);
	}

	[TestMethod]
	[DataRow(true, "Checked")]
	[DataRow(false, "Unchecked")]
	public async Task When_SubItem_AreCheckStatesEnabled(bool isChecked, string expectedState)
	{
		var item = new Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem { Text = "Item", GroupName = nameof(When_SubItem_AreCheckStatesEnabled), IsChecked = isChecked };
		var subItem = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem
		{
			Text = "Sub menu",
			Style = (Style)Application.Current.Resources["RadioMenuFlyoutSubItemStyle"],
		};
		subItem.Items.Add(item);
		Assert.IsTrue(Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem.GetAreCheckStatesEnabled(subItem));

		var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
		menu.Items.Add(subItem);
		var button = new Microsoft.UI.Xaml.Controls.Button { Content = "Open Menu", Flyout = menu };
		try
		{
			TestServices.WindowHelper.WindowContent = button;
			await TestServices.WindowHelper.WaitForLoaded(button);
			menu.ShowAt(button);
			await TestServices.WindowHelper.WaitForLoaded(subItem);
			await TestServices.WindowHelper.WaitForIdle();

			var root = (FrameworkElement)Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(subItem, 0);
			var checkedStates = VisualStateManager.GetVisualStateGroups(root).Single(g => g.Name == "CheckedStates");
			Assert.AreEqual(expectedState, checkedStates.CurrentState?.Name);
		}
		finally
		{
			menu.Hide();
			TestServices.WindowHelper.WindowContent = null;
		}
	}
}
