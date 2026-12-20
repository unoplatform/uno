using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions.Execution;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.ListViewPages;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;
using Uno.UI.DevTools.Input;

using Uno.UI;

using TreeView = Microsoft.UI.Xaml.Controls.TreeView;
using TreeViewNode = Microsoft.UI.Xaml.Controls.TreeViewNode;
using TreeViewItem = Microsoft.UI.Xaml.Controls.TreeViewItem;
using TreeViewList = Microsoft.UI.Xaml.Controls.TreeViewList;
using Combinatorial.MSTest;

#if HAS_UNO
using Windows.Foundation.Metadata;
using TreeNodeSelectionState = Microsoft.UI.Xaml.Controls.TreeNodeSelectionState;
#endif

using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public partial class Given_TreeView // resources
	{
		private ResourceDictionary _testsResources;

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();
		}

		/// <summary>IsSelected and IsExpanded are two-ways bound.</summary>
		private DataTemplate TreeViewItemTemplate => _testsResources["TreeViewItemTemplate"] as DataTemplate;

		/// <summary>IsExpanded is two-ways bound</summary>
		private DataTemplate TreeViewItemTemplate_WithoutIsSelectedBinding => _testsResources["TreeViewItemTemplate_WithoutIsSelectedBinding"] as DataTemplate;
	}
	public partial class Given_TreeView
	{
#if HAS_UNO
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_TreeViewItem_Dragged_Near_the_Edge()
		{
			TreeViewNode node;
			var treeView = new TreeView
			{
				RootNodes =
				{
					(node = new TreeViewNode
					{
						Content = "drag me"
					})
				}
			};

			await UITestHelper.Load(treeView);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var tvi = (TreeViewItem)treeView.ContainerFromNode(node);
			var dragStartingCount = 0;
			tvi.AddHandler(UIElement.DragStartingEvent, new RoutedEventHandler((_, _) => dragStartingCount++), true);

			// The important part here is to start the press and move out without moving more than TapMaxXDelta or TapMaxYDelta,
			// so that dragging starts after the pointer is outside the item
			mouse.Press(tvi.GetAbsoluteBoundsRect().GetMidX(), tvi.GetAbsoluteBoundsRect().Bottom - 3);
			await WindowHelper.WaitForIdle();

			mouse.MoveBy(0, 1);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, dragStartingCount);

			mouse.MoveBy(0, 15); // move out of the tvi
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, dragStartingCount);
		}
#endif

