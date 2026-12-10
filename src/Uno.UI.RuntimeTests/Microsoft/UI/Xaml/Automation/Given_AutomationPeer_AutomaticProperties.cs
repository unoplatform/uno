#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

[TestClass]
public class Given_AutomationPeer_AutomaticProperties
{
#if __SKIA__
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Peer_Created_While_Owner_Disabled_Then_Reenabling_Raises_IsEnabled()
	{
		var button = new Button { Content = "Export", IsEnabled = false };
		await UITestHelper.Load(button);

		var listener = new CapturingListener();
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
			Assert.IsNotNull(peer);

			button.IsEnabled = true;

			CollectionAssert.Contains(listener.Changes, (peer, AutomationElementIdentifiers.IsEnabledProperty, (object)false, (object)true),
				"A peer created while its owner is disabled must report the owner being re-enabled.");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Selected_Item_Container_Recycled_Then_IsSelected_Raised()
	{
		var sut = new ListBox { Width = 200, Height = 200, ItemsSource = Enumerable.Range(0, 1000).Select(i => $"Item {i}").ToArray() };
		await UITestHelper.Load(sut);
		// Uno specific: the stacking strategy that the panel borrows keeps the first item's container pinned, so another one is selected.
		sut.SelectedIndex = 2;
		await UITestHelper.WaitForIdle();

		var scrollViewer = sut.FindFirstDescendant<ScrollViewer>()!;
		var listener = new CapturingListener();
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await UITestHelper.WaitForIdle();
			scrollViewer.ChangeView(null, 0, null, disableAnimation: true);
			await UITestHelper.WaitForIdle();

			// WinUI raises the event for the IsSelected changes of a container (SelectorItem::OnIsSelectedChanged), and
			// Selector::PrepareContainerForItemOverride sets it for the item that a recycled container now shows.
			var changes = listener.Changes.Where(change => change.Property == SelectionItemPatternIdentifiers.IsSelectedProperty).ToArray();
			Assert.IsTrue(changes.Any(change => Equals(change.NewValue, false)), "Expected the recycled container to raise IsSelected=false.");
			Assert.IsTrue(changes.Any(change => Equals(change.NewValue, true)), "Expected the container prepared for the selected item to raise IsSelected=true.");
			Assert.AreEqual(2, sut.SelectedIndex);
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Item_Selected_Then_IsSelected_Raised()
	{
		var sut = new ListBox { Width = 200, Height = 200, ItemsSource = new[] { "a", "b" } };
		await UITestHelper.Load(sut);

		var listener = new CapturingListener();
		AutomationPeer.TestAutomationPeerListener = listener;
		try
		{
			sut.SelectedIndex = 1;
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(1, listener.Changes.Count(change => change.Property == SelectionItemPatternIdentifiers.IsSelectedProperty && Equals(change.NewValue, true)));
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private sealed class CapturingListener : IAutomationPeerListener
	{
		public List<(AutomationPeer Peer, AutomationProperty Property, object OldValue, object NewValue)> Changes { get; } = new();

		public bool ListenerExistsHelper(AutomationEvents eventId) => true;

		public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }

		public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }

		public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child) { }

		public void NotifyInvalidatePeer(AutomationPeer peer) { }

		public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue)
			=> Changes.Add((peer, automationProperty, oldValue, newValue));

		public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId) { }

		public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData) { }
	}
#endif
}
