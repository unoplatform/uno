#if HAS_UNO
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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

		Assert.IsFalse(System.Array.Exists(AncestorRoles(childItem).Split(','), r => r is "option" or "listbox"), "Tree items must not sit in a listbox.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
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
}
#endif