#if HAS_UNO
		/// <summary>
		/// Clicking an item after scrolling away from the previous selection must select it in place.
		/// The previous selection has no container at that point; unselecting it must not select it again,
		/// because that scrolls the previous selection back into view.
		/// </summary>
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Click_After_Scrolling_Away_From_Selection_Offset_Is_Preserved()
		{
			var (treeView, scrollViewer) = await LoadRootNodesTree(100);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var first = treeView.RootNodes[0];
			await SelectNode(treeView, first);
			await ScrollUntilVirtualized(treeView, scrollViewer, first);
			var offsetBeforeClick = scrollViewer.VerticalOffset;

			var target = GetItemNearestViewportCenter(treeView, treeView.RootNodes);
			var maxDrift = 0.0;
			var previousSelectionReselected = false;
			void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => maxDrift = Math.Max(maxDrift, Math.Abs(scrollViewer.VerticalOffset - offsetBeforeClick));
			void OnSelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs e) => previousSelectionReselected |= e.AddedItems.Contains(first);
			scrollViewer.ViewChanged += OnViewChanged;
			treeView.SelectionChanged += OnSelectionChanged;
			try
			{
				mouse.Press(target.Bounds.GetMidX(), target.Bounds.GetMidY());
				mouse.Release();
				await WindowHelper.WaitFor(() => treeView.SelectedNode == target.Item, message: "The clicked node must be selected.");
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				scrollViewer.ViewChanged -= OnViewChanged;
				treeView.SelectionChanged -= OnSelectionChanged;
			}

			Assert.IsFalse(previousSelectionReselected, "Unselecting the previous selection must not select it again.");
			Assert.AreEqual(0, maxDrift, 5, "Selecting a visible item must never move the viewport.");
			Assert.AreEqual(offsetBeforeClick, scrollViewer.VerticalOffset, 5, "Selecting a visible item must keep the viewport in place.");
		}

		/// <summary>
		/// Replacing the selection from code while the previous selection has no container must raise a single
		/// SelectionChanged and never report a null selection in between (two-way SelectedItem bindings would see it).
		/// </summary>
		[TestMethod]
		public async Task When_SelectedItem_Replaced_While_Previous_Selection_Virtualized_Single_Event()
		{
			var (treeView, scrollViewer) = await LoadRootNodesTree(100);

			var first = treeView.RootNodes[0];
			await SelectNode(treeView, first);
			await ScrollUntilVirtualized(treeView, scrollViewer, first);
			var target = GetItemNearestViewportCenter(treeView, treeView.RootNodes);

			var selectionChanges = new List<(object[] Added, object[] Removed)>();
			var selectedItemValues = new List<object>();
			void OnSelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs e) => selectionChanges.Add((e.AddedItems.ToArray(), e.RemovedItems.ToArray()));
			treeView.SelectionChanged += OnSelectionChanged;
			var token = treeView.RegisterPropertyChangedCallback(TreeView.SelectedItemProperty, (d, _) => selectedItemValues.Add(((TreeView)d).SelectedItem));
			try
			{
				treeView.SelectedItem = target.Item;
				await WindowHelper.WaitForIdle();
			}
			finally
			{
				treeView.SelectionChanged -= OnSelectionChanged;
				treeView.UnregisterPropertyChangedCallback(TreeView.SelectedItemProperty, token);
			}

			Assert.AreSame(target.Item, treeView.SelectedNode);
			Assert.AreEqual(1, selectionChanges.Count, $"Expected a single SelectionChanged, got {selectionChanges.Count}.");
			CollectionAssert.AreEqual(new object[] { target.Item }, selectionChanges[0].Added);
			CollectionAssert.AreEqual(new object[] { first }, selectionChanges[0].Removed);
			Assert.IsFalse(selectedItemValues.Contains(null), "SelectedItem must not transiently become null.");
			AssertSelectionInSync(treeView, "after replacing the selection");
		}

		/// <summary>
		/// With a two-way IsSelected binding (#25796), a row that was unselected while scrolled away must not
		/// come back selected when it is scrolled back into view.
		/// Native WinUI (WinAppSDK 1.7) selects that row again and then clears the selection; Uno keeps the clicked row.
		/// </summary>
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Click_After_Scrolling_Away_With_IsSelected_Binding_Scroll_Back_Not_Reselected()
		{
			var nodes = Enumerable.Range(1, 100).Select(i => new TestTreeNodeModel("Node " + i, isExpanded: false)).ToList();
			var treeView = new TreeView { Height = 300, Width = 300, ItemTemplate = TreeViewItemTemplate, ItemsSource = nodes };
			await UITestHelper.Load(treeView);
			var scrollViewer = treeView.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scrollViewer);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			async Task Click(TestTreeNodeModel item)
			{
				var bounds = ((TreeViewItem)treeView.ContainerFromItem(item)).GetAbsoluteBoundsRect();
				mouse.Press(bounds.GetMidX(), bounds.GetMidY());
				mouse.Release();
				await WindowHelper.WaitFor(() => treeView.SelectedItem == item, message: $"{item.Label} must be selected by the click.");
				await WindowHelper.WaitForIdle();
			}

			var first = nodes[0];
			await Click(first);
			Assert.IsTrue(first.IsSelected, "The two-way binding must push the selection into the model.");

			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => treeView.ContainerFromItem(first) is null, timeoutMS: 3000, message: "Node 1 must be virtualized away for this scenario.");
			await WindowHelper.WaitForIdle();

			var second = GetItemNearestViewportCenter(treeView, nodes).Item;
			await Click(second);

			scrollViewer.ChangeView(null, 0, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => treeView.ContainerFromItem(first) is TreeViewItem, message: "Node 1 must be realized after scrolling to the top.");
			await WindowHelper.WaitForIdle();

			Assert.AreSame(second, treeView.SelectedItem, "Scrolling back must not select the previously selected row again.");
			Assert.IsFalse(((TreeViewItem)treeView.ContainerFromItem(first)).IsSelected, "The previously selected row must not show as selected.");
			Assert.IsFalse(first.IsSelected, "The model flag of the previously selected row must be cleared.");
			Assert.AreEqual(1, treeView.SelectedNodes.Count, "Only the clicked row may be selected.");
			AssertSelectionInSync(treeView, "after scrolling back");
		}

		/// <summary>
		/// With a two-way IsSelected binding: select a row in a group, collapse the group (which clears the selection),
		/// select another row, then re-expand the group. The old row must not take the selection back, as in native WinUI.
		/// </summary>
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Other_Row_Selected_While_Group_Collapsed_Reexpand_Keeps_New_Selection()
		{
			var tvm = new TestTreeViewModel
			{
				new("G1")
				{
					new("G1.a"),
					new("G1.b"),
				},
				new("G2")
				{
					new("G2.a"),
				},
			};
			var treeView = new TreeView { Height = 300, Width = 300, ItemTemplate = TreeViewItemTemplate, ItemsSource = tvm.ItemsSource };
			await UITestHelper.Load(treeView);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			async Task Click(TestTreeNodeModel item)
			{
				await WindowHelper.WaitFor(() => treeView.ContainerFromItem(item) is TreeViewItem, message: $"{item.Label} must be realized.");
				await WindowHelper.WaitForIdle();
				var bounds = ((TreeViewItem)treeView.ContainerFromItem(item)).GetAbsoluteBoundsRect();
				mouse.Press(bounds.GetMidX(), bounds.GetMidY());
				mouse.Release();
				await WindowHelper.WaitFor(() => treeView.SelectedItem == item, message: $"{item.Label} must be selected by the click.");
				await WindowHelper.WaitForIdle();
			}

			var oldSelection = tvm.GetNode("G1.b");
			var newSelection = tvm.GetNode("G2.a");
			var group = tvm.GetNode("G1");

			await Click(oldSelection);

			group.IsExpanded = false;
			await WindowHelper.WaitFor(() => treeView.ContainerFromItem(oldSelection) is null, message: "G1.b must be hidden by collapsing G1.");
			await WindowHelper.WaitForIdle();

			await Click(newSelection);

			group.IsExpanded = true;
			await WindowHelper.WaitFor(() => treeView.ContainerFromItem(oldSelection) is TreeViewItem, message: "G1.b must be realized again after expanding G1.");
			await WindowHelper.WaitForIdle();

			Assert.AreSame(newSelection, treeView.SelectedItem, "Re-expanding the group must not give the selection back to G1.b.");
			Assert.IsFalse(((TreeViewItem)treeView.ContainerFromItem(oldSelection)).IsSelected, "G1.b must not show as selected.");
			Assert.IsFalse(oldSelection.IsSelected, "The model flag of G1.b must be cleared.");
			Assert.IsTrue(newSelection.IsSelected, "The model flag of G2.a must stay set.");
			Assert.AreEqual(1, treeView.SelectedNodes.Count, "Only G2.a may be selected.");
			AssertSelectionInSync(treeView, "after re-expanding G1");
		}

		/// <summary>
		/// Port of the TreeViewSelectRegressionTest UI test (https://github.com/microsoft/microsoft-ui-xaml/issues/1756):
		/// select the last root node, then tap the first one. Repeated since the original bug did not reproduce consistently.
		/// Like the original, it also checks that SelectedNodes and SelectedItems stay in sync.
		/// </summary>
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Select_Last_Root_Node_Then_Click_First_Node()
		{
			var (treeView, scrollViewer) = await LoadRootNodesTree(50);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			for (var iteration = 0; iteration < 5; iteration++)
			{
				var last = treeView.RootNodes[^1];
				await SelectNode(treeView, last);
				Assert.AreEqual("Node 50", (string)treeView.SelectedNode?.Content, $"iteration {iteration}");
				// Node 50 has no container here: the list's selection must still follow (Uno fallback in NotifyContainerOfSelectionChange).
				Assert.AreSame(last, treeView.SelectedItem, $"SelectedItem must follow a node selected without a container, iteration {iteration}");
				AssertSelectionInSync(treeView, $"after selecting Node 50, iteration {iteration}");

				var firstNode = treeView.RootNodes[0];
				scrollViewer.ChangeView(null, 0, null, disableAnimation: true);
				await WindowHelper.WaitFor(() => treeView.ContainerFromNode(firstNode) is TreeViewItem, message: $"Node 1 must be realized after scrolling to the top (iteration {iteration})");
				await WindowHelper.WaitForIdle();

				var bounds = ((TreeViewItem)treeView.ContainerFromNode(firstNode)).GetAbsoluteBoundsRect();
				mouse.Press(bounds.GetMidX(), bounds.GetMidY());
				mouse.Release();
				await WindowHelper.WaitFor(() => treeView.SelectedNode == firstNode, message: $"Node 1 must be selected after the click (iteration {iteration})");

				Assert.AreEqual("Node 1", (string)treeView.SelectedNode?.Content, $"iteration {iteration}");
				AssertSelectionInSync(treeView, $"after clicking Node 1, iteration {iteration}");
			}
		}

		private static async Task<(TreeView Tree, ScrollViewer ScrollViewer)> LoadRootNodesTree(int count)
		{
			var treeView = new TreeView { Height = 300, Width = 300 };
			for (var i = 1; i <= count; i++)
			{
				treeView.RootNodes.Add(new TreeViewNode { Content = "Node " + i });
			}

			await UITestHelper.Load(treeView);
			var scrollViewer = treeView.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scrollViewer);
			return (treeView, scrollViewer);
		}

		private static async Task SelectNode(TreeView treeView, TreeViewNode node)
		{
			treeView.SelectedNode = node;
			await WindowHelper.WaitFor(() => treeView.SelectedNode == node, message: $"{node.Content} must be selected.");
			await WindowHelper.WaitForIdle();
		}

		/// <summary>Scrolls to the end of the list and waits until <paramref name="node"/> has no container.</summary>
		private static async Task ScrollUntilVirtualized(TreeView treeView, ScrollViewer scrollViewer, TreeViewNode node)
		{
			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => treeView.ContainerFromNode(node) is null, timeoutMS: 3000, message: $"{node.Content} must be virtualized away for this scenario.");
			await WindowHelper.WaitForIdle();
		}

		/// <summary>Returns the realized, fully visible item closest to the middle of the viewport.</summary>
		private static (T Item, Rect Bounds) GetItemNearestViewportCenter<T>(TreeView treeView, IEnumerable<T> items)
		{
			var viewport = treeView.GetAbsoluteBoundsRect();
			var target = items
				.Select(x => (Item: x, Container: treeView.ContainerFromItem(x) as TreeViewItem))
				.Where(x => x.Container is not null)
				.Select(x => (x.Item, Bounds: x.Container.GetAbsoluteBoundsRect()))
				.Where(x => x.Bounds.Top >= viewport.Top && x.Bounds.Bottom <= viewport.Bottom)
				.OrderBy(x => Math.Abs(x.Bounds.GetMidY() - viewport.GetMidY()))
				.FirstOrDefault();
			Assert.IsNotNull(target.Item, "Expected at least one fully visible realized item.");
			return target;
		}

		/// <summary>Same invariant as the UI test sample's GetSelection: SelectedNodes and SelectedItems are in sync.</summary>
		private static void AssertSelectionInSync(TreeView treeView, string context)
		{
			Assert.AreEqual(treeView.SelectedNodes.Count, treeView.SelectedItems.Count, $"SelectedNodes.Count != SelectedItems.Count ({context})");
			for (var i = 0; i < treeView.SelectedNodes.Count; i++)
			{
				// With ItemsSource (content mode), the selected items are the nodes' content; otherwise the nodes themselves.
				var expected = treeView.ItemsSource is null ? treeView.SelectedNodes[i] : treeView.SelectedNodes[i].Content;
				Assert.AreSame(expected, treeView.SelectedItems[i], $"SelectedNodes[{i}] != SelectedItems[{i}] ({context})");
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[CombinatorialData]
		public async Task When_Scrolled_IsExpanded_Should_Be_Preserved(bool bindIsExpanded)
		{
			var itemsSource = Enumerable.Range(0, 8).Select(i =>
				new TestTreeNodeModel($"Root{i}", false, false)
					{
						new TestTreeNodeModel($"Root{i} Child 1", false, false)
						{
							new TestTreeNodeModel($"Root{i} Grandchild 1", false, false),
							new TestTreeNodeModel($"Root{i} Grandchild 2", false, false)
						},
						new TestTreeNodeModel($"Root{i} Child 2", false, false)
					}
				)
				.ToList();

			var treeView = new TreeView
			{
				Height = 100,
				ItemsSource = itemsSource,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					var tvi = new TreeViewItem();
					tvi.SetBinding(TreeViewItem.ItemsSourceProperty, new Binding("Items"));
					tvi.SetBinding(ContentControl.ContentProperty, new Binding("Label"));
					if (bindIsExpanded)
					{
						tvi.SetBinding(TreeViewItem.IsExpandedProperty, new Binding("IsExpanded"));
					}

					return tvi;
				})
			};

			await UITestHelper.Load(treeView);

			if (bindIsExpanded)
			{
				itemsSource[0].IsExpanded = true;
			}
			else
			{
				((TreeViewItem)treeView.ContainerFromItem(itemsSource[0])).IsExpanded = true;
			}

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, itemsSource
				.Select(item => treeView.ContainerFromItem(item))
				.OfType<TreeViewItem>()
				.Count(c => c.IsExpanded));

			var sv = treeView.FindFirstDescendant<ScrollViewer>();
			sv.ScrollToVerticalOffset(9999);
			await WindowHelper.WaitForIdle();

