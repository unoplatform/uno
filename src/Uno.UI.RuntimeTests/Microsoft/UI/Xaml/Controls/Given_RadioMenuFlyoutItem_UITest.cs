#if HAS_UNO
using System.Collections.Generic;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_RadioMenuFlyoutItem_UITest
{
	// Migrated from SamplesApp.UITests RadioMenuFlyoutItemTests.Given_RadioMenuFlyoutItem
	// (BasicTest + SubMenuTest). The Selenium original opened the RadioMenuFlyoutItemPage sample
	// and tapped items; here we invoke items directly (the same click code path) and assert
	// IsChecked. Selection is keyed by GroupName in a thread-static map, so flyout/submenu
	// nesting does not affect the outcome.

	[TestMethod]
	public void When_Invoke_Updates_Checked_State_Per_Group()
	{
		// Default group (no GroupName) — mutually exclusive amongst themselves.
		var red = new RadioMenuFlyoutItem { Text = "Red" };
		var orange = new RadioMenuFlyoutItem { Text = "Orange", IsChecked = true };
		var yellow = new RadioMenuFlyoutItem { Text = "Yellow" };

		// "Size" group — independent of the default group.
		var compact = new RadioMenuFlyoutItem { Text = "Compact", GroupName = "Size", IsChecked = true };
		var normal = new RadioMenuFlyoutItem { Text = "Normal", GroupName = "Size" };
		var expanded = new RadioMenuFlyoutItem { Text = "Expanded", GroupName = "Size" };

		Assert.IsTrue(orange.IsChecked);
		Assert.IsTrue(compact.IsChecked);
		Assert.IsFalse(yellow.IsChecked);
		Assert.IsFalse(expanded.IsChecked);

		// Invoking Yellow checks it and unchecks Orange; the Size group is unaffected.
		yellow.Invoke();
		Assert.IsTrue(yellow.IsChecked);
		Assert.IsFalse(orange.IsChecked);
		Assert.IsFalse(red.IsChecked);
		Assert.IsTrue(compact.IsChecked);

		// Invoking Expanded checks it and unchecks Compact; the default group is unaffected.
		expanded.Invoke();
		Assert.IsTrue(expanded.IsChecked);
		Assert.IsFalse(compact.IsChecked);
		Assert.IsFalse(normal.IsChecked);
		Assert.IsTrue(yellow.IsChecked);

		// Invoking an already-checked radio item must not uncheck it.
		yellow.Invoke();
		Assert.IsTrue(yellow.IsChecked);
		Assert.IsTrue(expanded.IsChecked);
	}

	[TestMethod]
	public void When_Invoke_SubMenu_Item_Shares_Group()
	{
		// All items share "SortGroup"; some at the top level, one nested in a submenu.
		var name = new RadioMenuFlyoutItem { Text = "Name", GroupName = "SortGroup", IsChecked = true };
		var date = new RadioMenuFlyoutItem { Text = "Date", GroupName = "SortGroup" };

		var artistName = new RadioMenuFlyoutItem { Text = "ArtistName", GroupName = "SortGroup" };
		var subMenu = new MenuFlyoutSubItem { Text = "Other" };
		subMenu.Items.Add(artistName);

		Assert.IsTrue(name.IsChecked);

		// The submenu item and the top-level items are mutually exclusive (same group).
		artistName.Invoke();
		Assert.IsTrue(artistName.IsChecked);
		Assert.IsFalse(name.IsChecked);

		date.Invoke();
		Assert.IsTrue(date.IsChecked);
		Assert.IsFalse(artistName.IsChecked);
	}

	// The ToggleState tests can't run on WinUI, which has no public in-process automation listener. The expected
	// sequences were observed on WinUI 2.7.2 with a UI Automation client.

	[TestMethod]
	public void When_Checked_Raises_ToggleState_Before_Unchecking_Previous()
	{
		var first = new RadioMenuFlyoutItem { Text = "First", GroupName = "AutomationOrder", IsChecked = true };
		var second = new RadioMenuFlyoutItem { Text = "Second", GroupName = "AutomationOrder" };

		ToggleStateListener listener = new();
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			second.IsChecked = true;
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
		}

		// WinUI notifies from the hidden ToggleMenuFlyoutItem.IsChecked, which is set before the group is updated.
		CollectionAssert.AreEqual(new[] { "Second:On", "First:Off" }, listener.Changes);
	}

	[TestMethod]
	public void When_Checked_Item_Invoked_Raises_Transient_ToggleState()
	{
		var item = new RadioMenuFlyoutItem { Text = "Item", GroupName = "AutomationReinvoke", IsChecked = true };
		var isCheckedChanges = 0;
		item.RegisterPropertyChangedCallback(RadioMenuFlyoutItem.IsCheckedProperty, (_, _) => isCheckedChanges++);

		ToggleStateListener listener = new();
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			item.Invoke();
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
		}

		// WinUI unchecks the hidden ToggleMenuFlyoutItem.IsChecked and reverts it, without touching the public IsChecked.
		CollectionAssert.AreEqual(new[] { "Item:Off", "Item:On" }, listener.Changes);
		Assert.AreEqual(0, isCheckedChanges);
		Assert.IsTrue(item.IsChecked);
	}

	private sealed class ToggleStateListener : IAutomationPeerListener
	{
		public List<string> Changes { get; } = new();

		public bool ListenerExistsHelper(AutomationEvents eventId) => true;

		public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue)
		{
			if (automationProperty == TogglePatternIdentifiers.ToggleStateProperty)
			{
				Changes.Add($"{((RadioMenuFlyoutItem)((FrameworkElementAutomationPeer)peer).Owner).Text}:{newValue}");
			}
		}

		public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }

		public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }

		public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer child) { }

		public void NotifyInvalidatePeer(AutomationPeer peer) { }

		public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId) { }

		public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData) { }
	}
}
#endif
