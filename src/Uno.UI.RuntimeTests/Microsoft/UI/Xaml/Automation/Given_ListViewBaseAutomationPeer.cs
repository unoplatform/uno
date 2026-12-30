#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

[TestClass]
public class Given_ListViewBaseAutomationPeer
{
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24552")]
	public async Task When_GetChildrenCore_Overridden_With_WinUI_Signature()
	{
		var listView = new CustomPeerListView
		{
			ItemsSource = new[] { "One", "Two", "Three" },
		};
		await UITestHelper.Load(listView);

		var peer = FrameworkElementAutomationPeer.CreatePeerForElement(listView);
		Assert.IsInstanceOfType<CustomListViewAutomationPeer>(peer);

		var children = peer.GetChildren();

		var customPeer = (CustomListViewAutomationPeer)peer;
		Assert.IsTrue(customPeer.GetChildrenCoreCalled);
		Assert.IsNotNull(children);
		Assert.AreEqual(3, children.Count);
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Grouped_Then_Items_Are_Children_Of_Their_Header(bool grid)
	{
		var source = new CollectionViewSource { IsSourceGrouped = true, Source = new[] { new[] { "A1", "A2" }, new[] { "B1" } } };
		ListViewBase list = grid ? new GridView() : new ListView();
		list.Width = 400;
		list.Height = 600;
		list.ItemsSource = source.View;
		list.GroupStyle.Add(new GroupStyle());
		await UITestHelper.Load(list, x => x.ContainerFromIndex(2) is not null);

		var headers = FrameworkElementAutomationPeer.CreatePeerForElement(list).GetChildren()!
			.Where(p => p is ListViewBaseHeaderItemAutomationPeer).ToList();

		var items = headers.Select(h => string.Join(",", h.GetChildren()!.OfType<ItemAutomationPeer>().Select(p => p.Item))).ToList();
		CollectionAssert.AreEqual(new[] { "A1,A2", "B1" }, items);
	}

	private sealed partial class CustomPeerListView : ListView
	{
		protected override AutomationPeer OnCreateAutomationPeer() => new CustomListViewAutomationPeer(this);
	}

	private sealed partial class CustomListViewAutomationPeer : ListViewAutomationPeer
	{
		public CustomListViewAutomationPeer(ListView owner) : base(owner)
		{
		}

		public bool GetChildrenCoreCalled { get; private set; }

		// Must compile with the WinUI signature (IList<AutomationPeer>), not a covariant List<AutomationPeer>.
		protected override IList<AutomationPeer> GetChildrenCore()
		{
			GetChildrenCoreCalled = true;
			return base.GetChildrenCore();
		}
	}
}