#if !__SKIA__ // other platforms need some additional delay for some reason
			await Task.Delay(1000);
#endif

			Assert.AreEqual(0, itemsSource
				.Select(item => treeView.ContainerFromItem(item))
				.OfType<TreeViewItem>()
				.Count(c => c.IsExpanded));

			sv.ScrollToVerticalOffset(0);
			await WindowHelper.WaitForIdle();

#if !__SKIA__ // other platforms need some additional delay for some reason
			await Task.Delay(1000);
#endif

			Assert.AreEqual(1, itemsSource
				.Select(item => treeView.ContainerFromItem(item))
				.OfType<TreeViewItem>()
				.Count(c => c.IsExpanded));
			Assert.IsTrue(((TreeViewItem)treeView.ContainerFromItem(itemsSource[0])).IsExpanded);
		}
#endif

#if HAS_UNO
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_DragItemsStarting_Canceled_Drag_Does_Not_Start()
		{
			TreeViewNode node;
			var treeView = new TreeView
			{
				RootNodes =
				{
					(node = new TreeViewNode { Content = "drag me" }),
					new TreeViewNode { Content = "other" }
				}
			};
			var starting = 0;
			var completed = 0;
			treeView.DragItemsStarting += (_, e) =>
			{
				starting++;
				e.Cancel = true;
			};
			treeView.DragItemsCompleted += (_, _) => completed++;

			await UITestHelper.Load(treeView);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = ((TreeViewItem)treeView.ContainerFromNode(node)).GetAbsoluteBoundsRect();
			mouse.Press(bounds.GetMidX(), bounds.Bottom - 3);
			await WindowHelper.WaitForIdle();
			mouse.MoveBy(0, 16); // out of the item, which starts the drag
			await WindowHelper.WaitForIdle();
			mouse.MoveBy(0, 10);
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, starting);
			Assert.AreEqual(0, completed);
		}

		[TestMethod]
		public async Task When_ItemsSource_Cleared_MultiSelect_Selection_Is_Dropped()
		{
			var items = new ObservableCollection<string> { "a", "b", "c" };
			var treeView = new TreeView
			{
				SelectionMode = TreeViewSelectionMode.Multiple,
				ItemsSource = items
			};

			await UITestHelper.Load(treeView);

			treeView.SelectedNodes.Add(treeView.RootNodes[1]);
			Assert.AreEqual(1, treeView.SelectedItems.Count);

			var raised = 0;
			TreeViewSelectionChangedEventArgs args = null;
			treeView.SelectionChanged += (_, e) =>
			{
				raised++;
				args = e;
			};

			items.Clear();
			await WindowHelper.WaitForIdle();

			// WinUI keeps the nodes a reset removed in SelectedNodes. Uno drops them, so that their items are released.
			Assert.AreEqual(0, treeView.SelectedNodes.Count);
			Assert.AreEqual(0, treeView.SelectedItems.Count);
			Assert.AreEqual(1, raised);
			CollectionAssert.AreEqual(new[] { "b" }, args.RemovedItems.ToArray());
		}
