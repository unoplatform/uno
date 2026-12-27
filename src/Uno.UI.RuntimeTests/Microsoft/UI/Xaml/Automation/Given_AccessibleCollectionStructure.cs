#if HAS_UNO
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;

/// <summary>
/// Skia-WASM semantic DOM of collection controls (tabs, trees, grids of items) and of value/text elements
/// that change after they are added.
/// </summary>
[TestClass]
public class Given_AccessibleCollectionStructure
{
	[TestCleanup]
	public void DisableAccessibilityAfterTest() => DisableAccessibility();

	private static string AncestorRoles(UIElement element)
		=> InvokeBrowserJs($"(function(){{const r=[]; let e=document.getElementById('{GetSemanticElementId(element)}'); e = e && e.parentElement; while (e && e.id !== 'uno-semantics-root') {{ r.push(e.getAttribute('role')||'-'); e = e.parentElement; }} return r.join(','); }})()");

	private static UIElement Container(ListViewBase list, int index) => (UIElement)list.ContainerFromIndex(index);

	private static async Task Show(FrameworkElement content, UIElement waitFor)
	{
		await UITestHelper.Load(content, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(waitFor), timeoutMS: 5000, message: "Timed out waiting for the semantic element.");
		await UITestHelper.WaitForIdle();
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_TabView_Then_Tabs_Are_Tab_Role_Owned_By_The_Tablist()
	{
		var tabs = new TabView { IsAddTabButtonVisible = false, Height = 150 };
		for (var i = 1; i <= 3; i++)
		{
			tabs.TabItems.Add(new TabViewItem { Header = $"Tab {i}", Content = new TextBlock { Text = $"Body {i}" }, IsClosable = false });
		}

		await Show(tabs, (TabViewItem)tabs.TabItems[2]);

		foreach (TabViewItem tab in tabs.TabItems)
		{
			Assert.AreEqual("tab", GetSemanticAttribute(tab, "role"), "A TabViewItem must be a tab, not an option.");
			Assert.IsTrue(AncestorRoles(tab).Split(',').Contains("tablist"), "A tab must be inside the tablist.");
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_TreeView_Then_Nodes_Are_TreeItems_With_Level_And_Expanded()
	{
		var tree = new TreeView { Height = 200 };
		var root = new TreeViewNode { Content = "Root", IsExpanded = true };
		var childA = new TreeViewNode { Content = "Child A" };
		childA.Children.Add(new TreeViewNode { Content = "Grandchild" });
		root.Children.Add(childA);
		root.Children.Add(new TreeViewNode { Content = "Child B" });
		tree.RootNodes.Add(root);

		await UITestHelper.Load(tree, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		var rootItem = (TreeViewItem)tree.ContainerFromNode(root);
		var childItem = (TreeViewItem)tree.ContainerFromNode(childA);
		await UITestHelper.WaitFor(() => SemanticElementExists(childItem), timeoutMS: 5000, message: "Timed out waiting for the tree item semantic elements.");
		await UITestHelper.WaitForIdle();

		Assert.AreEqual("treeitem", GetSemanticAttribute(rootItem, "role"));
		Assert.AreEqual("treeitem", GetSemanticAttribute(childItem, "role"));
		Assert.AreEqual("1", GetSemanticAttribute(rootItem, "aria-level"));
		Assert.AreEqual("2", GetSemanticAttribute(childItem, "aria-level"));
		Assert.AreEqual("true", GetSemanticAttribute(rootItem, "aria-expanded"));
		Assert.AreEqual("false", GetSemanticAttribute(childItem, "aria-expanded"));

		Assert.IsFalse(Array.Exists(AncestorRoles(childItem).Split(','), r => r is "option" or "listbox"), "Tree items must not sit in a listbox.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_GridView_Then_Items_Are_Options_In_A_Listbox()
	{
		var grid = new GridView { Height = 150, ItemsSource = new[] { "g1", "g2", "g3" } };
		await UITestHelper.Load(grid, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(Container(grid, 2)), timeoutMS: 5000, message: "Timed out waiting for the grid item semantic elements.");
		await UITestHelper.WaitForIdle();

		var item = Container(grid, 1);
		Assert.AreEqual("listbox", GetSemanticAttribute(grid, "role"));
		Assert.AreEqual("option", GetSemanticAttribute(item, "role"), "A grid of items has no cells: a row would be invalid ARIA.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_ProgressBar_Then_Value_Attributes_Follow_The_Value()
	{
		var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 40, Width = 200 };
		await Show(bar, bar);

		Assert.AreEqual("progressbar", GetSemanticAttribute(bar, "role"));
		Assert.AreEqual("40", GetSemanticAttribute(bar, "aria-valuenow"));
		Assert.AreEqual("0", GetSemanticAttribute(bar, "aria-valuemin"));
		Assert.AreEqual("100", GetSemanticAttribute(bar, "aria-valuemax"));

		bar.Value = 70;
		await UITestHelper.WaitFor(() => GetSemanticAttribute(bar, "aria-valuenow") == "70", timeoutMS: 5000, message: "aria-valuenow must follow ProgressBar.Value.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_TextBlock_Text_Is_Set_After_It_Is_Added_Then_It_Gets_A_Semantic_Node()
	{
		var late = new TextBlock();
		var anchor = new Button { Content = "anchor" };
		await Show(new StackPanel { Children = { anchor, late } }, anchor);
		Assert.IsFalse(SemanticElementExists(late), "An empty TextBlock has no node.");

		late.Text = "Bound later";
		await UITestHelper.WaitFor(() => SemanticElementExists(late), timeoutMS: 5000, message: "A TextBlock whose text is set after it was added must get a semantic node.");
		Assert.AreEqual("p", GetSemanticElementTagName(late), "Standalone text is a paragraph, as it is when it has text from the start.");
		Assert.AreEqual("Bound later", InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(late)}'); return e ? e.textContent : ''; }})()"));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Items_Are_Added_And_Removed_Then_Item_Nodes_And_Set_Size_Follow()
	{
		var items = new ObservableCollection<string> { "a", "b", "c", "d", "e" };
		var list = new ListView { ItemsSource = items };
		await UITestHelper.Load(list, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(Container(list, 4)), timeoutMS: 5000, message: "Timed out waiting for the list item semantic elements.");
		await UITestHelper.WaitForIdle();

		var first = Container(list, 0);
		var last = Container(list, 4);
		Assert.AreEqual("5", GetSemanticAttribute(first, "aria-setsize"));

		items.RemoveAt(4);
		await UITestHelper.WaitFor(() => GetSemanticAttribute(first, "aria-setsize") == "4", timeoutMS: 5000, message: "aria-setsize must follow a removal.");
		await UITestHelper.WaitFor(() => !SemanticElementExists(last), timeoutMS: 5000, message: $"The node of a removed item must go (label='{GetSemanticAttribute(last, "aria-label")}', posinset='{GetSemanticAttribute(last, "aria-posinset")}').");

		items.Insert(0, "z");
		await UITestHelper.WaitFor(() => GetSemanticAttribute(first, "aria-posinset") == "2", timeoutMS: 5000, message: "aria-posinset of a shifted item must follow an insertion.");
		Assert.AreEqual("5", GetSemanticAttribute(first, "aria-setsize"));

		items.Add("y");
		await UITestHelper.WaitFor(() => GetSemanticAttribute(first, "aria-setsize") == "6", timeoutMS: 5000, message: "aria-setsize must follow an addition.");
		await UITestHelper.WaitFor(() => list.ContainerFromIndex(5) is UIElement added && SemanticElementExists(added), timeoutMS: 5000, message: "The node of an added item must exist.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tabs_Are_Focused_In_Turn_Then_Only_The_Last_Is_A_Tab_Stop()
	{
		var tabs = new TabView { IsAddTabButtonVisible = false, Height = 150 };
		for (var i = 1; i <= 3; i++)
		{
			tabs.TabItems.Add(new TabViewItem { Header = $"Tab {i}", Content = new TextBlock { Text = $"Body {i}" }, IsClosable = false });
		}

		await Show(tabs, (TabViewItem)tabs.TabItems[2]);

		foreach (TabViewItem tab in tabs.TabItems)
		{
			tab.Focus(FocusState.Keyboard);
			await UITestHelper.WaitFor(() => GetSemanticAttribute(tab, "tabindex") == "0", timeoutMS: 5000, message: "The focused tab must be a tab stop.");
		}

		Assert.AreEqual("-1, -1, 0", string.Join(", ", tabs.TabItems.Select(tab => GetSemanticAttribute((TabViewItem)tab, "tabindex"))));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_TreeView_Then_Position_And_Size_Count_The_Siblings()
	{
		var (tree, nodes) = await ShowTree(TreeViewSelectionMode.Single);

		AssertSiblings(nodes.Root, "1 of 2");
		AssertSiblings(nodes.ChildA, "1 of 2");
		AssertSiblings(nodes.ChildB, "2 of 2");
		AssertSiblings(nodes.SecondRoot, "2 of 2");

		nodes.Root.Children.Insert(0, new TreeViewNode { Content = "Child 0" });
		await UITestHelper.WaitFor(() => Siblings(nodes.ChildA) == "2 of 3", timeoutMS: 5000, message: "The position must follow an inserted sibling.");
		await UITestHelper.WaitForIdle();
		AssertSiblings(nodes.ChildB, "3 of 3");
		AssertSiblings(nodes.SecondRoot, "2 of 2");
		Assert.AreEqual("Root,Child 0,Child A,Child B,Second root", DomOrder(tree), "The nodes must stay in the order of the tree.");

		string Siblings(TreeViewNode node)
		{
			var item = (UIElement)tree.ContainerFromNode(node);
			return $"{GetSemanticAttribute(item, "aria-posinset")} of {GetSemanticAttribute(item, "aria-setsize")}";
		}

		void AssertSiblings(TreeViewNode node, string expected) => Assert.AreEqual(expected, Siblings(node), $"Position of {node.Content}");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Tree_Node_Has_No_Children_Then_It_Is_Not_Exposed_As_Collapsed()
	{
		var (tree, nodes) = await ShowTree(TreeViewSelectionMode.Single);

		Assert.AreEqual("true", GetSemanticAttribute((UIElement)tree.ContainerFromNode(nodes.Root), "aria-expanded"));
		Assert.IsTrue(string.IsNullOrEmpty(GetSemanticAttribute((UIElement)tree.ContainerFromNode(nodes.ChildB), "aria-expanded")), "A node without children has no expanded state.");

		nodes.Root.Children.Clear();
		await UITestHelper.WaitFor(() => string.IsNullOrEmpty(GetSemanticAttribute((UIElement)tree.ContainerFromNode(nodes.Root), "aria-expanded")), timeoutMS: 5000, message: "A node that loses its children loses its expanded state.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Multi_Select_TreeView_Changes_Then_Selection_Is_Kept()
	{
		var (tree, nodes) = await ShowTree(TreeViewSelectionMode.Multiple);
		nodes.SecondRoot.Children.Add(new TreeViewNode { Content = "Late child" });
		tree.SelectedNodes.Add(nodes.ChildB);
		var selected = (UIElement)tree.ContainerFromNode(nodes.ChildB);
		await UITestHelper.WaitFor(() => GetSemanticAttribute(selected, "aria-selected") == "true", timeoutMS: 5000, message: "The selected node must be exposed as selected.");

		nodes.SecondRoot.IsExpanded = true;
		await UITestHelper.WaitFor(() => tree.ContainerFromNode(nodes.SecondRoot.Children[0]) is UIElement child && SemanticElementExists(child), timeoutMS: 5000, message: "The expanded child must get a node.");
		await UITestHelper.WaitForIdle();

		Assert.AreEqual("true", GetSemanticAttribute((UIElement)tree.ContainerFromNode(nodes.ChildB), "aria-selected"), "Expanding another node must not drop the selection.");
		Assert.AreEqual("false", GetSemanticAttribute((UIElement)tree.ContainerFromNode(nodes.ChildA), "aria-selected"));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Item_Peer_Throws_Then_Changing_The_Items_Does_Not()
	{
		var items = new ObservableCollection<string> { "a", "b" };
		var list = new ThrowingPeerListView { ItemsSource = items };
		await UITestHelper.Load(list, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(Container(list, 1)), timeoutMS: 5000, message: "Timed out waiting for the list item semantic elements.");

		try
		{
			ThrowingPeerItem.Throws = true;
			items.Add("c");
			await UITestHelper.WaitForIdle();
			items.RemoveAt(0);
			await UITestHelper.WaitForIdle();
		}
		finally
		{
			ThrowingPeerItem.Throws = false;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Grouped_Source_Changes_Then_Item_Nodes_And_Set_Size_Follow()
	{
		var first = new ObservableCollection<string> { "a", "b" };
		var second = new ObservableCollection<string> { "c" };
		var groups = new ObservableCollection<ObservableCollection<string>> { first, second };
		var list = new ListView { ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = groups }.View };
		await UITestHelper.Load(list, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(Container(list, 2)), timeoutMS: 5000, message: "Timed out waiting for the list item semantic elements.");

		first.Add("a2");
		await WaitForItems("a 1/4,b 2/4,a2 3/4,c 4/4");

		second.RemoveAt(0);
		await WaitForItems("a 1/3,b 2/3,a2 3/3");

		groups.Add(new ObservableCollection<string> { "d" });
		await WaitForItems("a 1/4,b 2/4,a2 3/4,d 4/4");

		async Task WaitForItems(string expected)
		{
			await UITestHelper.WaitForIdle();
			var actual = "";
			for (var i = 0; i < 50 && (actual = ItemNodes(list)) != expected; i++)
			{
				await Task.Delay(50);
			}

			Assert.AreEqual(expected, actual);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Virtualized_Items_Are_Inserted_Then_Nodes_Match_The_Realized_Items(bool severalInOneTurn)
	{
		var items = new ObservableCollection<string>(Enumerable.Range(0, 300).Select(i => $"item {i}"));
		var list = new ListView { Height = 200, Width = 200, ItemsSource = items };
		await UITestHelper.Load(list, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => SemanticElementExists(Container(list, 0)), timeoutMS: 5000, message: "Timed out waiting for the list item semantic elements.");

		if (severalInOneTurn)
		{
			for (var i = 0; i < 5; i++)
			{
				items.Insert(2, $"new {i}");
			}
		}
		else
		{
			items.Insert(0, "new");
		}

		var expected = "";
		var actual = "";
		for (var i = 0; i < 50; i++)
		{
			await UITestHelper.WaitForIdle();
			expected = string.Join(",", list.MaterializedContainers
				.Select(container => list.IndexFromContainer(container))
				.Where(index => index >= 0)
				.Order()
				.Select(index => $"{items[index]} {index + 1}/{items.Count}"));
			actual = ItemNodes(list);
			if (expected == actual)
			{
				break;
			}

			await Task.Delay(50);
		}

		Assert.AreEqual(expected, actual);
	}

	private record TreeNodes(TreeViewNode Root, TreeViewNode ChildA, TreeViewNode ChildB, TreeViewNode SecondRoot);

	private static async Task<(TreeView Tree, TreeNodes Nodes)> ShowTree(TreeViewSelectionMode selectionMode)
	{
		var nodes = new TreeNodes(
			new TreeViewNode { Content = "Root", IsExpanded = true },
			new TreeViewNode { Content = "Child A" },
			new TreeViewNode { Content = "Child B" },
			new TreeViewNode { Content = "Second root" });
		nodes.Root.Children.Add(nodes.ChildA);
		nodes.Root.Children.Add(nodes.ChildB);
		var tree = new TreeView { Height = 300, SelectionMode = selectionMode };
		tree.RootNodes.Add(nodes.Root);
		tree.RootNodes.Add(nodes.SecondRoot);

		await UITestHelper.Load(tree, x => x.IsLoaded);
		EnableAccessibilityThroughDom();
		await UITestHelper.WaitFor(() => tree.ContainerFromNode(nodes.SecondRoot) is UIElement item && SemanticElementExists(item), timeoutMS: 5000, message: "Timed out waiting for the tree item semantic elements.");
		await UITestHelper.WaitForIdle();
		return (tree, nodes);
	}

	private static string DomOrder(TreeView tree)
		=> InvokeBrowserJs($"(function(){{const first = document.getElementById('{GetSemanticElementId((UIElement)tree.ContainerFromNode(tree.RootNodes[0]))}'); return Array.from(first.parentElement.children).filter(e => e.getAttribute('role') === 'treeitem').map(e => e.getAttribute('aria-label')).join(','); }})()");

	/// <summary>
	/// The label, position and set size of the item nodes of a list, in DOM order.
	/// </summary>
	private static string ItemNodes(ListViewBase list)
		=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(list)}'); return Array.from(e.querySelectorAll('[role=\"option\"]')).map(o => o.getAttribute('aria-label') + ' ' + o.getAttribute('aria-posinset') + '/' + o.getAttribute('aria-setsize')).join(','); }})()");

	private partial class ThrowingPeerListView : ListView
	{
		protected override DependencyObject GetContainerForItemOverride() => new ThrowingPeerItem();
	}

	private partial class ThrowingPeerItem : ListViewItem
	{
		public static bool Throws { get; set; }

		protected override AutomationPeer OnCreateAutomationPeer() => new ThrowingPeer(this);

		private partial class ThrowingPeer(ListViewItem owner) : ListViewItemAutomationPeer(owner)
		{
			protected override string GetNameCore() => Throws ? throw new InvalidOperationException("Thrown by the test peer.") : base.GetNameCore();
		}
	}
}
#endif