#endif

		[TestMethod]
		public async Task When_MultiSelect_Recycled_Containers_Keep_Selection_And_Indentation()
		{
			var treeView = new TreeView
			{
				Width = 300,
				Height = 200,
				SelectionMode = TreeViewSelectionMode.Multiple
			};
			var root = new TreeViewNode { Content = "Root", IsExpanded = true };
			for (var i = 0; i < 30; i++)
			{
				var child = new TreeViewNode { Content = $"Root.{i}", IsExpanded = true };
				child.Children.Add(new TreeViewNode { Content = $"Root.{i}.0" });
				child.Children.Add(new TreeViewNode { Content = $"Root.{i}.1" });
				root.Children.Add(child);
			}
			treeView.RootNodes.Add(root);

			await UITestHelper.Load(treeView);

			// Root and Root.0 become partially selected, Root.29 is selected while it has no container.
			treeView.SelectedNodes.Add(root.Children[0].Children[0]);
			treeView.SelectedNodes.Add(root.Children[29]);
			await WindowHelper.WaitForIdle();
			AssertRealizedContainers(treeView, "selected");

			var sv = treeView.FindFirstDescendant<ScrollViewer>();
			sv.ScrollToVerticalOffset(9999);
			await WindowHelper.WaitForIdle();
			AssertRealizedContainers(treeView, "scrolled to the end");

			sv.ScrollToVerticalOffset(0);
			await WindowHelper.WaitForIdle();
			AssertRealizedContainers(treeView, "scrolled back");

			root.IsExpanded = false;
			await WindowHelper.WaitForIdle();
			root.IsExpanded = true;
			await WindowHelper.WaitForIdle();
			AssertRealizedContainers(treeView, "collapsed and expanded");

			static void AssertRealizedContainers(TreeView treeView, string step)
			{
				var listControl = treeView.FindFirstDescendant<TreeViewList>();
				var realized = 0;
				for (var i = 0; i < listControl.Items.Count; i++)
				{
					if (listControl.ContainerFromIndex(i) is not TreeViewItem container)
					{
						continue;
					}

					realized++;
					var node = treeView.NodeFromContainer(container);
					bool? expected = treeView.SelectedNodes.Contains(node) ? true : HasSelectedDescendant(treeView, node) ? null : false;
					var checkBox = container.FindFirstDescendant<CheckBox>(c => c.Name == "MultiSelectCheckBox");

					Assert.IsNotNull(checkBox, $"[{step}] {node.Content} has no selection check box");
					Assert.AreEqual(expected, checkBox.IsChecked, $"[{step}] {node.Content} check box");
					Assert.AreEqual(node.Depth * 16.0, container.TreeViewItemTemplateSettings.Indentation.Left, $"[{step}] {node.Content} indentation");
				}

				Assert.IsTrue(realized > 0, $"[{step}] no container is realized");
			}

			static bool HasSelectedDescendant(TreeView treeView, TreeViewNode node)
				=> node.Children.Any(child => treeView.SelectedNodes.Contains(child) || HasSelectedDescendant(treeView, child));
		}

		[TestMethod]
		public async Task When_TreeViewItem_Collapsed_Children_Removed_From_Tree()
		{
			var treeView = new TreeView
			{
				RootNodes =
				{
					new TreeViewNode
					{
						Content = "Parent",
						IsExpanded = true,
						Children =
						{
							new TreeViewNode
							{
								Content = "Child",
								IsExpanded = true
							}
						}
					}
				}
			};

			await UITestHelper.Load(treeView);

			Assert.AreEqual(2, treeView.FindVisualChildByType<ItemsStackPanel>().Children.Count);

			treeView.RootNodes[0].IsExpanded = false;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, treeView.FindVisualChildByType<ItemsStackPanel>().Children.Count);

			treeView.RootNodes[0].IsExpanded = true;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, treeView.FindVisualChildByType<ItemsStackPanel>().Children.Count);
		}

#if HAS_UNO
		// https://github.com/unoplatform/uno/issues/16041
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif HAS_UNO && !HAS_UNO_WINUI
		[Ignore("Fails on UWP branch as mixing WUX and MUX types causes errors.")]
#endif
		public async Task When_TreeViewItem_Dragged_NRE()
		{
			using var _ = new DisposableAction(() => TestableTreeViewItem.DraggingThrewException = false);
			var treeView = new TreeView
			{
				RootNodes =
				{
					new TreeViewNode
					{
						Content = "Parent",
						IsExpanded = true,
						Children =
						{
							new TreeViewNode
							{
								Content = "Child",
								IsExpanded = true
							}
						}
					}
				},
				Style = new Style
				{
					BasedOn = Style.GetDefaultStyleForType(typeof(TreeView)),
					Setters =
					{
						new Setter(Control.TemplateProperty, new ControlTemplate(null, (_, _) =>
						{
							var tvl = new CustomTreeViewList
							{
								Name = "ListControl"
							};
							tvl.SetBinding(Control.BackgroundProperty, new TemplateBinding(new PropertyPath("Background")));
							tvl.SetBinding(ItemsControl.ItemTemplateProperty, new TemplateBinding(new PropertyPath("ItemTemplate")));
							tvl.SetBinding(ItemsControl.ItemTemplateSelectorProperty, new TemplateBinding(new PropertyPath("ItemTemplateSelector")));
							tvl.SetBinding(ItemsControl.ItemTemplateSelectorProperty, new TemplateBinding(new PropertyPath("ItemTemplateSelector")));
							tvl.SetBinding(ItemsControl.ItemContainerStyleProperty, new TemplateBinding(new PropertyPath("ItemContainerStyle")));
							tvl.SetBinding(ItemsControl.ItemContainerStyleSelectorProperty, new TemplateBinding(new PropertyPath("ItemContainerStyleSelector")));
							tvl.SetBinding(ItemsControl.ItemContainerTransitionsProperty, new TemplateBinding(new PropertyPath("ItemContainerTransitions")));
							tvl.SetBinding(ListViewBase.CanDragItemsProperty, new TemplateBinding(new PropertyPath("CanDragItems")));
							tvl.SetBinding(UIElement.AllowDropProperty, new TemplateBinding(new PropertyPath("AllowDrop")));
							tvl.SetBinding(ListViewBase.CanReorderItemsProperty, new TemplateBinding(new PropertyPath("CanReorderItems")));
							return tvl;
						}))
					}
				}
			};

			await UITestHelper.Load(treeView);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// The bug is extremely hard to reproduce. Even slight changes to the numbers will fail to repro.
			// The main idea is to have the first PointerEnteredEvent in the "Parent" TreeViewItem
			// and the very next "frame" (i.e. pointer event) should jump to the the "Child" TreeViewItem.
			// At least, that's the leading hypothesis.
			// Note that removing the WaitForIdle's will throw an NRE and this is somewhat expected. The TreeView
			// removes the children "nodes" immediately when a parent node starts dragging, but the children
			// are asynchronously removed, so if an "about to be removed" child node receives a DragOver/DragEnter,
			// the event callback will run some logic that assumes that the node is still in the TreeView, when it
			// technically isn't (it's in the tree, but the TreeView has internally discarded it), which throws the NRE.
			mouse.Press(treeView.TransformToVisual(null).TransformPoint(new Point(54, 17)));
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(treeView.TransformToVisual(null).TransformPoint(new Point(54, 29)), 1);
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(treeView.TransformToVisual(null).TransformPoint(new Point(86, 42)), 1);
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(treeView.TransformToVisual(null).TransformPoint(new Point(118, 55)), 1);
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(treeView.TransformToVisual(null).TransformPoint(new Point(121, 55)), 1);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(TestableTreeViewItem.DraggingThrewException);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif HAS_UNO && !HAS_UNO_WINUI
		[Ignore("Fails on UWP branch as mixing WUX and MUX types causes errors.")]
#endif
		public async Task When_TreeViewItem_Dragged_NRE2()
		{
			using var _ = new DisposableAction(() => TestableTreeViewItem.DraggingThrewException = false);
			var treeView = new TreeView
			{
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					var tvi = new TestableTreeViewItem();
					tvi.SetBinding(TreeViewItem.ItemsSourceProperty, new Binding("Items"));
					tvi.SetBinding(ContentControl.ContentProperty, new Binding("Label"));
					return tvi;
				}),
				ItemsSource = new ObservableCollection<TestTreeNodeModel>
				{
					new TestTreeNodeModel("Root 1")
					{
						Items =
						{
							new TestTreeNodeModel("Child 1.1"),
							new TestTreeNodeModel("Child 1.2"),
						}
					},
					new TestTreeNodeModel("Root 2")
					{
						Items =
						{
							new TestTreeNodeModel("Child 2.1"),
						}
					},
				}
			};

			await UITestHelper.Load(treeView);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			treeView.RootNodes[0].IsExpanded = true;
			await WindowHelper.WaitForIdle();

			var ttv = treeView.TransformToVisual(null);

			var test = new[]
			{
				("move", new Point(103, 29)),
				("press", new Point()),
				("move", new Point(103, 36)),
				("move", new Point(103, 40)),
				("move", new Point(103, 47)),
				("release", new Point()),
			};


			foreach (var (action, position) in test)
			{
				if (action == "press")
				{
					mouse.Press();
				}
				else if (action == "release")
				{
					mouse.Release();
				}
				else
				{
					Assert.AreEqual("move", action);
					mouse.MoveTo(ttv.TransformPoint(position), 1);
				}
				await WindowHelper.WaitForIdle();
			}

			Assert.IsFalse(TestableTreeViewItem.DraggingThrewException);
		}
#endif

		[TestMethod]
		public async Task When_Setting_SelectedItem_DoesNotTakeEffect()
		{
			var treeView = new TreeView();
			treeView.ItemTemplate = TreeViewItemTemplate;
			var testViewModelItems = new[]
			{
				new TestTreeNodeModel("First item"),
				new TestTreeNodeModel("Second item"),
			};
			treeView.ItemsSource = testViewModelItems;

			await UITestHelper.Load(treeView);

			treeView.SelectedItem = treeView.RootNodes[1];

			var listControl = treeView.FindFirstDescendant<Microsoft.UI.Xaml.Controls.TreeViewList>("ListControl");
			// Yes, that's how it behaves on WinUI :/
			Assert.AreEqual(-1, listControl.SelectedIndex);
		}

		[TestMethod]
		public async Task When_Setting_SelectedItem_TakesEffect()
		{
			TreeView treeView = new TreeView
			{
				RootNodes =
			{
				new TreeViewNode{ Content = "1" },
				new TreeViewNode{ Content = "2" },
				new TreeViewNode{ Content = "3" },
			}
			};
			await UITestHelper.Load(treeView);

			treeView.SelectedItem = treeView.RootNodes[1];

#if !HAS_UNO
			var listControl = (TreeViewList)typeof(Control).GetMethod("GetTemplateChild", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(treeView, new[] { "ListControl" });
#else
			var listControl = treeView.ListControl;
#endif
			Assert.AreEqual(1, listControl.SelectedIndex);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26386")]
		public async Task When_SelectedItem_Set_With_ItemsSource_Before_Load()
		{
			var source = new ObservableCollection<string>(new[] { "x", "y", "z" });
			var treeView = new TreeView { Width = 300, Height = 400, ItemsSource = source };
			var selectionChanges = new List<(object[] Added, object[] Removed)>();
			void OnSelectionChanged(TreeView sender, TreeViewSelectionChangedEventArgs e) =>
				selectionChanges.Add((e.AddedItems.ToArray(), e.RemovedItems.ToArray()));
			treeView.SelectionChanged += OnSelectionChanged;

			try
			{
				await UITestHelper.Load(treeView);

				treeView.SelectedItem = "y";
				await WindowHelper.WaitForIdle();

				Assert.AreEqual("y", treeView.SelectedNode?.Content);
				Assert.AreEqual(1, treeView.SelectedNodes.Count);
				Assert.AreEqual(1, treeView.SelectedItems.Count);
				Assert.AreEqual(1, selectionChanges.Count);
				CollectionAssert.AreEqual(new object[] { "y" }, selectionChanges[0].Added);
				CollectionAssert.AreEqual(Array.Empty<object>(), selectionChanges[0].Removed);

				source.Remove("y");
				await WindowHelper.WaitForIdle();

				Assert.IsNull(treeView.SelectedItem);
				Assert.AreEqual(0, treeView.SelectedNodes.Count);
				Assert.AreEqual(0, treeView.SelectedItems.Count);
				Assert.AreEqual(2, selectionChanges.Count);
				CollectionAssert.AreEqual(Array.Empty<object>(), selectionChanges[1].Added);
				CollectionAssert.AreEqual(new object[] { "y" }, selectionChanges[1].Removed);
			}
			finally
			{
				treeView.SelectionChanged -= OnSelectionChanged;
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_SelectedItem_Value_Type_With_ItemsSource_Before_Load()
		{
			var treeView = new TreeView { Width = 300, Height = 400, ItemsSource = new[] { 1, 2, 3 } };

			try
			{
				await UITestHelper.Load(treeView);

				treeView.SelectedItem = 2;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(2, treeView.SelectedNode?.Content);
				Assert.AreEqual(1, treeView.SelectedNodes.Count);
				Assert.AreEqual(1, treeView.SelectedItems.Count);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_SelectedItem_Equal_Object_With_ItemsSource_Before_Load()
		{
			var first = new string(new[] { 'x' });
			var second = new string(new[] { 'x' });
			var treeView = new TreeView { Width = 300, Height = 400, ItemsSource = new[] { first, second } };

			try
			{
				await UITestHelper.Load(treeView);

				treeView.SelectedItem = second;
				await WindowHelper.WaitForIdle();

				Assert.AreNotSame(first, second);
				Assert.AreSame(second, treeView.SelectedNode?.Content);
				Assert.AreEqual(1, treeView.SelectedNodes.Count);
				Assert.AreEqual(1, treeView.SelectedItems.Count);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif HAS_UNO && !HAS_UNO_WINUI
		[Ignore("Fails on UWP branch as mixing WUX and MUX types causes errors.")]
#endif
		public async Task When_DragItemsCompleted_Duplicate_Uses_Whole_Tree_Parent()
		{
			var duplicate = new TestTreeNodeModel("duplicate");
			var hiddenParent = new TestTreeNodeModel("hidden")
			{
				duplicate,
			};
			var treeView = new TreeView
			{
				Width = 300,
				Height = 400,
				ItemTemplate = TreeViewItemTemplate,
				ItemsSource = new ObservableCollection<TestTreeNodeModel>
				{
					hiddenParent,
					duplicate,
				},
			};
			object newParentItem = null;
			var dragCompleted = false;
			treeView.DragItemsCompleted += (_, args) =>
			{
				newParentItem = args.NewParentItem;
				dragCompleted = true;
			};

			try
			{
				await UITestHelper.Load(treeView);

				var hiddenParentNode = treeView.RootNodes[0];
				var visibleDuplicateNode = treeView.RootNodes[1];
				hiddenParent.IsExpanded = false;
				treeView.Collapse(hiddenParentNode);
				await WindowHelper.WaitForIdle();

				var visibleDuplicateContainer = (TreeViewItem)treeView.ContainerFromNode(visibleDuplicateNode);
				Assert.IsNotNull(visibleDuplicateContainer);

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();
				var bounds = visibleDuplicateContainer.GetAbsoluteBoundsRect();

				mouse.Press(bounds.GetMidX(), bounds.GetMidY());
				await WindowHelper.WaitForIdle();
				mouse.MoveBy(0, 16);
				await WindowHelper.WaitForIdle();
				mouse.MoveBy(20, 20);
				await WindowHelper.WaitForIdle();
				mouse.Release();
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(dragCompleted);
				Assert.AreSame(hiddenParent, newParentItem);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
#endif

		[TestMethod]
		public async Task When_SelectedItem_Duplicate_Prefers_Visible_Node()
		{
			var duplicate = new TestTreeNodeModel("duplicate");
			var hiddenParent = new TestTreeNodeModel("hidden")
			{
				duplicate,
			};
			var treeView = new TreeView
			{
				Width = 300,
				Height = 400,
				ItemTemplate = TreeViewItemTemplate,
				ItemsSource = new ObservableCollection<TestTreeNodeModel>
				{
					hiddenParent,
					duplicate,
				},
			};

			try
			{
				await UITestHelper.Load(treeView);

				var hiddenParentNode = treeView.RootNodes[0];
				var hiddenDuplicateNode = hiddenParentNode.Children[0];
				var visibleDuplicateNode = treeView.RootNodes[1];
				Assert.AreSame(duplicate, hiddenDuplicateNode.Content);
				Assert.AreSame(duplicate, visibleDuplicateNode.Content);

				hiddenParent.IsExpanded = false;
				treeView.Collapse(hiddenParentNode);
				await WindowHelper.WaitForIdle();

				treeView.SelectedItem = duplicate;
				await WindowHelper.WaitForIdle();

				Assert.AreSame(visibleDuplicateNode, treeView.SelectedNode);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
		[TestMethod]
		[PlatformSensitive]
		[RequiresFullWindow]
		public async Task When_ItemTemplateSelector_DataTemplate_Root_IsNot_TreeViewItem()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // "System.NotImplementedException: RenderTargetBitmap is not supported on this platform.";
			}

			Border border = null;

			var sp = new StackPanel
			{
				Background = new SolidColorBrush(Colors.Blue),
				Children =
				{
					new TreeView
					{
						ItemsSource = "12",
						ItemTemplateSelector = new TreeItemTemplateSelector
						{
							Template = new DataTemplate(null, (_, _) => border = new Border
							{
								Background = new SolidColorBrush(Microsoft.UI.Colors.Red),
								Width = 100,
								Height = 100,
								Child = new TextBlock().Apply(tb => tb.SetBinding(TextBlock.TextProperty, new Binding()))
							})
						}
					}
				}
			};

			await UITestHelper.Load(sp);

			var tv = sp.FindFirstDescendant<TreeView>();

			Assert.IsNotNull(border);
			var containerX = border.GetAbsoluteBoundsRect().X;
			var screenshot = await UITestHelper.ScreenShot(tv);

			var tvi = sp.FindFirstDescendant<TreeViewItem>();
			var x = containerX + 50d;
			ImageAssert.HasColorAt(screenshot, new Point(x, screenshot.Height / 4), Microsoft.UI.Colors.Red);
			ImageAssert.HasColorAt(screenshot, new Point(x, screenshot.Height * 3 / 4), Microsoft.UI.Colors.Red);

			((TreeViewItem)sp.FindFirstDescendant<TreeViewList>().ContainerFromIndex(0)).ActualHeight.Should().BeApproximately(112, 1);
			((TreeViewItem)sp.FindFirstDescendant<TreeViewList>().ContainerFromIndex(1)).ActualHeight.Should().BeApproximately(112, 1);
			Assert.AreEqual("1", ((ContentPresenter)((TreeViewItem)sp.FindFirstDescendant<TreeViewList>().ContainerFromIndex(0)).FindName("ContentPresenter")).FindFirstDescendant<TextBlock>().Text);
			Assert.AreEqual("2", ((ContentPresenter)((TreeViewItem)sp.FindFirstDescendant<TreeViewList>().ContainerFromIndex(1)).FindName("ContentPresenter")).FindFirstDescendant<TextBlock>().Text);
		}
#endif

		[TestMethod]
		public async Task When_SubList_Of_Last_Item_Cleared()
		{
			var initial_Depth_0 = 0;
			var initial_Depth_1 = 64;
			var initial_Depth_2 = 96;

			var treeView = new TreeView();
			treeView.ItemTemplate = TreeViewItemTemplate;
			var testViewModelItems = Enumerable.Range(0, 2).Select(_ => Get_Depth_0_Item()).ToArray();
			treeView.ItemsSource = testViewModelItems;
			WindowHelper.WindowContent = treeView;

			await WindowHelper.WaitForLoaded(treeView);

			await WindowHelper.WaitForNonNull(() => treeView.ContainerFromItem(testViewModelItems.Last().Items.First().Items.Last()));

			var currentItem = testViewModelItems.First().Items.Last().Items.First();

			Assert.IsNotNull(treeView.ContainerFromItem(currentItem));

			testViewModelItems.First().Items.Last().Items.Clear();

			await WindowHelper.WaitFor(() => treeView.ContainerFromItem(currentItem) == null);

			TestTreeNodeModel Get_Depth_0_Item() => new TestTreeNodeModel($"Item {++initial_Depth_0}")
			{
				Get_Depth_1_Item(),
				Get_Depth_1_Item(),
				Get_Depth_1_Item(),
			};
			TestTreeNodeModel Get_Depth_1_Item() => new TestTreeNodeModel($"Subitem {(char)(++initial_Depth_1)}")
			{
				Get_Depth_2_Item(),
				Get_Depth_2_Item(),
			};
			TestTreeNodeModel Get_Depth_2_Item() => new TestTreeNodeModel($"Subitem {(char)(++initial_Depth_2)}");
		}

		[TestMethod]
		[CombinatorialData]
		public async Task When_SelectedItem_Expanded(
			[CombinatorialValues("1", "111")] string labelToSelect, bool useBinding)
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetFlattenNodes().FirstOrDefault(x => x.Label == labelToSelect) ?? throw new InvalidOperationException($"failed to find node: {labelToSelect}");
			tvm.SelectedItem = targetItem;

			var SUT = new TreeView()
			{
				ItemTemplate = TreeViewItemTemplate,
				DataContext = tvm,
			};
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			if (useBinding)
			{
				SUT.SetBinding(TreeView.ItemsSourceProperty, new Binding() { Path = new(nameof(tvm.ItemsSource)), Mode = BindingMode.TwoWay });
				SUT.SetBinding(TreeView.SelectedItemProperty, new Binding() { Path = new(nameof(tvm.SelectedItem)), Mode = BindingMode.TwoWay });
			}
			else
			{
				SUT.ItemsSource = tvm.ItemsSource;
				SUT.SelectedItem = tvm.SelectedItem;
			}

			await UITestHelper.Load(setup);

			Assert.AreEqual(targetItem, tvm.SelectedItem, "invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "invalid SUT.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "invalid SUT.SelectedNode.Content");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "selected node is not selected");
#endif
		}

		[TestMethod]
		[DataRow("1")]
		[DataRow("111")]
		public async Task When_IsSelectedItem_Expanded(string labelToSelect)
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetFlattenNodes().FirstOrDefault(x => x.Label == labelToSelect) ?? throw new InvalidOperationException($"failed to find node: {labelToSelect}");
			targetItem.IsSelected = true;

			var SUT = new TreeView()
			{
				ItemTemplate = TreeViewItemTemplate,
				DataContext = tvm,
				ItemsSource = tvm.ItemsSource,
			};
			SUT.SetBinding(TreeView.SelectedItemProperty, new Binding() { Path = new(nameof(tvm.SelectedItem)), Mode = BindingMode.TwoWay });
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			await UITestHelper.Load(setup);

			Assert.AreEqual(targetItem, tvm.SelectedItem, "invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "invalid SUT.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "invalid SUT.SelectedNode.Content");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "selected node is not selected");
#endif
		}

		[TestMethod]
		public async Task When_SelectedItem_NotExpandedToExpanded()
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetNode("111");
			tvm.SelectedItem = targetItem;
			tvm.ApplyToAllNodes(x => x.IsExpanded = false);

			var SUT = new TreeView()
			{
				ItemTemplate = TreeViewItemTemplate,
				DataContext = tvm,
				ItemsSource = tvm.ItemsSource,
				SelectedItem = tvm.SelectedItem,
			};
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			await UITestHelper.Load(setup);

			// assert: before expanding
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[collapsed]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[collapsed]invalid SUT.SelectedItem");
			Assert.IsNull(SUT.SelectedNode, "[collapsed]invalid SUT.SelectedNode should be null");
			Assert.IsNull(SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem)), "[collapsed]selected node should not exist yet");

			// expand the ancestry from top-down
			for (int i = 1; i < targetItem.Label.Length; i++)
			{
				tvm.GetNode(targetItem.Label.Substring(0, i)).IsExpanded = true;
				await UITestHelper.WaitForIdle();
			}

			// assert: after expanding
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[expanded]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[expanded]invalid SUT.SelectedItem");
			// TreeView.SelectedNode: on windows, this value remains null before AND after expanded/materialization.
			// It seems to be only set from UI? Setting SelectedItem to materialized item doesn't seem to update SelectedNode..?
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "[expanded]invalid SUT.SelectedNode.Content");
			//Assert.AreEqual(null, SUT.SelectedNode, "[expanded]invalid SUT.SelectedNode should still be null");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[expanded]selected node is not selected");
#endif
		}

		[TestMethod]
		public async Task When_IsSelectedItem_NotExpandedToExpanded()
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetNode("111");
			targetItem.IsSelected = true;
			tvm.ApplyToAllNodes(x => x.IsExpanded = false);

			var SUT = new TreeView()
			{
				ItemTemplate = TreeViewItemTemplate,
				DataContext = tvm,
				ItemsSource = tvm.ItemsSource,
			};
			SUT.SetBinding(TreeView.SelectedItemProperty, new Binding() { Path = new(nameof(tvm.SelectedItem)), Mode = BindingMode.TwoWay });
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			await UITestHelper.Load(setup);

			// assert: before expanding
			Assert.IsNull(tvm.SelectedItem, "[collapsed]invalid tvm.SelectedItem");
			Assert.IsNull(SUT.SelectedItem, "[collapsed]invalid SUT.SelectedItem");
			Assert.IsNull(SUT.SelectedNode, "[collapsed]invalid SUT.SelectedNode should be null");
			Assert.IsNull(SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem)), "[collapsed]selected node should not exist yet");

			// expand the ancestry from top-down
			for (int i = 1; i < targetItem.Label.Length; i++)
			{
				tvm.GetNode(targetItem.Label.Substring(0, i)).IsExpanded = true;
				await UITestHelper.WaitForIdle();
			}

			// assert: after expanding
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[expanded]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[expanded]invalid SUT.SelectedItem");
			// TreeView.SelectedNode: on windows, this value remains null before AND after expanded/materialization.
			// It seems to be only set from UI? Setting SelectedItem to materialized item doesn't seem to update SelectedNode..?
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "[expanded]invalid SUT.SelectedNode.Content");
			//Assert.AreEqual(null, SUT.SelectedNode, "[expanded]invalid SUT.SelectedNode should still be null");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[expanded]selected node is not selected");
#endif
		}

		[TestMethod]
		public async Task When_SelectedItem_ParentCollapsed()
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetNode("111");
			tvm.SelectedItem = targetItem;

			var SUT = new TreeView()
			{
				// using the template without the IsSelected binding
				// to prevent re-selection (in step-2) from saved IsSelected state (from step-0)
				ItemTemplate = TreeViewItemTemplate_WithoutIsSelectedBinding,
				DataContext = tvm,
				ItemsSource = tvm.ItemsSource,
			};
			SUT.SetBinding(TreeView.SelectedItemProperty, new Binding() { Path = new(nameof(tvm.SelectedItem)), Mode = BindingMode.TwoWay });
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			await UITestHelper.Load(setup);

			// step 0: starting with parent expanded
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[step0]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[step0]invalid SUT.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "[step0]invalid SUT.SelectedNode.Content");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[step0]target node is not selected");
#endif

			// step 1: collapsing parent should cause deselection
			tvm.GetNode("11").IsExpanded = false;
			await UITestHelper.WaitForIdle();
			SUT.ToString();
			Assert.IsNull(tvm.SelectedItem, "[step1]tvm.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedItem, "[step1]SUT.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedNode, "[step1]SUT.SelectedNode should be null");
			Assert.IsNull(SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem)), "target node should no longer be present.");

			// step 2: re-expanding parent should still keep selection empty
			// as it has been cleared, and "normally" nothing here should re-select it
			tvm.GetNode("11").IsExpanded = true;
			await UITestHelper.WaitForIdle();
			SUT.ToString();
			Assert.IsNull(tvm.SelectedItem, "[step2]tvm.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedItem, "[step2]SUT.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedNode, "[step2]SUT.SelectedNode should be null");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.UnSelected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[step2]target node should not be selected");
#endif
		}

		[TestMethod]
		public async Task When_IsSelectedItem_ParentCollapsed()
		{
			var tvm = new TestTreeViewModel
			{
				new("1")
				{
					new("11")
					{
						new("111"),
						new("112"),
					},
					new("12"),
				},
				new("2"),
			};
			var targetItem = tvm.GetNode("111");
			targetItem.IsSelected = true;

			var SUT = new TreeView()
			{
				ItemTemplate = TreeViewItemTemplate, // with IsSelected two-way binding
				DataContext = tvm,
				ItemsSource = tvm.ItemsSource,
			};
			SUT.SetBinding(TreeView.SelectedItemProperty, new Binding() { Path = new(nameof(tvm.SelectedItem)), Mode = BindingMode.TwoWay });
			var setup = new StackPanel()
			{
				Children =
				{
					new TextBlock()
						.Apply(x => x.SetBinding(TextBlock.TextProperty, new Binding { Source = SUT, Path = new(nameof(SUT.SelectedItem)) })),
					SUT
				},
			};

			await UITestHelper.Load(setup);

			// step 0: starting with parent expanded
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[step0]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[step0]invalid SUT.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "[step0]invalid SUT.SelectedNode.Content");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[step0]target node is not selected");
#endif

			// step 1: collapsing parent should cause deselection
			tvm.GetNode("11").IsExpanded = false;
			await UITestHelper.WaitForIdle();
			SUT.ToString();
			Assert.IsNull(tvm.SelectedItem, "[step1]tvm.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedItem, "[step1]SUT.SelectedItem should be null");
			Assert.IsNull(SUT.SelectedNode, "[step1]SUT.SelectedNode should be null");
			Assert.IsNull(SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem)), "selected node should no longer be present.");

			// step 2: normally, re-expanding parent shouldn't change selection from its previous null state
			// however, the IsSelected=true on the model, should cause the tree-view to reselect it.
			tvm.GetNode("11").IsExpanded = true;
			await UITestHelper.WaitForIdle();
			SUT.ToString();
			Assert.AreEqual(targetItem, tvm.SelectedItem, "[step2]invalid tvm.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedItem, "[step2]invalid SUT.SelectedItem");
			Assert.AreEqual(targetItem, SUT.SelectedNode?.Content, "[step2]invalid SUT.SelectedNode.Content");
#if HAS_UNO
			Assert.AreEqual(TreeNodeSelectionState.Selected, SUT.NodeFromContainer(SUT.ContainerFromItem(targetItem))?.SelectionState, "[step2]target node is not selected");
#endif
		}

		[TestMethod]
		public async Task When_Simple_ItemsSource()
		{
			var SUT = new TreeView()
			{
				ItemsSource = new int[] { 1, 2 }
			};
			await UITestHelper.Load(SUT);
		}
	}
	public partial class Given_TreeView // helper methods, view-models
	{
		// below models are prefixed with Test- to not confuse with actually TreeView inner model..:
		public class TestTreeViewModel : ViewModelBase, IEnumerable<TestTreeNodeModel>
		{
			private TestTreeNodeModel selectedItem;

			public TestTreeNodeModel SelectedItem { get => selectedItem; set => SetAndRaiseIfChanged(ref selectedItem, value); }
			public ObservableCollection<TestTreeNodeModel> ItemsSource { get; init; } = new();

			#region Collection Initializer support
			public void Add(TestTreeNodeModel item) => ItemsSource.Add(item);
			public IEnumerator<TestTreeNodeModel> GetEnumerator() => ItemsSource.GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => ItemsSource.GetEnumerator();
			#endregion

			public IEnumerable<TestTreeNodeModel> GetFlattenNodes()
			{
				// workaround: Flatten has ambiguous overloads for windows build...
				foreach (var item in ItemsSource)
				{
					yield return item;
					foreach (var nested in item.GetFlattenNodes())
					{
						yield return nested;
					}
				}
			}
			public TestTreeNodeModel/*?*/ FindNode(string label) => GetFlattenNodes().FirstOrDefault(x => x.Label == label);
			public TestTreeNodeModel GetNode(string label) => FindNode(label) ?? throw new ArgumentException($"failed to find node: {label}");
			public void ApplyToAllNodes(Action<TestTreeNodeModel> apply)
			{
				// workaround: ForEach has ambiguous overloads for windows build...
				foreach (var item in GetFlattenNodes())
				{
					apply(item);
				}
			}

			public string TreeGraph()
			{
				var buffer = new StringBuilder();
				foreach (var item in ItemsSource)
				{
					Walk(item);
				}
				return buffer.ToString();

				void Walk(TestTreeNodeModel item, int depth = 0)
				{
					buffer
						.Append(new string(' ', depth * 4))
						.Append(item.ToString())
						.AppendLine();
					foreach (var child in item.Items)
					{
						Walk(child, depth + 1);
					}
				}
			}
		}
		public class TestTreeNodeModel : ViewModelBase, IEnumerable<TestTreeNodeModel>
		{
			private string label;
			private bool isSelected;
			private bool isExpanded;

			public string Label { get => label; set => SetAndRaiseIfChanged(ref label, value); }
			public bool IsSelected { get => isSelected; set => SetAndRaiseIfChanged(ref isSelected, value); }
			public bool IsExpanded { get => isExpanded; set => SetAndRaiseIfChanged(ref isExpanded, value); }
			public ObservableCollection<TestTreeNodeModel> Items { get; } = new();

			public TestTreeNodeModel(string label, bool isSelected = false, bool isExpanded = true)
			{
				this.label = label;
				this.isSelected = isSelected;
				this.isExpanded = isExpanded;
			}

			public void RegisterPropertyChanged(string propertyName, Action<TestTreeNodeModel> callback)
			{
				PropertyChanged += (s, e) =>
				{
					if (e.PropertyName == propertyName)
					{
						callback(this);
					}
				};
			}

			public override string ToString() => string.Concat(
				IsExpanded ? "+" : "-",
				IsSelected ? "[S]" : "",
				" ",
				Label
			);

			#region Collection Initializer support
			public void Add(TestTreeNodeModel item) => Items.Add(item);
			public IEnumerator<TestTreeNodeModel> GetEnumerator() => Items.GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => Items.GetEnumerator();
			#endregion

			public IEnumerable<TestTreeNodeModel> GetFlattenNodes()
			{
				foreach (var item in Items)
				{
					yield return item;
					foreach (var nested in item.GetFlattenNodes())
					{
						yield return nested;
					}
				}
			}
		}

		public class TreeItemTemplateSelector : DataTemplateSelector
		{
			public DataTemplate Template { get; set; }
			protected override DataTemplate SelectTemplateCore(object item) => Template;
		}
	}

#if HAS_UNO
	partial class CustomTreeViewList : TreeViewList
	{
		protected override DependencyObject GetContainerForItemOverride()
		{
			var targetItem = new TestableTreeViewItem() { IsGeneratedContainer = true }; // Uno specific IsGeneratedContainer
			return targetItem;
		}
	}

	partial class TestableTreeViewItem : TreeViewItem
	{
		public static bool DraggingThrewException { get; set; }

		protected override void OnDragEnter(Microsoft.UI.Xaml.DragEventArgs args)
		{
			try
			{
				base.OnDragEnter(args);
			}
			catch (Exception)
			{
				DraggingThrewException = true;
			}
		}

		protected override void OnDragOver(Microsoft.UI.Xaml.DragEventArgs args)
		{
			try
			{
				base.OnDragOver(args);
			}
			catch (Exception)
			{
				DraggingThrewException = true;
			}
		}
	}
#endif
}
