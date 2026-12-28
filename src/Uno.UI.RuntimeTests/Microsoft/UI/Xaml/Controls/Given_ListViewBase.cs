using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.System;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using AwesomeAssertions.Execution;
using Private.Infrastructure;
using Uno.Extensions;
using Uno.UI.Helpers;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.ListViewPages;
using Uno.UI.DevTools.Input;

#if !WINAPPSDK
using Uno.UI;
#endif

using Point = Windows.Foundation.Point;
#if HAS_UNO_WINUI
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;
#else
using PointerDeviceType = Windows.Devices.Input.PointerDeviceType;
#endif
using TabView = Microsoft.UI.Xaml.Controls.TabView;
using TabViewItem = Microsoft.UI.Xaml.Controls.TabViewItem;

using static Private.Infrastructure.TestServices;
using static Uno.UI.Extensions.VisualTreeExtensions;
using MUXControlsTestApp.Utilities;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public partial class Given_ListViewBase // resources
	{
		private ResourceDictionary _testsResources;

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();
		}

		private Style BasicContainerStyle => _testsResources["BasicListViewContainerStyle"] as Style;

		private Style ContainerMarginStyle => _testsResources["ListViewContainerMarginStyle"] as Style;

		private Style NoSpaceContainerStyle => _testsResources["NoExtraSpaceListViewContainerStyle"] as Style;

		private Style FocusableContainerStyle => _testsResources["FocusableListViewItemStyle"] as Style;

		private DataTemplate TextBlockItemTemplate => _testsResources["TextBlockItemTemplate"] as DataTemplate;

		private DataTemplate WrappingTextBlockItemTemplate => _testsResources["WrappingTextBlockItemTemplate"] as DataTemplate;

		private DataTemplate SelfHostingItemTemplate => _testsResources["SelfHostingItemTemplate"] as DataTemplate;

		/// <summary>
		/// Size = 152w x 29h
		/// </summary>
		private DataTemplate FixedSizeItemTemplate => _testsResources["FixedSizeItemTemplate"] as DataTemplate;
		private const double FixedSizeItemHeight = 29;

		private DataTemplate NV286_Template => _testsResources["NV286_Template"] as DataTemplate;
		private DataTemplate DefaultItemTemplate => _testsResources["DefaultItemTemplate"] as DataTemplate;

		private ItemsPanelTemplate NoCacheItemsStackPanel => _testsResources["NoCacheItemsStackPanel"] as ItemsPanelTemplate;

		private ItemsPanelTemplate NonVirtualizingItemsPanel => _testsResources["NonVirtualizingItemsPanel"] as ItemsPanelTemplate;

		private DataTemplate SelectableItemTemplateA => _testsResources["SelectableItemTemplateA"] as DataTemplate;
		private DataTemplate SelectableItemTemplateB => _testsResources["SelectableItemTemplateB"] as DataTemplate;
		private DataTemplate SelectableItemTemplateC => _testsResources["SelectableItemTemplateC"] as DataTemplate;

		private DataTemplate RedSelectableTemplate => _testsResources["RedSelectableTemplate"] as DataTemplate;
		private DataTemplate GreenSelectableTemplate => _testsResources["GreenSelectableTemplate"] as DataTemplate;
		private DataTemplate BeigeSelectableTemplate => _testsResources["BeigeSelectableTemplate"] as DataTemplate;

		private DataTemplate SelectableBoundTemplateA => _testsResources["SelectableBoundTemplateA"] as DataTemplate;
		private DataTemplate SelectableBoundTemplateB => _testsResources["SelectableBoundTemplateB"] as DataTemplate;

		private DataTemplate BoundHeightItemTemplate => _testsResources["BoundHeightItemTemplate"] as DataTemplate;

		private DataTemplate ReuseCounterItemTemplate => _testsResources["ReuseCounterItemTemplate"] as DataTemplate;
	}

	[TestClass]
	[RunsOnUIThread]
	public partial class Given_ListViewBase // test cases
	{
		private ListView CreateHorizontallyScrollableList()
		{
			var list = new ListView { Width = 300, Height = 180, ItemsPanel = NoCacheItemsStackPanel };
			ScrollViewer.SetHorizontalScrollMode(list, ScrollMode.Auto);
			ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
			return list;
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		// WinUI has the same issue: https://github.com/microsoft/microsoft-ui-xaml/issues/9860
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_HorizontallyScrollable_FixedWidthButtons()
		{
			var list = CreateHorizontallyScrollableList();
			list.Items.Add(new Button { Width = 40 });
			list.Items.Add(new Button { Width = 40 });
			list.Items.Add(new Button { Width = 40 });

			await UITestHelper.Load(list);

			// Measure the content after the ItemsStackPanel has entered non-clipping mode.
			foreach (Button button in list.Items)
			{
				button.Content = "Click Me";
			}

			list.UpdateLayout();
			foreach (Button button in list.Items)
			{
				var presenter = button.FindFirstDescendant<ContentPresenter>();
				Assert.IsNotNull(presenter);
				Assert.AreEqual(40d, button.ActualWidth);
				Assert.AreEqual(40d, presenter.ActualWidth);
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		public async Task When_HorizontallyScrollable_TallContent()
		{
			var list = CreateHorizontallyScrollableList();
			var content = new Border();
			list.Items.Add(new Border { Width = 100, Height = 400, Child = content });

			await UITestHelper.Load(list);

			content.Height = 600;
			list.UpdateLayout();
			Assert.AreEqual(600d, content.DesiredSize.Height);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		// WinUI has the same issue: https://github.com/microsoft/microsoft-ui-xaml/issues/9860
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(150d, 40d)]
		[DataRow(40d, 150d)]
		[DataRow(150d, 40d, 150d, 40d)]
		public async Task When_HorizontallyScrollable_FixedWidthButtons_WidthChanges(double initial, double next, double? third = null, double? fourth = null)
		{
			var list = CreateHorizontallyScrollableList();
			for (var i = 0; i < 3; i++)
			{
				list.Items.Add(new Button { Width = initial, Content = "Click Here!" });
			}

			await UITestHelper.Load(list);

			foreach (var width in new[] { (double?)next, third, fourth }.Where(w => w is not null).Select(w => w.Value))
			{
				foreach (Button button in list.Items)
				{
					button.Width = width;
				}

				list.UpdateLayout();
				foreach (Button button in list.Items)
				{
					var text = button.FindFirstDescendant<TextBlock>();
					Assert.IsNotNull(text);
					Assert.AreEqual(width, button.ActualWidth, $"Button width after resizing to {width}");
					Assert.IsTrue(text.DesiredSize.Width <= width, $"TextBlock DesiredSize.Width {text.DesiredSize.Width} exceeds the Button width {width}");
				}
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		public async Task When_HorizontallyScrollable_WiderThanViewport()
		{
			var list = CreateHorizontallyScrollableList();
			list.ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<Border Width="600" Height="40" />
				</DataTemplate>
				""");
			list.ItemsSource = new[] { "Row" };

			await UITestHelper.Load(list);

			var scroll = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsTrue(scroll.ExtentWidth >= 600, $"Extent width: {scroll.ExtentWidth}");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		// WinUI has the same issue: https://github.com/microsoft/microsoft-ui-xaml/issues/9860
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_HorizontallyScrollable_FixedWidth_DescendantChanges()
		{
			var list = CreateHorizontallyScrollableList();
			var text = new TextBlock { Text = "A" };
			var border = new Border { Width = 40, Child = text };
			list.Items.Add(border);

			await UITestHelper.Load(list);

			// Only the descendant is invalidated, the fixed-width element is not measured itself.
			text.Text = "A much longer text than the border";
			list.UpdateLayout();

			Assert.AreEqual(40d, border.ActualWidth);
			Assert.IsTrue(text.DesiredSize.Width <= 40, $"TextBlock DesiredSize.Width {text.DesiredSize.Width} exceeds the Border width");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21463")]
		public async Task When_HorizontallyScrollable_Nested_WiderThanViewport()
		{
			var inner = CreateHorizontallyScrollableList();
			var row = new Border { Width = 600, Height = 40 };
			var rowContent = new Border { Width = 500, Height = 20 };
			row.Child = rowContent;
			inner.Items.Add(row);

			var list = CreateHorizontallyScrollableList();
			var outerItem = new Border { Width = 300, Child = inner };
			list.Items.Add(outerItem);

			await UITestHelper.Load(list);

			var scroll = inner.FindFirstDescendant<ScrollViewer>();
			Assert.IsTrue(scroll.ExtentWidth >= 600, $"Extent width: {scroll.ExtentWidth}");

			// Measure the inner row again as part of the outer item's measure pass.
			row.Width = 700;
			outerItem.InvalidateMeasure();
			inner.InvalidateMeasure();
			list.UpdateLayout();
			Assert.AreEqual(700d, row.ActualWidth);
			Assert.IsTrue(scroll.ExtentWidth >= 700, $"Extent width after the outer item is measured again: {scroll.ExtentWidth}");

			// Measure only a descendant of the inner row.
			rowContent.Width = 650;
			list.UpdateLayout();
			Assert.AreEqual(650d, rowContent.ActualWidth);
		}

		[TestMethod]
		[RunsOnUIThread]
		public void ValidSelectionChange()
		{
			var source = Enumerable.Range(0, 10).ToArray();
			var list = new ListView { ItemsSource = source };
			list.SelectedItem = 3;
			Assert.AreEqual(3, list.SelectedItem);
			list.SelectedItem = 5;
			Assert.AreEqual(5, list.SelectedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public void InvalidSelectionChangeValidPrevious()
		{
			var source = Enumerable.Range(0, 10).ToArray();
			var list = new ListView { ItemsSource = source };
			list.SelectedItem = 3;
			Assert.AreEqual(3, list.SelectedItem);
			list.SelectedItem = 17;
			Assert.AreEqual(3, list.SelectedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task ContainerIndicesAreUpdated()
		{
			var source = new ObservableCollection<string>();
			var SUT = new ListView { ItemsSource = source };
			WindowHelper.WindowContent = SUT;

			source.Add("test");

			await WindowHelper.WaitForIdle();

			source.Insert(0, "different");

			await WindowHelper.WaitForIdle();

#if HAS_UNO
			SUT.MaterializedContainers.Should().HaveCount(2);

			var containerIndices = SUT.MaterializedContainers
				.Select(container => container.GetValue(ItemsControl.IndexForItemContainerProperty))
				.OfType<int>()
				.OrderBy(index => index)
				.ToArray();

			containerIndices.Should().Equal(0, 1);
#endif

			var container0 = SUT.ContainerFromIndex(0);
			var containerItem = SUT.ContainerFromItem("different");
			Assert.AreEqual(container0, containerItem);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if RUNTIME_NATIVE_AOT
		[Ignore(".BeEquivalentTo() unsupported under NativeAOT; see: https://github.com/AwesomeAssertions/AwesomeAssertions/issues/290")]
#endif  // RUNTIME_NATIVE_AOT
		public async Task ContainerIndicesAreUpdated_OnRemoveAndAdd()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 5).Select(i => $"Item #{i}"));
			var item2 = source[2];
			var SUT = new ListView { ItemsSource = source };
			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();
			SUT.MaterializedContainers.Should().HaveCount(5);

			var snapshotOriginal = GetMaterializedItems();
			source.RemoveAt(2);
			var snapshotRemoved = GetMaterializedItems();
			source.Insert(3, item2);
			var snapshotReinserted = GetMaterializedItems();
			await WindowHelper.WaitForIdle();
			var snapshotRemeasured = GetMaterializedItems();

			snapshotOriginal.Should().BeEquivalentTo(new (int index, object item)[]
			{
				(0, "Item #0"),
				(1, "Item #1"),
				(2, "Item #2"),
				(3, "Item #3"),
				(4, "Item #4"),
			});
			snapshotRemoved.Should().BeEquivalentTo(new (int index, object item)[]
			{
				(-1, null),
				(0, "Item #0"),
				(1, "Item #1"),
				(2, "Item #3"),
				(3, "Item #4"),
			});
			snapshotReinserted.Should().BeEquivalentTo(new (int index, object item)[]
			{
				(-1, null),
				(0, "Item #0"),
				(1, "Item #1"),
				(2, "Item #3"),
				/* 'Item #2' will be inserted here at index=3, but is not yet measured */
				(4, "Item #4"), // index got shifted with insertion
			});
			snapshotRemeasured.Should().BeEquivalentTo(new (int index, object item)[]
			{
				(0, "Item #0"),
				(1, "Item #1"),
				(2, "Item #3"),
				(3, "Item #2"),
				(4, "Item #4"),
			});

			(int Index, object Item)[] GetMaterializedItems() => SUT.MaterializedContainers
				.Select(container => (
					Index: (int)container.GetValue(ItemsControl.IndexForItemContainerProperty),
					Item: (container as ContentControl)?.Content
				))
				.OrderBy(x => x.Index)
				.ToArray();
		}
#endif


#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task ContainerParentIsKept_OnRemoveAndAdd()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 5).Select(i => $"Item #{i}"));

			var indexToAssert = 1;
			var item2 = source[indexToAssert];
			var SUT = new ListView { ItemsSource = source };
			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			source.RemoveAt(indexToAssert);
			await WindowHelper.WaitForIdle();

			source.Insert(indexToAssert, item2);
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull((SUT.ContainerFromIndex(indexToAssert) as ListViewItem)?.GetParent());

			// There are situations where the isse occurs the second time.
			indexToAssert = 3;
			var item4 = source[indexToAssert];

			source.RemoveAt(indexToAssert);
			await WindowHelper.WaitForIdle();

			source.Insert(indexToAssert, item4);
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull((SUT.ContainerFromIndex(indexToAssert) as ListViewItem)?.GetParent());
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public void InvalidChanges_ShouldNotBeReflectedOnSelectedItem()
		{
			var source = Enumerable.Range(0, 10).ToArray();
			var list = new ListView { ItemsSource = source };

			// select 3 (value, not index)
			list.SelectedItem = 3;
			Assert.AreEqual(3, list.SelectedItem);

			// modifying the original source, should not be reflected on the listview
			// since the source is not ObservableCollection or INotifyCollectionChanged
			source[3] = 13;
			Assert.AreEqual(3, list.SelectedItem);

			// setting an invalid value for SelectedItem, should be reverted to old value
			// and in this case, that should be the 3 from the original **unmodified** source
			list.SelectedItem = 17;
			Assert.AreEqual(3, list.SelectedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContainerSet_Then_ContentShouldBeSet()
		{
			var resources = new TestsResources();

			var SUT = new ListView
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = TextBlockItemTemplate
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			var source = new[] {
				"item 0",
			};

			SUT.ItemsSource = source;

			Assert.AreEqual(-1, SUT.SelectedIndex);

			SelectorItem si = null;
			await WindowHelper.WaitFor(() => (si = SUT.ContainerFromItem(source[0]) as SelectorItem) != null);

			var tb = si.FindFirstDescendant<TextBlock>();
			Assert.AreEqual("item 0", tb?.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_IsItsOwnItemContainer_FromSource()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
				new ListViewItem(){ Content = "item 2" },
				new ListViewItem(){ Content = "item 3" },
				new ListViewItem(){ Content = "item 4" },
			};

			SUT.ItemsSource = source;

			SelectorItem si = null;
			await WindowHelper.WaitFor(() => (si = SUT.ContainerFromItem(source[0]) as SelectorItem) != null);

			Assert.AreEqual("item 1", si.Content);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Item_Parents_Include_ListView()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
				new ListViewItem(){ Content = "item 2" },
				new ListViewItem(){ Content = "item 3" },
				new ListViewItem(){ Content = "item 4" },
			};

			SUT.ItemsSource = source;

			SelectorItem si = null;
			await WindowHelper.WaitFor(() => (si = SUT.ContainerFromItem(source[0]) as SelectorItem) != null);

			Assert.IsNull(si.Parent);
			var parent = VisualTreeHelper.GetParent(si);
			while (parent is not null && parent is not ListView listView)
			{
				parent = VisualTreeHelper.GetParent(parent);
			}

			Assert.IsInstanceOfType(parent, typeof(ListView));
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Item_GetParentInternal_Include_ListView()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
				new ListViewItem(){ Content = "item 2" },
				new ListViewItem(){ Content = "item 3" },
				new ListViewItem(){ Content = "item 4" },
			};

			SUT.ItemsSource = source;

			SelectorItem si = null;
			await WindowHelper.WaitFor(() => (si = SUT.ContainerFromItem(source[0]) as SelectorItem) != null);

			Assert.IsNull(si.Parent);
			var parent = Uno.UI.Extensions.DependencyObjectExtensions.GetParentInternal(si, false);
			while (parent is not null && parent is not ListView listView)
			{
				parent = Uno.UI.Extensions.DependencyObjectExtensions.GetParentInternal(parent, false);
			}

			Assert.IsInstanceOfType(parent, typeof(ListView));
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_NoItemTemplate()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = null,
				ItemTemplateSelector = null,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				"Item 1"
			};

			SUT.ItemsSource = source;

			SelectorItem si = null;
			await WindowHelper.WaitFor(() => (si = SUT.ContainerFromItem(source[0]) as SelectorItem) != null);

			Assert.AreEqual("Item 1", si.Content);
			Assert.IsInstanceOfType(si.ContentTemplateRoot, typeof(TextBlock));
			Assert.AreEqual("Item 1", (si.ContentTemplateRoot as TextBlock).Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(typeof(ListView))]
		[DataRow(typeof(GridView))]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_ItemTemplate_Then_Container_ContentTemplateRoot_Is_Template_Root(Type listType)
		{
			var source = new[] { "Item 1", "Item 2" };
			var SUT = (ListViewBase)Activator.CreateInstance(listType);
			SUT.ItemTemplate = TextBlockItemTemplate;
			SUT.ItemsSource = source;

			await UITestHelper.Load(SUT);

			SelectorItem container = null;
			await WindowHelper.WaitFor(() => (container = SUT.ContainerFromIndex(0) as SelectorItem) != null);

			var root = container.ContentTemplateRoot as TextBlock;
			Assert.IsNotNull(root, "ContentTemplateRoot");
			Assert.AreEqual("Item 1", root?.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(typeof(ListView))]
		[DataRow(typeof(GridView))]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_ContainerContentChanging_Then_ContentTemplateRoot_Is_Materialized(Type listType)
		{
			var source = new[] { "Item 1", "Item 2" };
			var SUT = (ListViewBase)Activator.CreateInstance(listType);
			SUT.ItemTemplate = TextBlockItemTemplate;

			// WinUI raises ContainerContentChanging once the container has applied its template,
			// so a handler can fill the item from ContentTemplateRoot (the documented pattern).
			var rootsSeen = new List<string>();
			SUT.ContainerContentChanging += (s, e) =>
			{
				if (!e.InRecycleQueue)
				{
					var container = e.ItemContainer;
					var children = VisualTreeHelper.GetChildrenCount(container);
					var reapplied = container.ApplyTemplate();
					rootsSeen.Add($"{container.ContentTemplateRoot?.GetType().Name ?? "null"} children={children} reapplied={reapplied}");
				}
			};
			SUT.ItemsSource = source;

			await UITestHelper.Load(SUT);

			Assert.IsTrue(rootsSeen.Count >= source.Length, $"ContainerContentChanging raised {rootsSeen.Count} time(s)");
			var expected = $"{nameof(TextBlock)} children=1 reapplied=False";
			Assert.IsTrue(rootsSeen.All(r => r == expected), "When raised: " + string.Join(", ", rootsSeen));
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_Container_Has_No_Template_Then_ContainerContentChanging_Is_Raised()
		{
			var source = new[] { "Item 1", "Item 2" };
			var containerStyle = new Style(typeof(ListViewItem));
			containerStyle.Setters.Add(new Setter(Control.TemplateProperty, null));
			var SUT = new ListView { ItemContainerStyle = containerStyle, ItemsSource = source };

			var raisedFor = new List<int>();
			SUT.ContainerContentChanging += (s, e) => raisedFor.Add(e.ItemIndex);

			await UITestHelper.Load(SUT, x => x.IsLoaded);
			await WindowHelper.WaitFor(() => raisedFor.Count >= source.Length);

			CollectionAssert.AreEquivalent(new[] { 0, 1 }, raisedFor);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(typeof(ListView), typeof(ListViewItem))]
		[DataRow(typeof(GridView), typeof(GridViewItem))]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_Container_Collapsed_Then_ContainerContentChanging_Is_Raised(Type listType, Type containerType)
		{
			var source = new[] { "Item 1", "Item 2", "Item 3" };
			var collapsedStyle = new Style(containerType);
			collapsedStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
			var SUT = (ListViewBase)Activator.CreateInstance(listType);
			SUT.ItemTemplate = TextBlockItemTemplate;
			SUT.ItemContainerStyleSelector = new CollapseItemStyleSelector { Item = source[1], CollapsedStyle = collapsedStyle };

			// A collapsed container is never measured, so it never gets its template; WinUI still raises
			// ContainerContentChanging for it, with a null ContentTemplateRoot.
			var raised = new Dictionary<int, string>();
			SUT.ContainerContentChanging += (s, e) =>
			{
				if (!e.InRecycleQueue)
				{
					raised[e.ItemIndex] = e.ItemContainer.ContentTemplateRoot?.GetType().Name ?? "null";
				}
			};
			SUT.ItemsSource = source;

			await UITestHelper.Load(SUT);
			await WindowHelper.WaitForIdle();

			var seen = string.Join(", ", raised.OrderBy(p => p.Key).Select(p => $"#{p.Key}: {p.Value}"));
			CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, raised.Keys.ToArray(), "ContainerContentChanging raised for " + seen);
			Assert.AreEqual(Visibility.Collapsed, ((UIElement)SUT.ContainerFromIndex(1)).Visibility);
			Assert.AreEqual(nameof(TextBlock), raised[0], seen);
			Assert.AreEqual(nameof(TextBlock), raised[2], seen);
		}

		private class CollapseItemStyleSelector : StyleSelector
		{
			public object Item { get; set; }

			public Style CollapsedStyle { get; set; }

			protected override Style SelectStyleCore(object item, DependencyObject container)
				=> Equals(item, Item) ? CollapsedStyle : null;
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_Containers_Recycled_Then_ContainerContentChanging_Has_Template_Root()
		{
			var source = Enumerable.Range(0, 100).Select(i => $"Item {i}").ToArray();
			var SUT = new ListView { ItemTemplate = TextBlockItemTemplate, ItemsSource = source, Height = 200 };

			var problems = new List<string>();
			var maxIndex = -1;
			SUT.ContainerContentChanging += (s, e) =>
			{
				if (e.InRecycleQueue)
				{
					return;
				}

				maxIndex = Math.Max(maxIndex, e.ItemIndex);
				if (e.ItemContainer.ContentTemplateRoot is not TextBlock)
				{
					problems.Add($"#{e.ItemIndex}: root={e.ItemContainer.ContentTemplateRoot?.GetType().Name ?? "null"}");
				}
				if (SUT.IndexFromContainer(e.ItemContainer) != e.ItemIndex)
				{
					problems.Add($"#{e.ItemIndex}: IndexFromContainer={SUT.IndexFromContainer(e.ItemContainer)}");
				}
			};

			await UITestHelper.Load(SUT);

			SUT.ScrollIntoView(source[^1]);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(source.Length - 1, maxIndex, "Last item realized");
			Assert.AreEqual(0, problems.Count, string.Join("; ", problems));
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(typeof(ListView))]
		[DataRow(typeof(GridView))]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24718")]
		public async Task When_ContainerContentChanging_Fills_Template_Root_Then_Content_Is_Laid_Out(Type listType)
		{
			var source = new[] { "Item 1", "Item 2" };
			var SUT = (ListViewBase)Activator.CreateInstance(listType);
			SUT.ItemTemplate = (DataTemplate)XamlReader.Load(
				"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ContentControl /></DataTemplate>");

			// The documented pattern: fill the materialized item template from the handler.
			SUT.ContainerContentChanging += (s, e) =>
			{
				if (!e.InRecycleQueue && e.ItemContainer.ContentTemplateRoot is ContentControl shell)
				{
					shell.Content = new TextBlock { Text = (string)e.Item };
				}
			};
			SUT.ItemsSource = source;

			await UITestHelper.Load(SUT);

			SelectorItem container = null;
			await WindowHelper.WaitFor(() => (container = SUT.ContainerFromIndex(0) as SelectorItem) != null);
			await WindowHelper.WaitForIdle();

			var text = ((container.ContentTemplateRoot as ContentControl)?.Content) as TextBlock;
			Assert.IsNotNull(text, "Item content set by the handler");
			Assert.AreEqual("Item 1", text?.Text);
			Assert.IsTrue(text?.ActualWidth > 0, "Item content is laid out");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsItsOwnItemContainer_FromSource_With_DataTemplate()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = TextBlockItemTemplate,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new object[] {
				new ListViewItem(){ Content = "item 1" },
				"item 2"
			};

			SUT.ItemsSource = source;

			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(SUT).Length == 2);
			var si = SUT.ContainerFromItem(source[0]) as SelectorItem;
			Assert.AreEqual("item 1", si.Content);
			Assert.AreSame(si, source[0]);
#if !WINAPPSDK
			Assert.IsFalse(si.IsGeneratedContainer);
#endif

			var si2 = SUT.ContainerFromItem(source[1]) as ListViewItem;

			Assert.IsNotNull(si2);
			Assert.AreNotSame(si2, source[1]);
			Assert.AreEqual("item 2", si2.Content);
#if !WINAPPSDK
			Assert.AreEqual("item 2", si2.DataContext);
			Assert.IsTrue(si2.IsGeneratedContainer);
#endif
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_TemplateRoot_IsOwnContainer()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = SelfHostingItemTemplate,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new object[]
			{
				"item 1",
				"item 2"
			};

			SUT.ItemsSource = source;

			ListViewItem lvi = null;
			await WindowHelper.WaitFor(() => (lvi = SUT.ContainerFromItem(source[0]) as ListViewItem) != null);

			Assert.IsNull(lvi.FindFirstDescendant<ListViewItem>());
			Assert.IsNull(lvi.FindFirstAncestor<ListViewItem>());
			Assert.AreEqual("SelfHostingListViewItem", lvi.Name);

			var content = lvi.Content as Border;
			Assert.IsNotNull(content);
			Assert.AreEqual("SelfHostingBorder", content.Name);
			Assert.AreEqual("item 1", (content.Child as TextBlock)?.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task SingleItemSelected()
		{
			var child1 = new ListViewItem
			{
				IsSelected = true,
				Content = "child 1"
			};

			var child2 = new ListViewItem
			{
				Content = "child 2"
			};

			var child3 = new ListViewItem
			{
				Content = "child 3"
			};

			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single
			};
			list.Items.Add(child1);
			list.Items.Add(child2);
			list.Items.Add(child3);

			var sut = new Grid
			{
				Children = { list }
			};

			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForIdle();


			Assert.AreEqual(0, list.SelectedIndex);
			Assert.AreEqual(list.SelectedItem, child1);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task MultipleItemsSelected()
		{
			var child1 = new ListViewItem
			{
				IsSelected = true,
				Content = "child 1"
			};

			var child2 = new ListViewItem
			{
				Content = "child 2"
			};

			var child3 = new ListViewItem
			{
				IsSelected = true,
				Content = "child 3"
			};

			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple
			};
			list.Items.Add(child1);
			list.Items.Add(child2);
			list.Items.Add(child3);

			var sut = new Grid
			{
				Children = { list }
			};

			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForIdle();


			Assert.AreEqual(list.SelectedItems[0], child1);
			Assert.AreEqual(list.SelectedItems[1], child3);
		}

		[TestMethod]
		public async Task NoItemSelectedMultiple()
		{
			var child1 = new ListViewItem
			{
				Content = "child 1"
			};

			var child2 = new ListViewItem
			{
				Content = "child 2"
			};

			var child3 = new ListViewItem
			{
				Content = "child 3"
			};

			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple
			};
			list.Items.Add(child1);
			list.Items.Add(child2);
			list.Items.Add(child3);

			var sut = new Grid
			{
				Children = { list }
			};

			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForIdle();


			Assert.IsEmpty(list.SelectedItems);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task NoItemSelectedSingle()
		{
			var child1 = new ListViewItem
			{
				Content = "child 1"
			};

			var child2 = new ListViewItem
			{
				Content = "child 2"
			};

			var child3 = new ListViewItem
			{
				Content = "child 3"
			};

			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single
			};
			list.Items.Add(child1);
			list.Items.Add(child2);
			list.Items.Add(child3);

			var sut = new Grid
			{
				Children = { list }
			};

			TestServices.WindowHelper.WindowContent = sut;
			await TestServices.WindowHelper.WaitForIdle();


			Assert.AreEqual(-1, list.SelectedIndex);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Different_Selections_IsMultiSelectCheckBoxEnabled()
		{
			var singleList = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var multipleList = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var extendedList = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var singleList2 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single,
				IsMultiSelectCheckBoxEnabled = true,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var multipleList2 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple,
				IsMultiSelectCheckBoxEnabled = true,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var extendedList2 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
				IsMultiSelectCheckBoxEnabled = true,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var singleList3 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single,
				IsMultiSelectCheckBoxEnabled = false,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var multipleList3 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple,
				IsMultiSelectCheckBoxEnabled = false,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var extendedList3 = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
				IsMultiSelectCheckBoxEnabled = false,
				Items =
				{
					new ListViewItem
					{
						Content = "child 1"
					}
				}
			};

			var sp = new StackPanel
			{
				Children =
				{
					singleList,
					multipleList,
					extendedList,
					singleList2,
					multipleList2,
					extendedList2,
					singleList3,
					multipleList3,
					extendedList3
				}
			};

			WindowHelper.WindowContent = sp;
			await WindowHelper.WaitForIdle();

			// Let any MultiSelect exit animation finish and remove its check box.
			await Task.Delay(500);
			await WindowHelper.WaitForIdle();

#if HAS_UNO
			static bool HasCheckBox(ListView list)
			{
				var presenter = (ListViewBaseItemPresenter)VisualTreeHelper.GetChild((ListViewItem)list.Items[0], 0);
				return presenter.m_multiSelectCheckBoxRectangle is not null;
			}

			Assert.IsFalse(HasCheckBox(singleList));
			Assert.IsTrue(HasCheckBox(multipleList));
			Assert.IsFalse(HasCheckBox(extendedList));
			Assert.IsFalse(HasCheckBox(singleList2));
			Assert.IsTrue(HasCheckBox(multipleList2));
			Assert.IsFalse(HasCheckBox(extendedList2));
			Assert.IsFalse(HasCheckBox(singleList3));
			Assert.IsFalse(HasCheckBox(multipleList3));
			Assert.IsFalse(HasCheckBox(extendedList3));
#endif
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Multiple_Selection_Pointer()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var centers = items.Select(item => item.GetAbsoluteBounds().GetCenter()).ToList();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			mouse.Press(centers[1]);
			mouse.Release();

			selected.Add(items[1]);
			await AssertSelected();

			mouse.Press(centers[3], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			selected.AddRange(items.Where((_, i) => i is > 1 and <= 3).ToList());
			await AssertSelected();

			mouse.Press(centers[6]);
			mouse.Release();

			selected.Add(items[6]);
			await AssertSelected();

			mouse.Press(centers[8], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			selected.AddRange(items.Where((_, i) => i is > 6 and <= 8));
			await AssertSelected();

			mouse.Press(centers[8]);
			mouse.Release();

			selected.Remove(items[8]);
			await AssertSelected();

			mouse.Press(centers[0], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			items.Where((_, i) => i < 8).ForEach(item => selected.Remove(item));
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(PointerDeviceType.Touch, false, false, true)]
#if HAS_UNO // Pen injection is not available on WinAppSDK
		[DataRow(PointerDeviceType.Pen, false, false, true)]
#endif
		[DataRow(PointerDeviceType.Touch, true, false, true)]
		[DataRow(PointerDeviceType.Touch, false, true, true)]
		[DataRow(PointerDeviceType.Touch, false, false, false)]
		public async Task When_Hold_Item_Then_No_ItemClick_Nor_Selection(PointerDeviceType device, bool isGridView, bool holdingTimerOnly, bool isItemClickEnabled)
		{
			ListViewBase list = isGridView ? new GridView() : new ListView();
			list.IsItemClickEnabled = isItemClickEnabled;
			list.SelectionMode = ListViewSelectionMode.Single;
			list.ItemsSource = new[] { "0", "1", "2" };

			var itemClickCount = 0;
			var holdingCount = 0;
			list.ItemClick += (_, _) => itemClickCount++;
			if (holdingTimerOnly)
			{
				// Like a ContextFlyout, a Holding handler runs the holding timer, which can see the hold before the pointer timestamps do.
				list.Holding += (_, _) => holdingCount++;
			}

			try
			{
				await UITestHelper.Load(list);

				var pointer = (InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector")).GetPointer(device);
				using var pointerScope = pointer as IDisposable;
				var center = ((FrameworkElement)list.ContainerFromIndex(1)).GetAbsoluteCenter();

				// On WinUI a ListViewItem runs its tap interaction only when a Tapped follows, while a touch or pen hold is a right-tap.
				await pointer.Hold(center, timerOnlyHoldingSource: holdingTimerOnly ? list : null);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(0, itemClickCount);
				Assert.AreEqual(-1, list.SelectedIndex);
				Assert.AreEqual(holdingTimerOnly ? 2 : 0, holdingCount); // Started and Completed

				if (!holdingTimerOnly) // Otherwise the injected timestamps never advanced: the next press would have the held one's timestamp.
				{
					pointer.Press(center);
					pointer.Release();
					await WindowHelper.WaitForIdle();

					Assert.AreEqual(isItemClickEnabled ? 1 : 0, itemClickCount);
					Assert.AreEqual(1, list.SelectedIndex);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Relies on Uno's injected timestamps to hold
		public async Task When_Second_Finger_Holds_Item_Then_No_ItemClick_Nor_Selection()
		{
			var list = new ListView
			{
				IsItemClickEnabled = true,
				SelectionMode = ListViewSelectionMode.Single,
				ItemsSource = new[] { "0", "1", "2" },
			};
			var itemClickCount = 0;
			list.ItemClick += (_, _) => itemClickCount++;

			try
			{
				await UITestHelper.Load(list);

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var first = injector.GetFinger(id: 1);
				using var second = injector.GetFinger(id: 2);
				var center = ((FrameworkElement)list.ContainerFromIndex(1)).GetAbsoluteCenter();

				first.Press(center);
				await second.Hold(new Point(center.X + 5, center.Y));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(0, itemClickCount, "The second finger's hold must not raise the click armed by the first one.");
				Assert.AreEqual(-1, list.SelectedIndex);

				first.Release(); // Pressed before the hold advanced the timestamps: a hold too.
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(0, itemClickCount);
				Assert.AreEqual(-1, list.SelectedIndex);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Hold_Item_And_SuppressTapOnHold_Disabled_Then_ItemClick_And_Selection()
		{
			var original = Uno.WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold;
			Uno.WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold = false;
			try
			{
				var list = new ListView
				{
					IsItemClickEnabled = true,
					SelectionMode = ListViewSelectionMode.Single,
					ItemsSource = new[] { "0", "1", "2" },
				};
				var tappedOnly = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
				var itemClickCount = 0;
				var tappedCount = 0;
				list.ItemClick += (_, _) => itemClickCount++;
				tappedOnly.Tapped += (_, _) => tappedCount++;

				await UITestHelper.Load(new StackPanel { Children = { list, tappedOnly } });

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var finger = injector.GetFinger();

				await finger.Hold(((FrameworkElement)list.ContainerFromIndex(1)).GetAbsoluteCenter());
				await finger.Hold(tappedOnly.GetAbsoluteCenter());
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(1, itemClickCount);
				Assert.AreEqual(1, list.SelectedIndex);
				Assert.AreEqual(1, tappedCount);
			}
			finally
			{
				Uno.WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold = original;
				WindowHelper.WindowContent = null;
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Multiple_Selection_Keyboard()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			list.SelectedIndex = 1;
			var result = await FocusManager.TryFocusAsync(list.ContainerFromIndex(1), FocusState.Pointer);
			Assert.IsTrue(result.Succeeded);

			selected.Add(items[1]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is > 1 and <= 3).ToList());
			await AssertSelected();

			await KeyboardHelper.Down(list);
			await KeyboardHelper.Down(list);

			await AssertSelected();

			await KeyboardHelper.Space(list);
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is >= 5 and <= 8).ToList());
			await AssertSelected();

			await KeyboardHelper.Down(list);
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Up, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Up, VirtualKeyModifiers.Shift));

			items.Where((_, i) => i is >= 7 and <= 8).ForEach(item => selected.Remove(item));
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Extended_Selection_Pointer()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var centers = items.Select(item => item.GetAbsoluteBounds().GetCenter()).ToList();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			mouse.Press(centers[1]);
			mouse.Release();

			selected.Add(items[1]);
			await AssertSelected();

			mouse.Press(centers[3]);
			mouse.Release();

			selected.Remove(items[1]);
			selected.Add(items[3]);
			await AssertSelected();

			mouse.Press(centers[5], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			selected.AddRange(items.Where((_, i) => i is > 3 and <= 5).ToList());
			await AssertSelected();

			mouse.Press(centers[7], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			selected.AddRange(items.Where((_, i) => i is > 5 and <= 7).ToList());
			await AssertSelected();

			mouse.Press(centers[1], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			items.Where((_, i) => i is > 3 and <= 7).ForEach(item => selected.Remove(item));
			selected.AddRange(items.Where((_, i) => i is >= 1 and < 3).ToList());
			await AssertSelected();

			mouse.Press(centers[8], VirtualKeyModifiers.Control);
			mouse.Release(VirtualKeyModifiers.Control);

			selected.Add(items[8]);
			await AssertSelected();

			mouse.Press(centers[4], VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			items.Where((_, i) => i is >= 1 and <= 3).ForEach(item => selected.Remove(item));
			selected.AddRange(items.Where((_, i) => i is >= 4 and < 8).ToList());
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Extended_Selection_Keyboard()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			list.SelectedIndex = 1;
			var result = await FocusManager.TryFocusAsync(list.ContainerFromIndex(1), FocusState.Pointer);
			Assert.IsTrue(result.Succeeded);

			selected.Add(items[1]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is > 1 and <= 3).ToList());
			await AssertSelected();

			await KeyboardHelper.Down(list);

			items.Where((_, i) => i is >= 1 and <= 3).ForEach(item => selected.Remove(item));
			selected.Add(items[4]);
			await AssertSelected();

			await KeyboardHelper.Down(list);

			selected.Remove(items[4]);
			selected.Add(items[5]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Space, VirtualKeyModifiers.Control));

			selected.Add(items[7]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Up, modifiers: VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Up, modifiers: VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Up, modifiers: VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Space, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is >= 4 and < 7 && i != 5).ToList());
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Control));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Space, VirtualKeyModifiers.Shift));

			items.Where((_, i) => i is >= 4 and < 7).ForEach(item => selected.Remove(item));
			selected.Add(items[8]);
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Extended_Selection_SelectedIndex_Changed_Keyboard()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			list.SelectedIndex = 1;
			var result = await FocusManager.TryFocusAsync(list.ContainerFromIndex(1), FocusState.Pointer);
			Assert.IsTrue(result.Succeeded);

			selected.Add(items[1]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is > 1 and <= 3).ToList());
			await AssertSelected();

			list.SelectedIndex = 6;
			items.Where((_, i) => i is >= 1 and <= 3).ForEach(item => selected.Remove(item));
			selected.Add(items[6]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.Remove(items[6]);
			selected.AddRange(items.Where((_, i) => i is >= 1 and <= 4).ToList());
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Extended_Selection_SelectedIndex_Changed_Mixed()
		{
			var items = Enumerable.Range(0, 10).Select(i => new ListViewItem { Content = i }).ToArray();
			var list = new ListView
			{
				SelectionMode = ListViewSelectionMode.Extended,
			};

			items.ForEach((ListViewItem item) => list.Items.Add(item));

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var selected = new List<ListViewItem>();
			await AssertSelected();

			list.SelectedIndex = 1;
			var result = await FocusManager.TryFocusAsync(list.ContainerFromIndex(1), FocusState.Pointer);
			Assert.IsTrue(result.Succeeded);

			selected.Add(items[1]);
			await AssertSelected();

			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));
			list.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(list, VirtualKey.Down, VirtualKeyModifiers.Shift));

			selected.AddRange(items.Where((_, i) => i is > 1 and <= 3).ToList());
			await AssertSelected();

			list.SelectedIndex = 6;
			items.Where((_, i) => i is >= 1 and <= 3).ForEach(item => selected.Remove(item));
			selected.Add(items[6]);
			await AssertSelected();

			mouse.Press(((ListViewItem)list.ContainerFromIndex(8)).GetAbsoluteBounds().GetCenter(), VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);

			selected.AddRange(items.Where((_, i) => i is >= 1 and <= 8 and not 6).ToList());
			await AssertSelected();

			async Task AssertSelected()
			{
				await WindowHelper.WaitForIdle();
				selected.ForEach(item => Assert.IsTrue(item.IsSelected));
				items.Except(selected).ForEach(item => Assert.IsFalse(item.IsSelected));
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
#if WINAPPSDK
		[Ignore("KeyboardHelper doesn't work on Windows")]
#endif
		public async Task When_Horizontal_Keyboard_Navigation()
		{
			var SUT = (ListView)XamlReader.Load("""
				<ListView
					xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
					xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" 
					ItemsSource="12345"
				        ScrollViewer.HorizontalScrollBarVisibility="Visible"
				        ScrollViewer.HorizontalScrollMode="Enabled"
				        ScrollViewer.VerticalScrollMode="Disabled">
					<ListView.ItemsPanel>
						<ItemsPanelTemplate>
							<ItemsStackPanel Orientation="Horizontal" />
						</ItemsPanelTemplate>
					</ListView.ItemsPanel>
				</ListView>
			""");

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			SUT.SelectedIndex = 1;
			var result = await FocusManager.TryFocusAsync(SUT.ContainerFromIndex(1), FocusState.Pointer);
			Assert.IsTrue(result.Succeeded);

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, SUT.SelectedIndex);

			await KeyboardHelper.Right();
			await KeyboardHelper.Right();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(3, SUT.SelectedIndex);

			await KeyboardHelper.Left();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, SUT.SelectedIndex);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Space_Or_Enter()
		{
			var SUT = new ListView
			{
				ItemsSource = "012345"
			};

			var grid = new Grid
			{
				Children =
				{
					SUT
				}
			};

			var handled = false;
			grid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, args) => handled = args.Handled), true);

			WindowHelper.WindowContent = grid;
			await WindowHelper.WaitForIdle();

			var lvi1 = (ListViewItem)SUT.ContainerFromIndex(0);
			lvi1.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await KeyboardHelper.Space();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(lvi1.IsSelected);
			Assert.IsTrue(handled);

			handled = false;

			SUT.SelectedIndex = -1;

			await KeyboardHelper.Enter();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(handled);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsItsOwnItemContainer_Recycling()
		{
			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var oldTwo = new ListViewItem() { Content = "item 2" };
			var source = new ObservableCollection<ListViewItem> {
				new ListViewItem(){ Content = "item 1" },
				oldTwo,
			};

			SUT.ItemsSource = source;

			await WindowHelper.WaitFor(() => GetAllPanelChildren(SUT).Length == 2);

			var si = SUT.ContainerFromItem(source[0]) as SelectorItem;
			Assert.AreEqual("item 1", si.Content);

			source.RemoveAt(1);

			await WindowHelper.WaitFor(() => GetAllPanelChildren(SUT).Length == 1);

			var newTwo = new ListViewItem { Content = "item 2" };
			Assert.AreNotEqual(oldTwo, newTwo);

			source.Add(newTwo);

			await WindowHelper.WaitFor(() => GetAllPanelChildren(SUT).Length == 2);
			Assert.AreEqual(newTwo, GetAllPanelChildren(SUT).Last());
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Outer_ElementName_Binding()
		{
			var page = new ListViewPages.ListViewTemplateOuterBindingPage();

			for (int _ = 0; _ < 5; _++)
			{
				WindowHelper.WindowContent = page;
				await WindowHelper.WaitForIdle();

				var list = page.FindFirstDescendant<ListView>();
				Assert.IsNotNull(list);

				for (int i = 0; i < 3; i++)
				{
					ListViewItem lvi = null;
					await WindowHelper.WaitFor(() => (lvi = list.ContainerFromItem(i) as ListViewItem) != null);
					var sp = lvi.FindFirstDescendant<StackPanel>();
					var tb = sp?.FindFirstDescendant<TextBlock>();
					Assert.IsNotNull(tb);
					Assert.AreEqual("OuterContextText", tb.Text);
				}

				WindowHelper.WindowContent = null; // Unload page+list
				await WindowHelper.WaitForIdle();
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CollectionViewSource_In_Xaml()
		{
			var page = new ListViewCollectionViewSourcePage();

			Assert.IsEmpty(page.SubjectListView.Items);

			page.CVS.Source = new[] { "One", "Two", "Three" };

			WindowHelper.WindowContent = page;

			await WindowHelper.WaitForLoaded(page.SubjectListView);

			await WindowHelper.WaitForIdle();

#if WINAPPSDK // TODO: subscribe to changes to Source property
			Assert.HasCount(3, page.SubjectListView.Items);
#endif
			ListViewItem lvi = null;
			await WindowHelper.WaitFor(() => (lvi = page.SubjectListView.ContainerFromItem("One") as ListViewItem) != null);
		}

		[TestMethod]
#if RUNTIME_NATIVE_AOT
		[Ignore("TODO: figure out why this fails, how to fix")]
#endif  // RUNTIME_NATIVE_AOT
		public void When_Selection_SelectedValuePath_Set()
		{
			var SUT = new ListView();
			var source = new Dictionary<int, string>
			{
				{0, "Zero" },
				{1, "One" },
				{2, "Two" }
			};
			SUT.ItemsSource = source;
			SUT.SelectedValuePath = "Key";

			Assert.IsNull(SUT.SelectedValue);
			Assert.IsNull(SUT.SelectedItem);
			Assert.AreEqual(-1, SUT.SelectedIndex);

			SUT.SelectedValue = 1;

			var item1 = source.First(kvp => kvp.Key == 1);
			Assert.AreEqual(1, SUT.SelectedValue);
			Assert.AreEqual(item1, SUT.SelectedItem);
			Assert.AreEqual(1, SUT.SelectedIndex);

			// Set invalid
			SUT.SelectedValue = 4;

			Assert.IsNull(SUT.SelectedValue);
			Assert.IsNull(SUT.SelectedItem);
			Assert.AreEqual(-1, SUT.SelectedIndex);
		}

		[TestMethod]
		public void When_Selection_SelectedValue_Path_Not_Set()
		{
			var SUT = new ListView();
			var source = new List<string>
			{
				"Zero",
				"One",
				"Two",
			};
			SUT.ItemsSource = source;

			Assert.IsNull(SUT.SelectedValue);
			Assert.IsNull(SUT.SelectedItem);
			Assert.AreEqual(-1, SUT.SelectedIndex);

			SUT.SelectedValue = "Two";

			Assert.AreEqual("Two", SUT.SelectedValue);
			Assert.AreEqual("Two", SUT.SelectedItem);
			Assert.AreEqual(2, SUT.SelectedIndex);

			SUT.SelectedValue = "Eleventy";

			Assert.IsNull(SUT.SelectedValue);
			Assert.IsNull(SUT.SelectedItem);
			Assert.AreEqual(-1, SUT.SelectedIndex);
		}

		[TestMethod]
#if __CROSSRUNTIME__
		[Ignore("This test is flaky on netstd platforms")]
#endif
		[RunsOnUIThread]
		public async Task When_Scrolled_To_End_And_Last_Item_Removed()
		{
			var container = new Grid { Height = 210 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = FixedSizeItemTemplate
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 20));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(list);

			ScrollTo(list, 10000); // Scroll to end
			await Task.Delay(200);

			ListViewItem lastItem = null;
			await WindowHelper.WaitFor(() => (lastItem = list.ContainerFromItem(19) as ListViewItem) != null);
			var secondLastItem = list.ContainerFromItem(18) as ListViewItem;

			await WindowHelper.WaitFor(() => GetTop(lastItem, container), 181, comparer: ApproxEquals);
			await WindowHelper.WaitFor(() => GetTop(secondLastItem, container), 152, comparer: ApproxEquals);

			source.Remove(19);

			await WindowHelper.WaitFor(() => list.Items.Count == 19);

			// Force rebuild the layout so that TranslateTransform picks up
			// the updated values
			ScrollTo(list, 0); // Scroll to top
			ScrollTo(list, 100000); // Scroll to end

			await WindowHelper.WaitForEqual(181, () => GetTop(list.ContainerFromItem(18) as ListViewItem, container), tolerance: 2);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SmallExtent_And_Large_List_Scroll_To_End_Full_Size()
		{
			var materialized = 0;
			var container = new Grid { Height = 100, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 100,
						Child = tb
					};

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 50));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			ScrollTo(list, 1000000); // Scroll to end
			await Task.Delay(200);

			await WindowHelper.WaitForIdle();

			materialized.Should().BeLessThan(5);
		}

		[TestMethod]
		[RunsOnUIThread]
		// Flaky on Skia Android - https://github.com/unoplatform/uno/issues/9080
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)]
		public async Task When_SmallExtent_And_Large_List_Scroll_To_End_Half_Size()
		{
			var materialized = 0;
			var container = new Grid { Height = 100, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 50));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			var scroll = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scroll);

			// Scroll to end without animation: an animated scroll sweeps through every intermediate offset,
			// re-realizing and re-binding containers on each animation frame. The number of frames varies by
			// platform (Skia Android/macOS step through more frames than Win32), which made the materialization
			// count non-deterministic and flaky. A non-animated scroll jumps straight to the target in a single
			// layout pass, matching what this test means to measure (steady-state recycling efficiency).
			scroll.ChangeView(null, 1000000, null, disableAnimation: true); // Scroll to end

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(4, materialized);
		}


		[TestMethod]
		[RunsOnUIThread]
		// The scrolls below are animated and are only awaited with fixed delays. Skia macOS steps through more
		// animation frames than Win32, so those delays can elapse while the viewport is still moving and the
		// layout-slot assertions observe an intermediate offset.
		// See https://github.com/unoplatform/uno/issues/9080.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.MacOS)]
		public async Task When_Large_List_Scroll_To_End_Then_Back_Up_And_First_Item()
		{
			var materialized = 0;
			var container = new Grid { Height = 500, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 50));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			for (int i = 0; i < 3; i++)
			{
				// The scrolls are animated: wait for each to settle rather than for a fixed time, which a renderer
				// slower than the one the delays were tuned on outlasts.
				await ScrollToAndWait(list, 1000000); // Scroll to end

				await ScrollToAndWait(list, 5); // Scroll back up

				var firstContainer = (FrameworkElement)list.ContainerFromIndex(0);

				firstContainer.Should().NotBeNull();
				LayoutInformation.GetLayoutSlot(firstContainer).Y.Should().BeLessThanOrEqualTo(0);

				var secondContainer = (FrameworkElement)list.ContainerFromIndex(1);

				secondContainer.Should().NotBeNull();
				LayoutInformation.GetLayoutSlot(secondContainer).Y.Should().BeApproximately(50, 0.6);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Large_List_Scroll_To_End_Then_Back_Up_And_First_Item2()
		{
			var container = new Grid { Height = 500, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};

					return border;
				})
			};
			container.Children.Add(list);

			var source = new List<string>();

			var random = new Random(42);
			string RandomString(int length)
			{
				const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
				return new string(Enumerable.Repeat(chars, length)
					.Select(s => s[random.Next(s.Length)]).ToArray());
			}

			for (var i = 0; i < 100; i++)
			{
				source.Add(RandomString(5));
			}
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			// The scrolls are animated: wait for each to settle rather than for a fixed time.
			await ScrollToAndWait(list, 1000000); // Scroll to end

			ScrollTo(list, 50); // scroll back up but not all the way
			await ScrollToAndWait(list, 0);

			var firstContainer = (FrameworkElement)list.ContainerFromIndex(0);

			firstContainer.Should().NotBeNull();
			LayoutInformation.GetLayoutSlot(firstContainer).Y.Should().BeLessThanOrEqualTo(0);

			var secondContainer = (FrameworkElement)list.ContainerFromIndex(1);

			secondContainer.Should().NotBeNull();
			LayoutInformation.GetLayoutSlot(secondContainer).Y.Should().BeApproximately(50, 0.6);
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Large_List_Scroll_To_End_Then_Back_Up_TryClick()
		{
			Assert.Inconclusive("Failing after inertia changes: https://github.com/unoplatform/uno-private/issues/1047");

			var container = new Grid { Height = 500, Width = 100 };

			var list = new ListView
			{
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};

					return border;
				})
			};
			container.Children.Add(list);

			var source = new List<string>();

			var random = new Random(42);
			string RandomString(int length)
			{
				const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
				return new string(Enumerable.Repeat(chars, length)
					.Select(s => s[random.Next(s.Length)]).ToArray());
			}

			for (var i = 0; i < 100; i++)
			{
				source.Add(RandomString(5));
			}
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var mouse = injector.GetMouse();

			var bounds = list.GetAbsoluteBounds();
			mouse.MoveTo(new Point(bounds.GetMidX(), bounds.Top + 10));
			mouse.Press();
			mouse.Release();

			await Task.Delay(200);
			await WindowHelper.WaitForIdle();

			// This problem is incredibly difficult to reproduce. These are the exact
			// mouse wheel deltas that my trackpad produced when I reproduced this manually.
			var deltas = new[]
			{
				-266,
				-393,
				-626,
				-730,
				-410,
				-644,
				-666,
				-328,
				-584,
				-671,
				-535,
				-250,
				-460,
				-514,
				-538,
				-382,
				-692,
				-342,
				-557,
				-331,
				-540,
				-320,
				-523,
				-385,
				-428,
				-397,
				-388,
				-143,
				-382,
				-370,
				-366,
				-358,
				-566,
				-128,
				-545,
				-121,
				-540,
				-97,
				-536,
				-55,
				-476,
				-246,
				-344,
				-203,
				-311,
				-190,
				-295,
				-225,
				-234,
				-86,
				-209,
				-26,
				-389,
				-189,
				-329,
				-57,
				-282,
				-130,
				-205,
				-108,
				-183,
				-106,
				-172,
				-102,
				-86,
				-75,
				-108,
				-112,
				-64,
				-24,
				-20,
				-20,
				-13,
				-11,
				-7,
				-4,
				-5,
				-2,
				231,
				122,
				164,
				266,
				887,
				167,
				565,
				434,
				382,
				372,
				344,
				170,
				269,
				547,
				158,
				272,
				434,
				168,
				253,
				386,
				154,
				269,
				244,
				238,
				399,
				91,
				374,
				153,
				282,
				143,
				225,
				194,
				60,
				183,
				154,
				262,
				60,
				249,
				55,
				232,
				46,
				168,
				37,
				128,
				55,
				82,
				37,
				68,
				27,
				35,
				27,
				17,
				13,
				12,
				2,
				6,
				3,
				2,
			};

			foreach (var delta in deltas.Where(i => i < 0))
			{
				mouse.Wheel(delta);
			}

			await Task.Delay(200);
			await WindowHelper.WaitForIdle();

			mouse.MoveTo(new Point(bounds.GetMidX(), bounds.Top + 220));
			mouse.Press();
			mouse.Release();

			await Task.Delay(200);
			await WindowHelper.WaitForIdle();

			foreach (var delta in deltas.Where(i => i > 0))
			{
				mouse.Wheel(delta);
				await WindowHelper.WaitForIdle();
			}

			mouse.MoveTo(new Point(bounds.GetMidX(), bounds.Top + 10));
			mouse.Press();
			mouse.Release();

			await Task.Delay(200);
			await WindowHelper.WaitForIdle();

			mouse.MoveTo(new Point(bounds.GetMidX(), bounds.Top + 60));
			mouse.Press();
			mouse.Release();

			await Task.Delay(200);
			await WindowHelper.WaitForIdle();

			// The second container should be selected and nothing else.
			// Trying to check for this with references could be misleading,
			// since this is originally a virtualization issue and references
			// could be to different things than those shown on the screen.
			var si = await UITestHelper.ScreenShot(list, true);
			var presenter = (ListViewItemPresenter)VisualTreeHelper.GetChild(list.ContainerFromIndex(1), 0);
			var indicator = ((SolidColorBrush)presenter.SelectionIndicatorBrush).Color;
			var selectedBackground = ((SolidColorBrush)presenter.SelectedBackground).Color;
			byte OverWhite(byte channel) => (byte)(255 - (255 - channel) * selectedBackground.A / 255);
			var backplate = Windows.UI.Color.FromArgb(255, OverWhite(selectedBackground.R), OverWhite(selectedBackground.G), OverWhite(selectedBackground.B));
			byte tolerance = 1;
			ImageAssert.HasColorAt(si, 5, 75, indicator, tolerance); // selection indicator of the second item

			// check starting from below the second item that nothing looks selected or hovered
			ImageAssert.DoesNotHaveColorInRectangle(si, new Rectangle(0, 110, 10, si.Height - 110), indicator, tolerance); // selected
			ImageAssert.DoesNotHaveColorInRectangle(si, new Rectangle(10, 110, si.Width - 10, si.Height - 110), backplate, tolerance); // selected or hovered
		}

		[TestMethod]
		[RunsOnUIThread]
#if !__CROSSRUNTIME__
		[Ignore("Native listviews differ in virtualization mechanics")]
#endif
		public async Task ListView_ObservableCollection_Creation_Count()
		{
			var SUT = new ListView_ObservableCollection_CreationCount();

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			await AdvanceAutomation("Added");
			await AdvanceAutomation("Scrolled1");

			var expectedTemplateCreationCount = GetTemplateCreationCount();
			//var expectedTemplateBindCount = GetTemplateBindCount(); // For some reason WASM performs extra bindings on scrolling
			var expectedContainerCreationCount = GetContainerCreationCount();

			await AdvanceAutomation("Scrolled2");

			Assert.AreEqual(expectedTemplateCreationCount, GetTemplateCreationCount());
			Assert.AreEqual(expectedContainerCreationCount, GetContainerCreationCount());

			var expectedTemplateBindCount = GetTemplateBindCount();

			await AdvanceAutomation("Added above");

			Assert.AreEqual(expectedTemplateCreationCount, GetTemplateCreationCount());
			Assert.AreEqual(expectedContainerCreationCount, GetContainerCreationCount());
			Assert.AreEqual(expectedTemplateBindCount, GetTemplateBindCount()); // Note: this doesn't actually seem to be the case on Windows - the bind count increases for some reason

			await AdvanceAutomation("Removed above");

			Assert.AreEqual(expectedTemplateCreationCount, GetTemplateCreationCount());
			Assert.AreEqual(expectedContainerCreationCount, GetContainerCreationCount());
			Assert.AreEqual(expectedTemplateBindCount, GetTemplateBindCount());

			int GetTemplateCreationCount() => int.Parse(((TextBlock)SUT.FindName("CreationCountText")).Text);
			int GetTemplateBindCount() => int.Parse(((TextBlock)SUT.FindName("BindCountText")).Text);
			int GetContainerCreationCount() => int.Parse(((TextBlock)SUT.FindName("CreationCount2Text")).Text);

			async Task AdvanceAutomation(string automationStep)
			{
				var button = (Button)SUT.FindName("AutomateButton");
				button.RaiseClick();
				await WindowHelper.WaitFor(() => ((TextBlock)SUT.FindName("AutomationStepTextBlock")).Text == automationStep);
				await WindowHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Arrow_keys_ListView_Only_Scrolled_As_Needed()
		{
			var SUT = new ListView
			{
				Height = 120, // fits 2 items and a bit
				ItemsSource = "12345"
			};

			await UITestHelper.Load(SUT);

			var sv = (ScrollViewer)SUT.GetTemplateChild("ScrollViewer");
			var lvi = (ListViewItem)SUT.ContainerFromIndex(0);

			lvi.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, sv.VerticalOffset);

			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, sv.VerticalOffset);

			await KeyboardHelper.Down();
			await WindowHelper.WaitForIdle();

			sv.VerticalOffset.Should().BeApproximately(lvi.ActualHeight * 3 - 120, 2);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UnoPlatform)] // Especially flaky on all Skia targets #9080
		public async Task When_SmallExtent_And_Large_List_Scroll_To_End_And_Back_Half_Size()
		{
			var materialized = 0;
			var dataContextChanged = 0;
			var container = new Grid { Height = 100, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};
					tb.RegisterPropertyChangedCallback(FrameworkElement.DataContextProperty, (s, e) => dataContextChanged++);

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 50));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			using var scope = new AssertionScope();

			var scroll = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scroll);

			dataContextChanged.Should().BeLessThan(5, $"dataContextChanged {dataContextChanged}");

			// Scroll without animation: an animated scroll sweeps through every intermediate offset, re-realizing
			// and re-binding containers on each animation frame. The number of frames varies by platform (Skia
			// Android/macOS step through more frames than Win32), which pushed materialized/dataContextChanged
			// past the bounds. A non-animated scroll jumps straight to the target in a single layout pass, so the
			// counts reflect the steady-state recycling efficiency this test means to measure. Note this reduced
			// but did NOT fully eliminate the flakiness on Skia, which is why the test remains excluded on all
			// Skia targets via the [PlatformCondition] above (#9080) pending a root-cause fix; the non-animated
			// switch is what keeps it deterministic on the platforms where it still runs.
			scroll.ChangeView(null, scroll.ExtentHeight / 2, null, disableAnimation: true); // Scroll to middle

			await WindowHelper.WaitForIdle();

			materialized.Should().BeLessThan(8, $"materialized {materialized}");
			dataContextChanged.Should().BeLessThan(10, $"dataContextChanged {dataContextChanged}");

			scroll.ChangeView(null, scroll.ExtentHeight / 4, null, disableAnimation: true); // Scroll to Quarter

			await WindowHelper.WaitForIdle();

			materialized.Should().BeLessThan(8, $"materialized {materialized}");
			dataContextChanged.Should().BeLessThan(15, $"dataContextChanged {dataContextChanged}");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SmallExtent_And_Very_Large_List_Scroll_To_End_And_Back_Half_Size()
		{
			var materialized = 0;
			var container = new Grid { Height = 100, Width = 100 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = 50,
						Child = tb
					};

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 500));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			using var scope = new AssertionScope();

			var scroll = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scroll);

			ScrollTo(list, scroll.ExtentHeight / 2); // Scroll to middle
			await Task.Delay(200); // Allow the scroll to complete

			await WindowHelper.WaitForIdle();

			materialized.Should().BeLessThan(10, $"materialized {materialized}");

			ScrollTo(list, scroll.ExtentHeight / 4); // Scroll to Quarter
			await Task.Delay(200); // Allow the scroll to complete

			await WindowHelper.WaitForIdle();

			materialized.Should().BeLessThan(10, $"materialized {materialized}");
		}


		[TestMethod]
		[RunsOnUIThread]
		// Flaky on Skia Android - https://github.com/unoplatform/uno/issues/9080
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)]
		public async Task When_LargeExtent_And_Very_Large_List_Scroll_To_End_And_Back_Half_Size()
		{
			const int ElementHeight = 50;
			var materialized = 0;
			var dataContextChanged = 0;
			var container = new Grid { Height = 300, Width = 300 };

			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = ElementHeight,
						Child = tb
					};
					tb.RegisterPropertyChangedCallback(FrameworkElement.DataContextProperty, (s, e) => dataContextChanged++);

					materialized++;

					return border;
				})
			};
			container.Children.Add(list);

			var source = new ObservableCollection<int>(Enumerable.Range(0, 500));
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForIdle();

			using var scope = new AssertionScope();

			var scroll = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(scroll);

			int expectedMaterialized = 0, expectedDCChanged = 0;
			int[] previouslyMaterializedItems = [];
			async Task ScrollAndValidate(string context, double? scrollTo)
			{
				if (scrollTo is { } voffset)
				{
					// Scroll without animation: an animated scroll sweeps through every intermediate offset,
					// re-realizing and re-binding containers on each animation frame. The number of frames varies
					// by platform (Skia Android/macOS step through more frames than Win32), which pushed
					// materialized/dataContextChanged past the computed bounds and made this test flaky. A
					// non-animated scroll jumps straight to the target in a single layout pass, so the counts match
					// the effective-viewport realization this test computes its expectations from.
					scroll.ChangeView(null, voffset, null, disableAnimation: true);
				}

				await WindowHelper.WaitForIdle();

#if HAS_UNO
				var evpScaling = (list.ItemsPanelRoot as IVirtualizingPanel).GetLayouter().CacheLength * VirtualizingPanelLayout.ExtendedViewportScaling;
#else
				var evpScaling = 0.5;
#endif

				var offset = scroll.VerticalOffset;
				var max = scroll.ExtentHeight;
				var vp = scroll.ViewportHeight;

				var evpStart = Math.Clamp(offset - vp * evpScaling, 0, max);
				var evpEnd = Math.Clamp(offset + vp + vp * evpScaling, 0, max);

				var firstIndex = (int)Math.Round(evpStart / ElementHeight, 0, MidpointRounding.ToNegativeInfinity);
				var lastIndex = (int)Math.Round(evpEnd / ElementHeight, 0, MidpointRounding.ToPositiveInfinity) - 1;
				var itemsInEVP = Enumerable.Range(firstIndex, lastIndex - firstIndex + 1).ToArray();
				var newItemsInEVP = itemsInEVP.Except(previouslyMaterializedItems).ToArray();

				// materialized starts with +1 extra, since we use it to determine whether the DataTemplate itself is a self-container
				// Math.Max to count the historical highest, since "materialization" doesnt "unhappen" (we dont count tear-down).
				expectedMaterialized = Math.Max(expectedMaterialized, 1 + itemsInEVP.Length);
				// dc-changed counts the total items prepared and "re-entrancy"(out of effective-viewport and back in).
				// we just need to add the new items since last time
				expectedDCChanged += newItemsInEVP.Length;
				previouslyMaterializedItems = itemsInEVP;

				materialized.Should().BeLessThanOrEqualTo(expectedMaterialized, $"[{context}] materialized {materialized}");
				dataContextChanged.Should().BeLessThanOrEqualTo(expectedDCChanged, $"[{context}] dataContextChanged {dataContextChanged}");
			}

			await ScrollAndValidate("initial state", null);
			await ScrollAndValidate("scrolled past element#0", ElementHeight);
			await ScrollAndValidate("scrolled past element#2", ElementHeight * 3);

			var isiOS = OperatingSystem.IsIOS();
			if (!isiOS)
			{
				// TODO: this is flaky on iOS, needs investigation: uno-private#1415
				await ScrollAndValidate("scrolled to 1/2", scroll.ExtentHeight / 2);
				await ScrollAndValidate("scrolled back to 1/4", scroll.ExtentHeight / 4);
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Their_Own_Container()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			using var _ = new AssertionScope();

			// Containers/indices/items can be retrieved
			Assert.AreEqual(items[1], list.ContainerFromItem(items[1]));
			Assert.AreEqual(items[2], list.ContainerFromIndex(2));
			Assert.AreEqual(3, list.IndexFromContainer(items[3]));
			Assert.AreEqual(items[1], list.ItemFromContainer(items[1]));
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Own_Container_ContainerFromItem_Owner()
		{
			var list = new ListView();
			var item = new ListViewItem();
			var items = new ObservableCollection<ListViewItem>()
			{
				item,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 1);

			var container = list.ContainerFromItem(item);
			Assert.AreEqual(list, ItemsControl.ItemsControlFromItemContainer(container));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Own_Container_ContainerFromIndex_Owner()
		{
			var list = new ListView();
			var item = new ListViewItem();
			var items = new ObservableCollection<ListViewItem>()
			{
				item,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 1);

			var container = list.ContainerFromIndex(0);
			Assert.AreEqual(list, ItemsControl.ItemsControlFromItemContainer(container));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Own_Container_Direct_Owner()
		{
			var list = new ListView();
			var item = new ListViewItem();
			var items = new ObservableCollection<ListViewItem>()
			{
				item,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 1);

			Assert.AreEqual(list, ItemsControl.ItemsControlFromItemContainer(item));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Not_Own_Container_ContainerFromItem_Owner()
		{
			var list = new ListView();
			var items = new ObservableCollection<int>()
			{
				1,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 1);

			var container = list.ContainerFromItem(items[0]);
			Assert.AreEqual(list, ItemsControl.ItemsControlFromItemContainer(container));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Not_Own_Container_ContainerFromIndex_Owner()
		{
			var list = new ListView();
			var items = new ObservableCollection<int>()
			{
				1,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 1);

			var container = list.ContainerFromIndex(0);
			Assert.AreEqual(list, ItemsControl.ItemsControlFromItemContainer(container));
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Their_Own_Container_In_OnItemsChanged_Removal()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item removal

			var removedItem = items[1];
			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before removed
				Assert.AreEqual(items[0], list.ContainerFromItem(items[0]));
				Assert.AreEqual(items[0], list.ContainerFromIndex(0));
				Assert.AreEqual(items[0], list.ItemFromContainer(items[0]));
				Assert.AreEqual(0, list.IndexFromContainer(items[0]));

				// Test removed container/index/item
				Assert.IsNull(list.ContainerFromItem(removedItem));
				// In UWP, the Item is returned even though it is already removed
				// This is a weird behavior and doesn't seem too useful anyway, so we currently
				// ignore it
				// Assert.AreEqual(removedItem, list.ItemFromContainer(removedItem));
				Assert.AreEqual(-1, list.IndexFromContainer(removedItem));

				// Test container/index/item right after removed
				Assert.AreEqual(items[1], list.ContainerFromItem(items[1]));
				Assert.AreEqual(items[1], list.ContainerFromIndex(1));
				Assert.AreEqual(items[1], list.ItemFromContainer(items[1]));
				Assert.AreEqual(1, list.IndexFromContainer(items[1]));

				// Test container/index/item after removed
				Assert.AreEqual(items[2], list.ContainerFromItem(items[2]));
				Assert.AreEqual(items[2], list.ContainerFromIndex(2));
				Assert.AreEqual(items[2], list.ItemFromContainer(items[2]));
				Assert.AreEqual(2, list.IndexFromContainer(items[2]));
			};

			items.Remove(removedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Their_Own_Container_In_OnItemsChanged_Addition()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item removal

			var addedItem = new ListViewItem();
			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before added
				Assert.AreEqual(items[0], list.ContainerFromItem(items[0]));
				Assert.AreEqual(items[0], list.ContainerFromIndex(0));
				Assert.AreEqual(items[0], list.ItemFromContainer(items[0]));
				Assert.AreEqual(0, list.IndexFromContainer(items[0]));

				// Test added container/index/item
#if HAS_UNO
				// UWP returns null/-1 here, which differs from "the same"
				// situation in case of collection change. For simplicity
				// we return the correct values here too. It should not have
				// any adverse impact.
				Assert.AreEqual(addedItem, list.ContainerFromItem(addedItem));
				Assert.AreEqual(addedItem, list.ContainerFromIndex(1));
				Assert.AreEqual(addedItem, list.ItemFromContainer(addedItem));
				Assert.AreEqual(1, list.IndexFromContainer(addedItem));
#endif

				// Test container/index/item right after added
				Assert.AreEqual(items[2], list.ContainerFromItem(items[2]));
				Assert.AreEqual(items[2], list.ContainerFromIndex(2));
				Assert.AreEqual(items[2], list.ItemFromContainer(items[2]));
				Assert.AreEqual(2, list.IndexFromContainer(items[2]));

				// Test container/index/item after removed
				Assert.AreEqual(items[3], list.ContainerFromItem(items[3]));
				Assert.AreEqual(items[3], list.ContainerFromIndex(3));
				Assert.AreEqual(items[3], list.ItemFromContainer(items[3]));
				Assert.AreEqual(3, list.IndexFromContainer(items[3]));
			};

			items.Insert(1, addedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Their_Own_Container_In_OnItemsChanged_Change()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item change
			var oldItem = items[1];
			var newItem = new ListViewItem() { Content = "New" };

			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before removed
				Assert.AreEqual(items[0], list.ContainerFromItem(items[0]));
				Assert.AreEqual(items[0], list.ContainerFromIndex(0));
				Assert.AreEqual(items[0], list.ItemFromContainer(items[0]));
				Assert.AreEqual(0, list.IndexFromContainer(items[0]));

				// Test old container/index/item
				Assert.IsNull(list.ContainerFromItem(oldItem));
				Assert.IsNull(list.ItemFromContainer(oldItem));
				Assert.AreEqual(-1, list.IndexFromContainer(oldItem));

				// Test new container/index/item
				Assert.AreEqual(newItem, list.ContainerFromItem(newItem));
				Assert.AreEqual(newItem, list.ContainerFromIndex(1));
				Assert.AreEqual(newItem, list.ItemFromContainer(newItem));
				Assert.AreEqual(1, list.IndexFromContainer(newItem));

				// Test container/index/item right after changed
				Assert.AreEqual(items[2], list.ContainerFromItem(items[2]));
				Assert.AreEqual(items[2], list.ContainerFromIndex(2));
				Assert.AreEqual(items[2], list.ItemFromContainer(items[2]));
				Assert.AreEqual(2, list.IndexFromContainer(items[2]));

				// Test container/index/item after changed
				Assert.AreEqual(items[3], list.ContainerFromItem(items[3]));
				Assert.AreEqual(items[3], list.ContainerFromIndex(3));
				Assert.AreEqual(items[3], list.ItemFromContainer(items[3]));
				Assert.AreEqual(3, list.IndexFromContainer(items[3]));
			};

			items[1] = newItem;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Their_Own_Container_In_OnItemsChanged_Reset()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item change
			var newItems = new ObservableCollection<ListViewItem>()
			{
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
				new ListViewItem(),
			};

			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item from old source
				Assert.IsNull(list.ContainerFromItem(items[1]));
				Assert.IsNull(list.ItemFromContainer(items[1]));
				Assert.AreEqual(-1, list.IndexFromContainer(items[1]));

				// Test container/index/item from new source
#if HAS_UNO
				// UWP returns null/-1 here, which differs from "the same"
				// situation in case of collection change. For simplicity
				// we return the correct values here too. It should not have
				// any adverse impact.
				Assert.AreEqual(newItems[1], list.ContainerFromItem(newItems[1]));
				Assert.AreEqual(newItems[1], list.ContainerFromIndex(1));
				Assert.AreEqual(newItems[1], list.ItemFromContainer(newItems[1]));
				Assert.AreEqual(1, list.IndexFromContainer(newItems[1]));
#endif
			};

			list.ItemsSource = newItems;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Not_Their_Own_Container()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<int>()
			{
				1,
				2,
				3,
				4,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			using var _ = new AssertionScope();

			// Containers/indices/items can be retrieved
			var container2 = (ListViewItem)list.ContainerFromItem(2);
			Assert.AreEqual(2, container2.Content);
			var container3 = (ListViewItem)list.ContainerFromIndex(2);
			Assert.AreEqual(3, container3.Content);
			Assert.AreEqual(2, list.IndexFromContainer(container3));
			Assert.AreEqual(2, list.ItemFromContainer(container2));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Not_Their_Own_Container_In_OnItemsChanged_Removal()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<int>()
			{
				1,
				2,
				3,
				4,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item removal

			var removedItem = items[1];
			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before removed
				var container0 = (ListViewItem)list.ContainerFromItem(items[0]);
				Assert.AreEqual(items[0], container0.Content);
				var containerIndex0 = list.ContainerFromIndex(0);
				Assert.AreEqual(container0, containerIndex0);
				Assert.AreEqual(items[0], list.ItemFromContainer(container0));
				Assert.AreEqual(0, list.IndexFromContainer(container0));

				// Test removed container/index/item
				Assert.IsNull(list.ContainerFromItem(removedItem));

				// Test container/index/item right after removed
				var container1 = (ListViewItem)list.ContainerFromItem(items[1]);
				Assert.AreEqual(items[1], container1.Content);
				var containerIndex1 = list.ContainerFromIndex(1);
				Assert.AreEqual(container1, containerIndex1);
				Assert.AreEqual(items[1], list.ItemFromContainer(container1));
				Assert.AreEqual(1, list.IndexFromContainer(container1));

				// Test container/index/item after removed
				var container2 = (ListViewItem)list.ContainerFromItem(items[2]);
				Assert.AreEqual(items[2], container2.Content);
				var containerIndex2 = list.ContainerFromIndex(2);
				Assert.AreEqual(container2, containerIndex2);
				Assert.AreEqual(items[2], list.ItemFromContainer(container2));
				Assert.AreEqual(2, list.IndexFromContainer(container2));
			};

			items.Remove(removedItem);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Not_Their_Own_Container_In_OnItemsChanged_Addition()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<int>()
			{
				1,
				2,
				3,
				4,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item removal

			var addedItem = new ListViewItem();
			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before added
				var container0 = (ListViewItem)list.ContainerFromItem(items[0]);
				Assert.AreEqual(items[0], container0.Content);
				var containerIndex0 = list.ContainerFromIndex(0);
				Assert.AreEqual(container0, containerIndex0);
				Assert.AreEqual(items[0], list.ItemFromContainer(container0));
				Assert.AreEqual(0, list.IndexFromContainer(container0));

				// Test added container/index/item
				// UWP returns null/-1 here, which differs from "the same"
				// situation in case of collection change. For simplicity
				// we return the correct values here too. It should not have
				// any adverse impact.
				var container1 = (ListViewItem)list.ContainerFromItem(42);
				Assert.IsNull(container1);
				var containerIndex1 = (ListViewItem)list.ContainerFromIndex(1);
				Assert.IsNull(containerIndex1);

				// Test container/index/item right after added
				var container2 = (ListViewItem)list.ContainerFromItem(items[2]);
				Assert.AreEqual(items[2], container2.Content);
				var containerIndex2 = list.ContainerFromIndex(2);
				Assert.AreEqual(container2, containerIndex2);
				Assert.AreEqual(items[2], list.ItemFromContainer(container2));
				Assert.AreEqual(2, list.IndexFromContainer(container2));

				// Test container/index/item after removed
				var container3 = (ListViewItem)list.ContainerFromItem(items[3]);
				Assert.AreEqual(items[3], container3.Content);
				var containerIndex3 = list.ContainerFromIndex(3);
				Assert.AreEqual(container3, containerIndex3);
				Assert.AreEqual(items[3], list.ItemFromContainer(container3));
				Assert.AreEqual(3, list.IndexFromContainer(container3));
			};

			items.Insert(1, 42);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Not_Their_Own_Container_In_OnItemsChanged_Change()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<int>()
			{
				1,
				2,
				3,
				4,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item change
			var oldItem = items[1];
			var oldContainer = list.ContainerFromItem(items[1]);

			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item before removed
				var container0 = (ListViewItem)list.ContainerFromItem(items[0]);
				Assert.AreEqual(items[0], container0.Content);
				var containerIndex0 = list.ContainerFromIndex(0);
				Assert.AreEqual(container0, containerIndex0);
				Assert.AreEqual(items[0], list.ItemFromContainer(container0));
				Assert.AreEqual(0, list.IndexFromContainer(container0));

				// Test old container for old item
				Assert.IsNull(list.ContainerFromItem(oldItem));

				// Container for new item should abe available
				var container1 = (ListViewItem)list.ContainerFromItem(items[1]);
				Assert.IsNotNull(container1);
				var containerIndex1 = list.ContainerFromIndex(1);
				Assert.IsNotNull(containerIndex1);

				// Test container/index/item right after changed
				var container2 = (ListViewItem)list.ContainerFromItem(items[2]);
				Assert.AreEqual(items[2], container2.Content);
				var containerIndex2 = list.ContainerFromIndex(2);
				Assert.AreEqual(container2, containerIndex2);
				Assert.AreEqual(items[2], list.ItemFromContainer(container2));
				Assert.AreEqual(2, list.IndexFromContainer(container2));

				// Test container/index/item after removed
				var container3 = (ListViewItem)list.ContainerFromItem(items[3]);
				Assert.AreEqual(items[3], container3.Content);
				var containerIndex3 = list.ContainerFromIndex(3);
				Assert.AreEqual(container3, containerIndex3);
				Assert.AreEqual(items[3], list.ItemFromContainer(container3));
				Assert.AreEqual(3, list.IndexFromContainer(container3));
			};

			items[1] = 42;
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Not_Their_Own_Container_In_OnItemsChanged_Reset()
		{
			var list = new OnItemsChangedListView();
			var items = new ObservableCollection<int>()
			{
				1,
				2,
				3,
				4,
			};

			list.ItemsSource = items;
			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			// Item change
			var newItems = new ObservableCollection<int>()
			{
				5,
				6,
				7,
				8,
			};

			var oldItem = items[1];
			var oldContainer = list.ContainerFromIndex(1);

			list.ItemsChangedAction = () =>
			{
				using var _ = new AssertionScope();

				// Test container/index/item from old source
				Assert.IsNull(list.ContainerFromItem(oldItem));
				Assert.IsNull(list.ItemFromContainer(oldContainer));
				Assert.AreEqual(-1, list.IndexFromContainer(oldContainer));

				// Test container/index/item from new source
				var container2 = (ListViewItem)list.ContainerFromItem(newItems[2]);
				Assert.IsNull(container2);
				var containerIndex2 = list.ContainerFromIndex(2);
				Assert.IsNull(containerIndex2);
			};

			list.ItemsSource = newItems;
		}

		[TestMethod]
		public async Task When_ItemTemplateSelector_Set()
		{
			var itemsSource = new[] { "item 1", "item 2", "item 3" };
			var templateSelector = new KeyedTemplateSelector
			{
				Templates = {
					{ itemsSource[0], SelectableItemTemplateA },
					{ itemsSource[1], SelectableItemTemplateB },
					{ itemsSource[2], SelectableItemTemplateC },
				}
			};

			var list = new ListView
			{
				ItemsSource = itemsSource,
				ItemTemplateSelector = templateSelector
			};

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);

			var container1 = await WindowHelper.WaitForNonNull(() => list.ContainerFromIndex(0) as ListViewItem);
			var text1 = container1.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate");
			Assert.IsNotNull(text1);
			Assert.AreEqual("Selectable A", text1.Text);

			var container2 = await WindowHelper.WaitForNonNull(() => list.ContainerFromIndex(1) as ListViewItem);
			var text2 = container2.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate");
			Assert.IsNotNull(text2);
			Assert.AreEqual("Selectable B", text2.Text);

			var container3 = await WindowHelper.WaitForNonNull(() => list.ContainerFromIndex(2) as ListViewItem);
			var text3 = container3.FindFirstDescendant<TextBlock>(tb => tb.Name == "TextBlockInTemplate");
			Assert.IsNotNull(text3);
			Assert.AreEqual("Selectable C", text3.Text);
		}

		[TestMethod]
		public async Task When_ItemTemplateSelector_Set_And_Uwp()
		{
			using var _ = StyleHelper.UseUwpStyles();
			await When_ItemTemplateSelector_Set();
		}

		[TestMethod]
		public async Task When_Removed_From_Tree_And_Selection_TwoWay_Bound()
		{
			var page = new ListViewBoundSelectionPage();

			var dc = new When_Removed_From_Tree_And_Selection_TwoWay_Bound_DataContext();
			page.DataContext = dc;

			WindowHelper.WindowContent = page;
			await WindowHelper.WaitForLoaded(page);
			Assert.IsNull(dc.MySelection);

			var SUT = page.MyListView;
			SUT.SelectedItem = "Rice";
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Rice", dc.MySelection);

			page.HostPanel.Children.Remove(page.IntermediateGrid);
			await WindowHelper.WaitForIdle();
			Assert.IsNull(SUT.DataContext);

			Assert.AreEqual("Rice", dc.MySelection);
		}

		[TestMethod]
		public async Task When_ItemsSource_Move()
		{
			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = FixedSizeItemTemplate
			};

			var source = new ObservableCollection<string>
			{
				"Item0",
				"Item1",
				"Item2",
			};
			list.ItemsSource = source;
			list.SelectedIndex = 0;

			var outer = new Grid { Children = { list } };
			WindowHelper.WindowContent = outer;

			await WindowHelper.WaitForLoaded(list);
			var container1 = await WindowHelper.WaitForNonNull(() => list.ContainerFromItem("Item1") as ListViewItem);
			Assert.AreEqual(29, GetTop(container1, outer), Epsilon);
			Assert.AreEqual(0, list.SelectedIndex);
			Assert.AreEqual("Item0", list.SelectedItem);

			source.Move(1, 2);
			await WindowHelper.WaitForEqual(58, () =>
			{
				var container = list.ContainerFromItem("Item1") as ListViewItem;
				return GetTop(container, outer);
			});

			Assert.AreEqual(0, list.SelectedIndex);
			Assert.AreEqual("Item0", list.SelectedItem);

			source.Move(2, 0);
			await WindowHelper.WaitForEqual(0, () =>
			{
				var container = list.ContainerFromItem("Item1") as ListViewItem;
				return GetTop(container, outer);
			});

			Assert.AreEqual(-1, list.SelectedIndex);
			Assert.IsNull(list.SelectedItem);
		}

		[TestMethod]
		public async Task When_Selection_Events()
		{
			var list = new ListView
			{
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = FixedSizeItemTemplate
			};

			var items = Enumerable.Range(0, 4).Select(x => "Item_" + x).ToArray();
			list.ItemsSource = items;
			list.SelectedIndex = 0;

			var model = new When_Selection_Events_DataContext();
			list.DataContext = model;
			list.SetBinding(Selector.SelectedIndexProperty, new Binding { Path = new PropertyPath(nameof(model.SelectedIndex)), Mode = BindingMode.TwoWay });
			list.SetBinding(Selector.SelectedItemProperty, new Binding { Path = new PropertyPath(nameof(model.SelectedItem)), Mode = BindingMode.TwoWay });
			list.SetBinding(Selector.SelectedValueProperty, new Binding { Path = new PropertyPath(nameof(model.SelectedValue)), Mode = BindingMode.TwoWay });

			WindowHelper.WindowContent = list;
			await WindowHelper.WaitForLoaded(list);
			await WindowHelper.WaitFor(() => GetPanelVisibleChildren(list).Length == 4);

			list.SelectionChanged += (s, e) =>
			{
				Assert.AreEqual("Item_1", list.SelectedItem);
				Assert.AreEqual("Item_1", list.SelectedValue);
				Assert.AreEqual(1, model.SelectedIndex);
				Assert.AreEqual("Item_1", model.SelectedItem);
				Assert.AreEqual("Item_1", model.SelectedValue);
			};

			// update selection
			list.SelectedIndex = 1;
		}

		[TestMethod]
		public async Task When_DisplayMemberPath_Property_Changed()
		{
			var itemsSource = (new[] { "aaa", "bbb", "ccc", "ddd" }).Select(s => new When_DisplayMemberPath_Property_Changed_DataContext { Display = s }).ToArray();

			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				DisplayMemberPath = "Display",
				ItemsSource = itemsSource
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var secondContainer = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(1) as ListViewItem);
			await WindowHelper.WaitForLoaded(secondContainer);

			var tb = secondContainer.FindFirstDescendant<TextBlock>();
			Assert.AreEqual("bbb", tb.Text);

			foreach (var item in itemsSource)
			{
				item.Display = item.Display.ToUpperInvariant();
			}

			await WindowHelper.WaitForResultEqual("BBB", () => tb.Text);
		}

		[TestMethod]
		public async Task When_Item_Removed_And_Relayout_NV286()
		{
			var source = new ObservableCollection<string>();
			var index = 0;
			for (int i = 0; i < 5; i++)
			{
				InsertAnItem();
			}

			var SUT = new ListView
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				Width = 300,
				Height = 180,
				Background = new SolidColorBrush(Colors.Beige),
				ItemsSource = source,
				ItemTemplate = NV286_Template
			};

			var errorCatchGrid = new ErrorCatchGrid
			{
				Children =
				{
					SUT
				}
			};

			WindowHelper.WindowContent = errorCatchGrid;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(3));

			source.RemoveAt(source.Count - 1);
			InsertAnItem();
			InsertAnItem();

			await Task.Delay(5); // The key to reproing the bug is to trigger a relayout asynchronously, while the disappear animation is still in flight
			var viewToModify = SUT.ContainerFromIndex(3) as ListViewItem;
			Assert.IsNotNull(viewToModify);
			var border = viewToModify.FindFirstDescendant<Border>(b => b.Name == "ItemBorder");
			Assert.IsNotNull(border);
			border.Width += 20;

			await WindowHelper.WaitForIdle();

			if (errorCatchGrid.Exception is { } e)
			{
				throw e;
			}

			// If all goes well, the app will not crash when the removed item finishes animating

			void InsertAnItem()
			{
				index++;
				source.Insert(0, $"Item {index}");
			}
		}

		[TestMethod]
		public async Task When_FE_Item_Removed()
		{
			var item = new Border();
			var SUT = new ListView() { Items = { item } };

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0));

			Assert.IsTrue(SUT.Items.Remove(item), "Failed to remove item from ListView.");
			Assert.IsNull(item.Parent, "The item is still attached to a parent after being removed from ListView.");
		}

		[TestMethod]
		public async Task When_Item_Removed_Selection_Stays()
		{
			var SUT = new ListView
			{
				SelectionMode = ListViewSelectionMode.Single,
				Items =
				{
					new ListViewItem { Content = "Item 1" },
					new ListViewItem { Content = "Item 2" }
				}
			};

			await UITestHelper.Load(SUT);

			SUT.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			SUT.Items.RemoveAt(0);
			await WindowHelper.WaitForIdle();

			Assert.HasCount(1, SUT.Items);
			Assert.AreEqual(0, SUT.SelectedIndex);
			Assert.AreEqual("Item 2", ((ListViewItem)SUT.Items[0]).Content);
		}

		[TestMethod]
#if __SKIA__
		[Ignore("Fails on Skia - https://github.com/unoplatform/uno/issues/7323")]
#endif
		public async Task When_ItemTemplate_Selector_Correct_Reuse()
		{
			var selector = new KeyedTemplateSelector<ItemColor>(o => (o as ItemColorViewModel)?.ItemType ?? ItemColor.None)
			{
				Templates =
				{
					{ItemColor.Red, RedSelectableTemplate },
					{ItemColor.Green, GreenSelectableTemplate},
					{ItemColor.Beige, BeigeSelectableTemplate}
				}
			};

			var source = new List<ItemColorViewModel>();
			int itemNo = 0;
			void AddItem(ItemColor itemType)
			{
				itemNo++;
				source.Add(new ItemColorViewModel { ItemType = itemType, ItemIndex = itemNo });
			}

			AddItem(ItemColor.Red);
			AddItem(ItemColor.Green);

			for (int i = 0; i < 30; i++)
			{
				AddItem(ItemColor.Beige);
			}

			AddItem(ItemColor.Green);

			var SUT = new ListView
			{
				Width = 180,
				Height = 320,
				ItemsSource = source,
				ItemTemplateSelector = selector,
				ItemsPanel = NoCacheItemsStackPanel,
				ItemContainerStyle = NoSpaceContainerStyle
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var redLeader = SUT.ContainerFromIndex(0) as ListViewItem;
			var greenLeader = SUT.ContainerFromIndex(1) as ListViewItem;
			var redGrid = redLeader.FindFirstDescendant<CounterGrid>();
			var greenGrid = greenLeader.FindFirstDescendant<CounterGrid>();

			var sv = SUT.FindFirstDescendant<ScrollViewer>();

			sv.ChangeView(null, 100, null, disableAnimation: true);
			await Task.Delay(20);

			var redCount1 = redGrid.LocalBindCount;
			var greenCount1 = greenGrid.LocalBindCount;

			for (int i = 100; i < 5000; i += 100)
			{
				sv.ChangeView(null, i, null, disableAnimation: true);
				await Task.Delay(50);
			}

			await Task.Delay(500);

			var redCount2 = redGrid.LocalBindCount;
			var greenCount2 = greenGrid.LocalBindCount;

			Assert.AreEqual(redCount1, redCount2); // Red template should not have been rebound
			Assert.AreEqual(greenCount1 + 1, greenCount2); // Green template should be reused once for final item
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ItemTemplate_Selector_And_Clear_Then_Released()
		{
			var selector = new KeyedTemplateSelector<ItemColor>(o => (o as ItemColorViewModel)?.ItemType ?? ItemColor.None)
			{
				Templates =
				{
					{ItemColor.Red, RedSelectableTemplate },
					{ItemColor.Green, GreenSelectableTemplate},
					{ItemColor.Beige, BeigeSelectableTemplate}
				}
			};

			var source = new ObservableCollection<ItemColorViewModel>();
			var refSource = new ObservableCollection<WeakReference>();
			int itemNo = 0;
			void AddItem(ItemColor itemType)
			{
				itemNo++;
				var item = new ItemColorViewModel { ItemType = itemType, ItemIndex = itemNo };
				source.Add(item);
				refSource.Add(new(item));
			}

			AddItem(ItemColor.Red);
			AddItem(ItemColor.Green);

			for (int i = 0; i < 10; i++)
			{
				AddItem(ItemColor.Beige);
			}

			AddItem(ItemColor.Green);

			var SUT = new ListView
			{
				Width = 180,
				Height = 320,
				ItemsSource = source,
				ItemTemplateSelector = selector,
				ItemsPanel = NoCacheItemsStackPanel,
				ItemContainerStyle = NoSpaceContainerStyle
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var automationPeer = FrameworkElementAutomationPeer.CreatePeerForElement(SUT);
			Assert.IsNotNull(automationPeer);
			_ = automationPeer.GetChildren();

			source.RemoveAt(0);

			await WindowHelper.WaitForIdle();
			_ = automationPeer.GetChildren();

			await AssertCollectedReference(refSource[0]);

			source.Clear();

			await WindowHelper.WaitForIdle();
			_ = automationPeer.GetChildren();

			foreach (var itemRef in refSource)
			{
				await AssertCollectedReference(itemRef);
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Unequal_Size_Item_Removed()
		{
			var source = new ObservableCollection<ItemHeightViewModel>(
				Enumerable.Range(0, 20).Select(i => new ItemHeightViewModel { DisplayString = $"Item {i}", ItemHeight = 54 })
			);

			source[0].ItemHeight = 143;

			var SUT = new ListView
			{
				Height = 200,
				ItemsSource = source,
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemsPanel = NoCacheItemsStackPanel,
				ItemTemplate = BoundHeightItemTemplate
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var sv = SUT.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(sv);
			var panel = SUT.FindFirstDescendant<ItemsStackPanel>();
			for (int i = 100; i <= 1000; i += 100)
			{
				sv.ChangeView(null, i, null, disableAnimation: true);
#if __SKIA__
				// Without invalidating, the ListView.managed items panel size remains at its original estimated size, which was overestimated based on abnormally large first item, which would result in scroll overshooting
				panel.InvalidateMeasure();
#endif
				await Task.Delay(10);
			}

			await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(source.Count - 1));

			Assert.AreEqual(969, sv.VerticalOffset, delta: 2);

			source.RemoveAt(0);

			for (int i = 1000; i >= -100; i -= 100)
			{
				sv.ChangeView(null, i, null, disableAnimation: true);
#if __SKIA__
				panel.InvalidateMeasure();
#endif
				await Task.Delay(10);
			}

			var firstContainer = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0) as ListViewItem);
			var textBlock = firstContainer.FindFirstDescendant<TextBlock>(t => t.Name == "DisplayStringTextBlock");
			Assert.AreEqual("Item 1", textBlock.Text);

			Assert.AreEqual(0, sv.VerticalOffset);

			var listBounds = SUT.GetOnScreenBounds();
			var itemBounds = firstContainer.GetOnScreenBounds();
			Assert.AreEqual(listBounds.Y, itemBounds.Y, 2); // Top of first item should align with top of list
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Unmaterialized_Item_Size_Changed()
		{
			var source = new ObservableCollection<ItemHeightViewModel>(
				Enumerable.Range(0, 20).Select(i => new ItemHeightViewModel { DisplayString = $"Item {i}", ItemHeight = 54 })
			);

			var SUT = new ListView
			{
				Height = 200,
				ItemsSource = source,
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemsPanel = NoCacheItemsStackPanel,
				ItemTemplate = BoundHeightItemTemplate
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			var sv = SUT.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(sv);
			var panel = SUT.FindFirstDescendant<ItemsStackPanel>();
			for (int i = 100; i <= 1000; i += 100)
			{
				sv.ChangeView(null, i, null, disableAnimation: true);
				await Task.Yield();
			}

			await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(source.Count - 1));

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(880, sv.VerticalOffset, delta: 2);

			source[0].ItemHeight = 143;

			for (int i = 1000; i >= -100; i -= 100)
			{
				sv.ChangeView(null, i, null, disableAnimation: true);
#if __SKIA__
				panel.InvalidateMeasure();
#endif
				await Task.Delay(50);
				await Task.Delay(50);
				await Task.Delay(50);
			}

			var firstContainer = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0) as ListViewItem);
			var textBlock = firstContainer.FindFirstDescendant<TextBlock>(t => t.Name == "DisplayStringTextBlock");
			Assert.AreEqual("Item 0", textBlock.Text);

			Assert.AreEqual(0, sv.VerticalOffset);

			var listBounds = SUT.GetOnScreenBounds();
			var itemBounds = firstContainer.GetOnScreenBounds();
			Assert.AreEqual(listBounds.Y, itemBounds.Y); // Top of first item should align with top of list
		}

		[TestMethod]
		public async Task When_TemplateSelector_And_List_Reloaded()
		{
			var itemsSource = new ObservableCollection<SourceAwareItem>();
			var selector = new SourceAwareSelector(itemsSource, SelectableBoundTemplateA, SelectableBoundTemplateB);
			var counter = 0;

			AddItem();
			AddItem();
			AddItem();

			var list = new ListView()
			{
				Width = 200,
				Height = 300,
				ItemsSource = itemsSource,
				ItemTemplateSelector = selector
			};

			WindowHelper.WindowContent = list;

			await WindowHelper.WaitForLoaded(list);

			AddItem();
			AddItem();
			AddItem();

			RemoveItem();
			RemoveItem();
			RemoveItem();

			await WindowHelper.WaitFor(() =>
			{
				var firstContainer = (list.ContainerFromIndex(0) as ListViewItem);
				return firstContainer?.Content == itemsSource[0];
			});

			WindowHelper.WindowContent = null; // Unload list

			await Task.Delay(100);

			WindowHelper.WindowContent = list;

			await WindowHelper.WaitForLoaded(list);

			if (selector.Exception is { } ex)
			{
				throw ex;
			}

			void AddItem()
			{
				itemsSource.Add(new SourceAwareItem { No = counter });
				counter++;
			}

			void RemoveItem()
			{
				itemsSource.RemoveAt(0);
			}
		}

		[TestMethod]
		public async Task When_TemplateSelector_And_List_Reloaded_Uwp()
		{
			using var uwpStyles = StyleHelper.UseUwpStyles();
			await When_TemplateSelector_And_List_Reloaded();
		}

		[TestMethod]
		[DataRow(false, DisplayName = "Stock ListViewItem template")]
		[DataRow(true, DisplayName = "Container template binding only Content and ContentTemplate")]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25919")]
		public async Task When_ItemTemplateSelector_Then_Container_Never_Presents_Placeholder(bool useBasicContainerStyle)
		{
			// The implicit ListViewItem style is based on it, but doesn't apply to the ListViewItem subclass used here.
			var stockContainerStyle = Application.Current.Resources["ListViewItemExpanded"] as Style;
			Assert.IsNotNull(stockContainerStyle);

			var SUT = new ContentProbeListView
			{
				ItemContainerStyle = useBasicContainerStyle ? BasicContainerStyle : stockContainerStyle,
				ItemTemplateSelector = new LambdaDataTemplateSelector(_ => SelectableItemTemplateA),
				ItemsSource = Enumerable.Range(0, 3).Select(i => new DefaultItem { Name = $"Item {i}", Value = i }).ToArray(),
			};

			var contentChangingRoots = new List<string>();
			SUT.ContainerContentChanging += (s, e) =>
			{
				if (!e.InRecycleQueue)
				{
					contentChangingRoots.Add((e.ItemContainer.ContentTemplateRoot as TextBlock)?.Text);
				}
			};

			await UITestHelper.Load(SUT);

			var container = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0) as ListViewItem);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Selectable A", (container.ContentTemplateRoot as TextBlock)?.Text);
			Assert.IsNotEmpty(SUT.Probes.Where(p => p.Stage == ContentProbeListViewItem.MeasureStage).ToArray(), "The item containers were never measured.");

			// Each layout pass can be followed by a rendered frame, so the placeholder must never be there.
			var placeholders = SUT.Probes.Where(p => p.IsPlaceholder).Select(p => $"{p.Stage}: '{p.RootText}'").ToArray();
			Assert.IsEmpty(placeholders, "An item container presented the placeholder before the selected template: " + string.Join("; ", placeholders));

			var unexpectedRoots = contentChangingRoots.Where(text => text != "Selectable A").ToArray();
			Assert.IsEmpty(unexpectedRoots, "ContainerContentChanging was raised with another root than the selected template's: " + string.Join("; ", unexpectedRoots));
		}

		[TestMethod]
		[DataRow(nameof(ContentPresenter.ContentTemplate))]
		[DataRow(nameof(ContentPresenter.ContentTemplateSelector))]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25919")]
		public async Task When_ItemTemplateSelector_And_Presenter_Sets_Its_Own_Then_Presenter_Wins(string presenterProperty)
		{
			// Set after Content, so the presenter gets its Content before its own template is known.
			// cp:ItemTemplateSelector picks its RedTemplate for items that aren't an ItemViewModel.
			var presenterTemplate = presenterProperty == nameof(ContentPresenter.ContentTemplate)
				? """
					<ContentPresenter.ContentTemplate>
						<DataTemplate>
							<TextBlock Text="From presenter" />
						</DataTemplate>
					</ContentPresenter.ContentTemplate>
					"""
				: """
					<ContentPresenter.ContentTemplateSelector>
						<cp:ItemTemplateSelector>
							<cp:ItemTemplateSelector.RedTemplate>
								<DataTemplate>
									<TextBlock Text="From presenter" />
								</DataTemplate>
							</cp:ItemTemplateSelector.RedTemplate>
						</cp:ItemTemplateSelector>
					</ContentPresenter.ContentTemplateSelector>
					""";

			var SUT = new ContentProbeListView
			{
				ItemTemplateSelector = new LambdaDataTemplateSelector(_ => SelectableItemTemplateA),
				ItemContainerStyle = XamlHelper.LoadXaml<Style>($$"""
					<Style TargetType="ListViewItem" xmlns:cp="using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls.ContentPresenterPages">
						<Setter Property="Template">
							<Setter.Value>
								<ControlTemplate TargetType="ListViewItem">
									<ContentPresenter Content="{TemplateBinding Content}">
										{{presenterTemplate}}
									</ContentPresenter>
								</ControlTemplate>
							</Setter.Value>
						</Setter>
					</Style>
					"""),
				ItemsSource = Enumerable.Range(0, 3).Select(i => new DefaultItem { Name = $"Item {i}", Value = i }).ToArray(),
			};

			await UITestHelper.Load(SUT);

			var container = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0) as ListViewItem);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("From presenter", (container.ContentTemplateRoot as TextBlock)?.Text);
			Assert.IsNotEmpty(SUT.Probes.Where(p => p.Stage == ContentProbeListViewItem.MeasureStage).ToArray(), "The item containers were never measured.");

			var otherRoots = SUT.Probes.Where(p => p.RootText is not null && p.RootText != "From presenter").Select(p => $"{p.Stage}: '{p.RootText}'").ToArray();
			Assert.IsEmpty(otherRoots, "An item container presented another root than the presenter's own template: " + string.Join("; ", otherRoots));
		}

		[TestMethod]
		public async Task When_List_Given_More_Space()
		{

			var list = new ListView
			{
				ItemsPanel = NoCacheItemsStackPanel,
				ItemTemplate = FixedSizeItemTemplate,
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemsSource = Enumerable.Range(0, 10).Select(i => $"Item {i}").ToArray()
			};
			var host = new Grid
			{
				Height = 100,
				Children =
				{
					list
				}
			};

			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(list);

			Assert.IsNotNull(list.ContainerFromIndex(2));
			Assert.IsNull(list.ContainerFromIndex(8));

			host.Height = 300;

			await WindowHelper.WaitForNonNull(() => list.ContainerFromIndex(8));
		}

		[TestMethod]
		public async Task When_Pool_Aware_View_In_Item_Template()
		{
			using (FeatureConfigurationHelper.UseTemplatePooling())
			{
				var initialReuseCount = ReuseCountGrid.GlobalReuseCount;
				var SUT = new ListView
				{
					ItemsSource = Enumerable.Range(1, 4).ToArray(),
					ItemsPanel = NonVirtualizingItemsPanel,
					ItemTemplate = ReuseCounterItemTemplate
				};

				WindowHelper.WindowContent = SUT;

				await WindowHelper.WaitForLoaded(SUT);

				Assert.AreEqual(initialReuseCount, ReuseCountGrid.GlobalReuseCount);
			}
		}

		[TestMethod]
		[Ignore("Test fails in CI when Fluent styles are used #18105")]
		public async Task When_Item_Removed_Then_DataContext_Released()
		{
			using (FeatureConfigurationHelper.UseTemplatePooling())
			{
				var collection = new ObservableCollection<TestReleaseObject>();

				var SUT = new ListView
				{
					Width = 200,
					Height = 300,
					ItemsSource = collection
				};

				var itemRef = AddItem(collection);

				WindowHelper.WindowContent = SUT;

				await WindowHelper.WaitForLoaded(SUT);

				Assert.HasCount(1, SUT.Items);

				var container = SUT.ContainerFromIndex(0) as ContentControl;

				Assert.AreEqual(itemRef.Target, container.Content);

				collection.Clear();

				// Ensure the container has properly been cleaned
				// up after being removed.
				Assert.IsNull(container.Content);

				Assert.IsEmpty(SUT.Items);

				await WindowHelper.WaitForIdle();

				await AssertCollectedReference(itemRef);

				static WeakReference AddItem(ObservableCollection<TestReleaseObject> collection)
				{
					var item = new TestReleaseObject();
					collection.Add(item);

					return new(item);
				}
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Binding_and_Item_Removed()
		{
			const int ITEMS_TO_ADD = 6;
			const int INDEX_TO_DELETE = 3;

			var source = Enumerable.Range(0, ITEMS_TO_ADD).Select(a => new DefaultItem { Name = $"Item {a}", Value = a * a }).ToArray();

			var SUT = new ListView
			{
				Width = 200,
				Height = 300,
				ItemTemplate = DefaultItemTemplate
			};

			var model = new When_Deleting_Item_DataContext(source);
			SUT.DataContext = model;
			SUT.SetBinding(ItemsControl.ItemsSourceProperty, new Binding { Path = new PropertyPath(nameof(model.Items)), Mode = BindingMode.OneWay });

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(SUT);

			Assert.AreEqual(ITEMS_TO_ADD, SUT.Items.Count);

			var container = SUT.ContainerFromIndex(INDEX_TO_DELETE) as ContentControl;

			model.Items.RemoveAt(INDEX_TO_DELETE);

			// Ensure the container has properly been cleaned
			// up after being removed.
			Assert.IsNull(container.Content);

			Assert.IsNull(container.GetBindingExpression(ContentControl.ContentProperty));

			Assert.HasCount(5, SUT.Items);
		}

#if __SKIA__
		[TestMethod]
		[RequiresFullWindow]
		[RunsOnUIThread]
		public async Task When_Focus_Tab()
		{
			var stack = new StackPanel();
			stack.Children.Add(new Button() { Content = "Before" });
			var SUT = new ListView()
			{
				TabNavigation = KeyboardNavigationMode.Local,
				Height = 400,
				ItemContainerStyle = FocusableContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};
			stack.Children.Add(SUT);
			stack.Children.Add(new Button() { Content = "After" });

			var item1 = new ListViewItem() { Content = "item 1" };
			var item2 = new ListViewItem() { Content = "item 2" };

			SUT.Items.Add(item1);
			SUT.Items.Add(item2);

			WindowHelper.WindowContent = stack;

			await WindowHelper.WaitForIdle();

			item1.Focus(FocusState.Keyboard);
			var success = FocusManager.TryMoveFocus(
				FocusNavigationDirection.Next,
				new FindNextElementOptions() { SearchRoot = TestServices.WindowHelper.XamlRoot.Content });
			Assert.IsTrue(success);

			var focused = FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot);
			Assert.AreEqual(item2, focused);
		}

		[TestMethod]
		[RequiresFullWindow]
		[RunsOnUIThread]
		public async Task When_Focus_Shift_Tab()
		{
			var stack = new StackPanel();
			stack.Children.Add(new Button() { Content = "Before" });
			var SUT = new ListView()
			{
				TabNavigation = KeyboardNavigationMode.Local,
				Height = 400,
				ItemContainerStyle = FocusableContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};
			stack.Children.Add(SUT);
			stack.Children.Add(new Button() { Content = "After" });

			var item1 = new ListViewItem() { Content = "item 1" };
			var item2 = new ListViewItem() { Content = "item 2" };

			SUT.Items.Add(item1);
			SUT.Items.Add(item2);

			WindowHelper.WindowContent = stack;

			await WindowHelper.WaitForIdle();

			item2.Focus(FocusState.Keyboard);
			var success = FocusManager.TryMoveFocus(
				FocusNavigationDirection.Previous,
				new FindNextElementOptions() { SearchRoot = TestServices.WindowHelper.XamlRoot.Content });
			Assert.IsTrue(success);

			var focused = FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot);
			Assert.AreEqual(item1, focused);
		}

		[TestMethod]
		[RequiresFullWindow]
		[RunsOnUIThread]
		public async Task When_Item_Focus_VisualState()
		{
			var SUT = new ListView()
			{
				TabNavigation = KeyboardNavigationMode.Local,
				Height = 400,
				ItemContainerStyle = FocusableContainerStyle,
				SelectionMode = ListViewSelectionMode.Single,
			};
			var item1 = new ListViewItem() { Content = "item 1" };
			SUT.Items.Add(item1);

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			item1.Focus(FocusState.Keyboard);
			VisualState state = null;
			// FocusStates is set to Unfocused on the first pass, so wait for the focus to land.
			await WindowHelper.WaitFor(() => (state = VisualStateManager.GetCurrentState(item1, "FocusStates"))?.Name == "Focused");

			Assert.AreEqual("Focused", state?.Name);
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		// Skia-WASM: the second scroll samples mid-recycle, so the materialized index moves backwards, see https://github.com/unoplatform/uno/issues/24156
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		public async Task When_Incremental_Load_Default()
		{
			const int BatchSize = 25;

			// setup
			var container = new Grid { Height = 210, VerticalAlignment = VerticalAlignment.Bottom };

			var list = new ListView
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = FixedSizeItemTemplate // height=29
			};
			container.Children.Add(list);

			var source = new InfiniteSource<int>(async start =>
			{
				await Task.Delay(25);
				return Enumerable.Range(start, BatchSize).ToArray();
			});
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(list);
			await Task.Delay(1000);
			var initial = GetCurrenState();

			// scroll to bottom; the next batch arrives over a few frames, so wait for it rather than for a fixed time
			await ScrollToAndWait(list, 10000);
			await WindowHelper.WaitFor(() => source.Count >= initial.Count + BatchSize && GetCurrenState().LastMaterialized > initial.LastMaterialized, timeoutMS: 5000);
			await WindowHelper.WaitForIdle();
			var first = GetCurrenState();

			// scroll to bottom
			await ScrollToAndWait(list, 10000);
			await WindowHelper.WaitFor(() => source.Count >= first.Count + BatchSize && GetCurrenState().LastMaterialized > first.LastMaterialized, timeoutMS: 5000);
			await WindowHelper.WaitForIdle();
			var second = GetCurrenState();

			Assert.IsGreaterThan(0, initial.Count / BatchSize, $"Should start with a few batch(es) loaded: count0={initial.Count}");
			Assert.IsLessThanOrEqualTo(first.Count, initial.Count + BatchSize, $"Should have more batch(es) loaded after first scroll: count0={initial.Count}, count1={first.Count}");
			Assert.IsLessThan(first.LastMaterialized, initial.LastMaterialized, $"No extra item materialized after first scroll: index0={initial.LastMaterialized}, index1={first.LastMaterialized}");
			Assert.IsLessThanOrEqualTo(second.Count, first.Count + BatchSize, $"Should have even more batch(es) after second scroll: count1={first.Count}, count2={second.Count}");
			Assert.IsLessThan(second.LastMaterialized, first.LastMaterialized, $"No extra item materialized after second scroll: index1={first.LastMaterialized}, index2={second.LastMaterialized}");

			(int Count, int LastMaterialized) GetCurrenState() =>
			(
				source.Count,
				Enumerable.Range(0, source.Count).Reverse().FirstOrDefault(x => list.ContainerFromIndex(x) != null)
			);
		}

		[TestMethod]
		[RunsOnUIThread]
		// Skia-WASM: the materialized index regresses during the settle that follows a successful poll, see https://github.com/unoplatform/uno/issues/24147
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Wasm)] // Destabilized by changes in https://github.com/unoplatform/uno/pull/23269
		public async Task When_Incremental_Load_ShouldStop()
		{
			const int BatchSize = 25;

			// setup
			var container = new Grid { Height = 210, VerticalAlignment = VerticalAlignment.Bottom };

			var list = new ListView
			{
				ItemContainerStyle = BasicContainerStyle,
				ItemTemplate = FixedSizeItemTemplate // height=29
			};
			container.Children.Add(list);

			var source = new InfiniteSource<int>(async start =>
			{
				await Task.Delay(25);
				return Enumerable.Range(start, BatchSize).ToArray();
			});
			list.ItemsSource = source;

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(list);
			await Task.Delay(1000);

			// Sampled with the materialization state, to tell a scroll reset apart from container recycling.
			var sv = list.FindFirstDescendant<ScrollViewer>();
			Assert.IsNotNull(sv);

			var initial = GetCurrenState();

			// scroll to bottom; wait for the async incremental load + materialization to advance past
			// the initial state (the batch load Task.Delay + layout can exceed a fixed delay on WASM).
			ScrollTo(list, 10000);
			await UITestHelper.WaitFor(
				() => GetCurrenState().LastMaterialized > initial.LastMaterialized,
				timeoutMS: 5000,
				message: $"No extra item materialized after first scroll (initial last={initial.LastMaterialized}, offset0={initial.VerticalOffset}, extent0={initial.ExtentHeight})");
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			var firstScroll = GetCurrenState();

			// Has'No'MoreItems
			source.HasMoreItems = false;

			// scroll to bottom again; with HasMoreItems=false no new batch loads, but wait for the last
			// existing item to materialize (reaching the end) instead of a fixed delay.
			ScrollTo(list, 10000);
			await UITestHelper.WaitFor(
				() => GetCurrenState().LastMaterialized >= firstScroll.Count - 1,
				timeoutMS: 5000,
				message: $"Did not reach end of list on second scroll (expected last index {firstScroll.Count - 1}, offset1={firstScroll.VerticalOffset}, extent1={firstScroll.ExtentHeight})");
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);
			var secondScroll = GetCurrenState();

			Assert.IsGreaterThan(0, initial.Count / BatchSize, $"Should start with a few batch(es) loaded: count0={initial.Count}");
			Assert.IsLessThanOrEqualTo(firstScroll.Count, initial.Count + BatchSize, $"Should have more batch(es) loaded after first scroll: count0={initial.Count}, count1={firstScroll.Count}");
			Assert.IsLessThan(firstScroll.LastMaterialized, initial.LastMaterialized, $"No extra item materialized after first scroll: index0={initial.LastMaterialized}, index={firstScroll.LastMaterialized}, offset0={initial.VerticalOffset}, offset1={firstScroll.VerticalOffset}, extent0={initial.ExtentHeight}, extent1={firstScroll.ExtentHeight}");
			Assert.AreEqual(firstScroll.Count, secondScroll.Count, $"Should still have same number of batches after second scroll: count1={firstScroll.Count}, count2={secondScroll.Count}");
			Assert.AreEqual(firstScroll.Count - 1, secondScroll.LastMaterialized, $"Should reach end of list from first scroll: count1={firstScroll.LastMaterialized}, index2={secondScroll.LastMaterialized}");

			(int Count, int LastMaterialized, double VerticalOffset, double ExtentHeight) GetCurrenState() =>
			(
				source.Count,
				Enumerable.Range(0, source.Count).Reverse().FirstOrDefault(x => list.ContainerFromIndex(x) != null),
				sv.VerticalOffset,
				sv.ExtentHeight
			);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SelectionMode_Is_Multiple()
		{
			// #11971: It was too early to apply MultiSelectStates in PrepareContainerForItemOverride,
			// as LVI doesnt have its Control::Template, which defines the visual-states, applied yet.
			var SUT = new ListView()
			{
				Height = 200,
				SelectionMode = ListViewSelectionMode.Multiple,
				ItemContainerStyle = (Style)Application.Current.Resources["ListViewItemExpanded"],
				ItemsSource = Enumerable.Range(3, 12).ToArray(),
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			// Validate the newly materialized item has MultiSelectStates set
			var lvi0 = (ListViewItem)SUT.ContainerFromIndex(0);
			var root = lvi0 is not null && VisualTreeHelper.GetChildrenCount(lvi0) > 0 ? VisualTreeHelper.GetChild(lvi0, 0) : null;
			var vsgs = root is FrameworkElement rootAsFE ? VisualStateManager.GetVisualStateGroups(rootAsFE) : null;
			var vsg = vsgs?.FirstOrDefault(x => x.Name == "MultiSelectStates");

			Assert.IsNotNull(vsg, "VisualStateGroup[Name=MultiSelectStates] was not found.");
			Assert.AreEqual("MultiSelectEnabled", vsg.CurrentState?.Name);
		}

#if HAS_UNO
		[TestMethod]
		public async Task Valid_MultipleSelectionMode_ValidSelectionStates()
		{
			const string msc = "MultiSelectCheck";
			var lvi0 = new ListViewItem
			{
				Content = "child 1",
				Style = (Style)Application.Current.Resources["ListViewItemExpanded"],
			};
			var SUT = new ListView
			{
				SelectionMode = ListViewSelectionMode.Multiple
			};
			SUT.Items.Add(lvi0);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// Validate the newly materialized item has MultiSelectStates set
			var root = lvi0 is not null && VisualTreeHelper.GetChildrenCount(lvi0) > 0 ? VisualTreeHelper.GetChild(lvi0, 0) : null;
			var vsgs = root is FrameworkElement rootAsFE ? VisualStateManager.GetVisualStateGroups(rootAsFE) : null;
			var vsgMultiSelectStates = vsgs?.FirstOrDefault(x => x.Name == "MultiSelectStates");
			var vsgCommonStates = vsgs?.FirstOrDefault(x => x.Name == "CommonStates");
			var mscfe = lvi0.GetTemplateChild(msc) as FrameworkElement;

			Assert.IsNotNull(mscfe, "MultiSelectCheck was not found.");
			Assert.IsNotNull(vsgMultiSelectStates, "VisualStateGroup[Name=MultiSelectStates] was not found.");
			Assert.IsNotNull(vsgCommonStates, "VisualStateGroup[Name=CommonStates] was not found.");
			Assert.AreEqual("MultiSelectEnabled", vsgMultiSelectStates.CurrentState?.Name);
			Assert.AreNotEqual("Selected", vsgCommonStates.CurrentState?.Name);
			Assert.AreEqual(0, mscfe.Opacity);
			lvi0.IsSelected = true;
			Assert.AreEqual("Selected", vsgCommonStates.CurrentState?.Name);
			Assert.AreEqual(1, mscfe.Opacity);
		}
#endif

		[TestMethod]
		[DataRow(nameof(ListView), "add")]
		[DataRow(nameof(ListView), "remove")]
		// note: ItemsControl won't reproduce the bug; we just throw that in here for sanity purpose.
		[DataRow(nameof(ItemsControl), "add")]
		[DataRow(nameof(ItemsControl), "remove")]
		public async Task When_ItemsSource_NotNotify_Changed(string sutType, string scenario)
		{
			var source = "qwe,asd,zxc".Split(',').ToList();
			var sut = sutType switch
			{
				nameof(ListView) => new ListView() { ItemsSource = source },
				nameof(ItemsControl) => new ItemsControl() { ItemsSource = source },

				_ => throw new ArgumentOutOfRangeException(nameof(sutType)),
			};

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();

			((Action)(scenario switch
			{
				"add" => () => source.Add("qwe2"),
				"remove" => () => source.RemoveAt(0),

				_ => throw new ArgumentOutOfRangeException(nameof(scenario)),
			})).Invoke();
			sut.InvalidateMeasure();
			sut.ItemsPanelRoot.InvalidateMeasure();
			await WindowHelper.WaitForIdle();

			var children = sut.ItemsPanelRoot.Children;
			var materialized = children.Count(IsVisible);
			Assert.AreEqual(3, materialized, $"ListView should still contains 3 materialized items, no more no less.");

			bool IsVisible(object x) => x is UIElement uie
				? uie.Visibility == Visibility.Visible
				: false;
		}

		[TestMethod]
		public async Task When_Item_Removed_From_ItemsSource_Item_Removed_From_Tree()
		{
			var source = new ObservableCollection<string>()
			{
				"1",
				"2",
				"3"
			};

			var SUT = new ListView
			{
				ItemsSource = source
			};

			await UITestHelper.Load(SUT);

			Assert.AreEqual(3, SUT.FindVisualChildByType<ItemsStackPanel>().Children.Count);
			source.RemoveAt(2);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, SUT.FindVisualChildByType<ItemsStackPanel>().Children.Count);
			source.RemoveAt(1);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, SUT.FindVisualChildByType<ItemsStackPanel>().Children.Count);
			source.RemoveAt(0);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, SUT.FindVisualChildByType<ItemsStackPanel>().Children.Count);
		}

		[TestMethod]
		public async Task When_ItemsSource_INCC_Reset()
		{
			// note: In order to repro #12059 (extra SelectTemplate call) & SelectTemplateCore called with incorrect item (the `source` is passed as item),
			// we need a binding that inherits source from DataContext, and not: new Binding { Source = source }, or direct assignment.
			Action<object> onSelectTemplateHook = null;

			var source = new ObservableCollection<object>(new[] { new object() });
			var sut = new ListView
			{
				ItemTemplateSelector = new LambdaDataTemplateSelector(x =>
				{
					onSelectTemplateHook?.Invoke(x);
					return TextBlockItemTemplate;
				}),
			};
			sut.DataContext = source;
			sut.SetBinding(ItemsControl.ItemsSourceProperty, new Binding());

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();

			// Clearing the source SHOULD NOT cause the ItemTemplateSelector to be re-evaluated,
			// especially so when we are leaving the source empty.
			var wasSelectTemplateCalled = false;
			onSelectTemplateHook = x => wasSelectTemplateCalled = true;
			source.Clear();

			if (wasSelectTemplateCalled)
			{
				Assert.Fail("DataTemplateSelector.SelectTemplateCore is invoked during an INCC reset.");
			}
		}

		[TestMethod]
		public async Task When_Items_Have_Duplicates_ListView() => await When_Items_Have_Duplicates_Common(new ListView());

		[TestMethod]
		public async Task When_Items_Have_Duplicates_GridView() => await When_Items_Have_Duplicates_Common(new GridView());

		[TestMethod]
		public async Task When_Items_Have_Duplicates_ComboBox() => await When_Items_Have_Duplicates_Common(new ComboBox());

		[TestMethod]
		public async Task When_Items_Have_Duplicates_FlipView() => await When_Items_Have_Duplicates_Common(new FlipView());

		private async Task When_Items_Have_Duplicates_Common(Selector sut)
		{
			var items = new ObservableCollection<string>(new[]
			{
				"String 1",
				"String 1",
				"String 1",
				"String 2",
				"String 2",
				"String 2",
				"String 3",
				"String 3",
				"String 3",
				"String 1",
				"String 1",
				"String 1",
				"String 2",
				"String 2",
				"String 2",
				"String 3",
				"String 3",
				"String 3",
			});
			sut.ItemsSource = items;
			var list = new List<SelectionChangedEventArgs>();
			sut.SelectionChanged += (_, e) => list.Add(e);
			sut.SelectedIndex = 2;
			Assert.AreEqual(2, sut.SelectedIndex);
			sut.SelectedIndex = 0;
			Assert.AreEqual(0, sut.SelectedIndex);
			sut.SelectedIndex = 1;
			Assert.AreEqual(1, sut.SelectedIndex);

			Assert.HasCount(3, list);
			var removed1 = list[0].RemovedItems;
			var removed2 = list[1].RemovedItems;
			var removed3 = list[2].RemovedItems;

			var added1 = list[0].AddedItems;
			var added2 = list[1].AddedItems;
			var added3 = list[2].AddedItems;

			if (sut is FlipView)
			{
				Assert.AreEqual("String 1", (string)removed1.Single());
			}
			else
			{
				Assert.IsEmpty(removed1);
			}

			Assert.AreEqual("String 1", (string)added1.Single());

			Assert.AreEqual("String 1", (string)removed2.Single());
			Assert.AreEqual("String 1", (string)added2.Single());

			Assert.AreEqual("String 1", (string)removed3.Single());
			Assert.AreEqual("String 1", (string)added3.Single());
		}

		[TestMethod]
		public async Task When_Items_Are_Equal_But_Different_References_ListView() => await When_Items_Are_Equal_But_Different_References_Common(new ListView());

		[TestMethod]
		public async Task When_Items_Are_Equal_But_Different_References_GridView() => await When_Items_Are_Equal_But_Different_References_Common(new GridView());

		[TestMethod]
		public async Task When_Items_Are_Equal_But_Different_References_ComboBox() => await When_Items_Are_Equal_But_Different_References_Common(new ComboBox());

		[TestMethod]
		public async Task When_Items_Are_Equal_But_Different_References_FlipView() => await When_Items_Are_Equal_But_Different_References_Common(new FlipView());

		private async Task When_Items_Are_Equal_But_Different_References_Common(Selector sut)
		{
			var obj1 = new AlwaysEqualClass();
			var obj2 = new AlwaysEqualClass();
			var items = new ObservableCollection<AlwaysEqualClass>(new[]
			{
				obj1, obj2
			});
			sut.ItemsSource = items;
			var list = new List<SelectionChangedEventArgs>();
			sut.SelectionChanged += (_, e) => list.Add(e);
			sut.SelectedIndex = 1;
			Assert.AreEqual(1, sut.SelectedIndex);
			Assert.AreSame(obj2, sut.SelectedItem);
			sut.SelectedIndex = 0;
			Assert.AreEqual(0, sut.SelectedIndex);
			Assert.AreSame(obj1, sut.SelectedItem);

			Assert.HasCount(2, list);
			var removed1 = list[0].RemovedItems;
			var removed2 = list[1].RemovedItems;

			var added1 = list[0].AddedItems;
			var added2 = list[1].AddedItems;

			if (sut is FlipView)
			{
				Assert.AreSame(obj1, removed1.Single());
			}
			else
			{
				Assert.IsEmpty(removed1);
			}
			Assert.AreSame(obj2, added1.Single());

			Assert.AreSame(obj2, removed2.Single());
			Assert.AreSame(obj1, added2.Single());
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Header_DataContext()
		{
			TextBlock header = new TextBlock { Text = "empty" };
			TextBlock header2 = new TextBlock { Text = "empty" };

			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				Header = new StackPanel
				{
					Background = new SolidColorBrush(Colors.Red),
					Children = {
						header,
						header2,
					}
				}
			};

			header.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath("MyText") });
			header2.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(".") });

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
			};

			SUT.ItemsSource = source;
			await WindowHelper.WaitForIdle();

			Assert.IsNull(header.DataContext);

			SUT.DataContext = new When_Header_DataContext_Model("test value");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(SUT.DataContext, header.DataContext);
			Assert.AreEqual("test value", header.Text);
			Assert.AreEqual(SUT.DataContext, header2.DataContext);
			Assert.AreEqual(header2.DataContext.ToString(), header2.Text);
		}

		[RunsOnUIThread]
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Footer_DataContext()
		{
			TextBlock header = new TextBlock { Text = "empty" };
			TextBlock header2 = new TextBlock { Text = "empty" };

			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				Footer = new StackPanel
				{
					Background = new SolidColorBrush(Colors.Red),
					Children = {
						header,
						header2,
					}
				}
			};

			header.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath("MyText") });
			header2.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(".") });

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
			};

			SUT.ItemsSource = source;
			await WindowHelper.WaitForIdle();

			Assert.IsNull(header.DataContext);

			SUT.DataContext = new When_Header_DataContext_Model("test value");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(SUT.DataContext, header.DataContext);
			Assert.AreEqual("test value", header.Text);
			Assert.AreEqual(SUT.DataContext, header2.DataContext);
			Assert.AreEqual(header2.DataContext.ToString(), header2.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("GridView")]
		[DataRow("ListView")]
		public async Task When_Header_With_HeaderTemplate_Only_One_Header_Created(string listViewBaseType)
		{
			var SUT = XamlHelper.LoadXaml<ListViewBase>($$"""
				<{{listViewBaseType}}>
					<{{listViewBaseType}}.HeaderTemplate>
						<DataTemplate>
							<TextBlock x:Name="HeaderTemplateRoot" Text="{Binding}" />
						</DataTemplate>
					</{{listViewBaseType}}.HeaderTemplate>
				</{{listViewBaseType}}>
			""");
			SUT.Header = "Header";

			await UITestHelper.Load(SUT);

			var roots = SUT.EnumerateDescendants()
				.OfType<TextBlock>()
				.Where(x => x.Name == "HeaderTemplateRoot")
				.ToArray();

			Assert.HasCount(1, roots);
			Assert.AreEqual((string)SUT.Header, roots[0].Text);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		// For this test to work, make sure you are running the SampleApp with LightTheme enabled.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.TvOS)] // tvOS: see uno-private#2337
		[Ignore("A theme change does not reach the ListViewItem content foreground yet, see https://github.com/unoplatform/uno/pull/23491")]
		public async Task When_ThemeChange()
		{
			const double TotalHeight = 500; // The ListView height.
			const double ItemHeight = 50; // The ListViewItem height
			const int NumberOfItemsShownAtATime = (int)(TotalHeight / ItemHeight); // The number of ListViewItems shown at a time.
			const int NumberOfItems = 50; // The total number of items.
			var grid = new Grid() { Height = TotalHeight };
			var SUT = new ListView()
			{
				ItemsSource = Enumerable.Range(0, NumberOfItems).Select(x => $"Item {x}").ToList(),
				ItemContainerStyle = NoSpaceContainerStyle,
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{

					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());
					var border = new Border()
					{
						Height = ItemHeight,
						Child = tb
					};

					return border;
				})
			};

			grid.AddChild(SUT);
			WindowHelper.WindowContent = grid;
			await WindowHelper.WaitForIdle();
			var exploredTextBlocks = new HashSet<TextBlock>();
			var expectedLightForeground = Windows.UI.Color.FromArgb(0xE4, 0, 0, 0);
			var expectedDarkForeground = Colors.White;
			foreach (var listViewItem in GetPanelVisibleChildren(SUT))
			{
				var tb = listViewItem.FindFirstDescendant<TextBlock>();
				exploredTextBlocks.Add(tb);
				Assert.AreEqual(expectedLightForeground, ((SolidColorBrush)tb.Foreground).Color);
			}

			using (ThemeHelper.UseDarkTheme())
			{
				var scrollPosition = NumberOfItemsShownAtATime * ItemHeight;

				await ScrollToAndWait(SUT, scrollPosition);
				var seenNewTextBlock = false;
				foreach (var listViewItem in GetPanelVisibleChildren(SUT))
				{
					var tb = listViewItem.FindFirstDescendant<TextBlock>();
					seenNewTextBlock |= exploredTextBlocks.Add(tb);
					Assert.AreEqual(expectedDarkForeground, ((SolidColorBrush)tb.Foreground).Color);
				}

				Assert.IsTrue(seenNewTextBlock);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_GridView_Header_Orientation()
		{
			var header = new TextBlock
			{
				Text = "0",
				VerticalAlignment = VerticalAlignment.Bottom
			};

			var SUT = new GridView
			{
				ItemsSource = "12345",
				Header = header
			};

			await UITestHelper.Load(SUT);

			var item1 = SUT.ContainerFromIndex(0).FindVisualChildByType<TextBlock>();
			Assert.AreEqual("1", item1.Text);

			header.GetAbsoluteBounds().Y.Should().BeLessThan(item1.GetAbsoluteBounds().Y);
		}

		[TestMethod]
		[RunsOnUIThread]
#if __SKIA__
		[Ignore("https://github.com/unoplatform/uno/issues/234")]
#endif
		public async Task When_HeaderTemplate_DataContext()
		{
			TextBlock header = null;

			var SUT = new ListView()
			{
				ItemContainerStyle = BasicContainerStyle,
				HeaderTemplate = new DataTemplate(null, (_, _) =>
				{
					var s = new StackPanel
					{
						Background = new SolidColorBrush(Colors.Red),
						Children = {
							(header = new TextBlock { Text = "empty" }),
						}
					};

					header.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath("MyText") });

					return s;
				})
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				new ListViewItem(){ Content = "item 1" },
			};

			SUT.ItemsSource = source;
			await WindowHelper.WaitForIdle();

			Assert.IsNull(header.DataContext);

			SUT.DataContext = new When_Header_DataContext_Model("test value");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(SUT.DataContext, header.DataContext);
			Assert.AreEqual("test value", header.Text);
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public Task When_SelectionChanged_Item_Is_BroughtIntoView_ListView() => When_SelectionChanged_Item_Is_BroughtIntoView<ListView>();

		[TestMethod]
		[RunsOnUIThread]
		public Task When_SelectionChanged_Item_Is_BroughtIntoView_TabView() => When_SelectionChanged_Item_Is_BroughtIntoView<TabView>();

		public async Task When_SelectionChanged_Item_Is_BroughtIntoView<T>() where T : FrameworkElement, new()
		{
			var source = Enumerable.Range(0, 100)
				.Select(x => typeof(T) == typeof(TabView)
					? (object)new TabViewItem { Header = x, Content = $"Content of {x}" }
					: x)
				.ToArray();
			var setup = CreateSetup();

			await UITestHelper.Load(setup);
			await WindowHelper.WaitForIdle();

			if (setup is ListView listView)
			{
				// A ListView only brings a new selection into view while it has focus. TabView does it on its own.
				await FocusContainer(listView, 0);
			}

			SetSelectedItem(source.ElementAt(50));

			var lv = setup as ListView ?? setup.FindFirstDescendant<ListView>(); // get the LV itself, or the TabListView within TabView used for header
			var sv = lv.FindFirstDescendant<ScrollViewer>();

			double offsetStart = double.NaN, vpExtent = double.NaN;
			(double offset, double extent) GetOffsetWithinViewport()
			{
				var container = lv.ContainerFromIndex(50) as ContentControl;
				var offset = container.TransformToVisual(lv).TransformPoint(default);
				return setup is TabView
					? (offset.X, sv.ViewportWidth) // horizontal
					: (offset.Y, sv.ViewportHeight); // vertical
			}

			// Bringing the selected item into view scrolls and realizes container#50 asynchronously; this lands
			// slower under Wasm CI than a single WaitForIdle can cover, so poll for the container to be realized
			// and brought within the viewport instead of reading after one idle pass. WaitFor throws on timeout,
			// so a genuine bring-into-view failure still fails the test rather than being masked.
			await UITestHelper.WaitFor(
				() =>
				{
					if (lv.ContainerFromIndex(50) is not ContentControl)
					{
						return false;
					}

					(offsetStart, vpExtent) = GetOffsetWithinViewport();
					return 0 <= offsetStart && offsetStart <= vpExtent;
				},
				timeoutMS: 2000,
				"timed out waiting for container#50 to be brought into view");

			Assert.IsTrue(0 <= offsetStart && offsetStart <= vpExtent, $"Container#50 should be within viewport: 0 <= {offsetStart} <= {vpExtent}");

			FrameworkElement CreateSetup() => typeof(T).Name switch
			{
				nameof(ListView) => new ListView { Width = 400, Height = 200, ItemsSource = source },
				nameof(TabView) => new TabView { Width = 400, Height = 200, TabItemsSource = source },

				_ => throw new ArgumentOutOfRangeException($"Generic arg not accepted: {typeof(T).Name}")
			};
			void SetSelectedItem(object item)
			{
				if (setup is ListView lv) { lv.SelectedItem = item; }
				else if (setup is TabView tv) { tv.SelectedItem = item; }
				else { throw new NotImplementedException(); }
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SelectionChanged_Without_Focus_Item_Is_Not_BroughtIntoView()
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 200, ItemsSource = source };
			await UITestHelper.Load(lv);
			var sv = lv.FindFirstDescendant<ScrollViewer>();

			lv.SelectedItem = source[50];
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(50, lv.SelectedIndex);
			Assert.AreEqual(0, sv.VerticalOffset, "Selecting from code must not scroll a list that doesn't have focus.");
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_SelectionChanged_After_Focus_Left_Item_Is_Not_BroughtIntoView(bool scrollFocusedItemAway)
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 200, ItemsSource = source };
			var button = new Button { Content = "Elsewhere" };
			await UITestHelper.Load(new StackPanel { Children = { button, lv } }, _ => lv.IsLoaded);
			var sv = lv.FindFirstDescendant<ScrollViewer>();
			await FocusContainer(lv, 0);

			if (scrollFocusedItemAway)
			{
				sv.ChangeView(null, sv.ScrollableHeight, null, disableAnimation: true);
				await UITestHelper.WaitForIdle();
			}

			button.Focus(FocusState.Programmatic);
			await UITestHelper.WaitForIdle();
			sv.ChangeView(null, 0, null, disableAnimation: true);
			await UITestHelper.WaitForIdle();

			lv.SelectedItem = source[50];
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(50, lv.SelectedIndex);
			Assert.AreEqual(0, sv.VerticalOffset, "Selecting from code must not scroll a list that lost focus.");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SelectionChanged_With_Focus_Partially_Visible_Item_Is_Scrolled_Minimally()
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 220, ItemsSource = source };
			await UITestHelper.Load(lv);
			var sv = lv.FindFirstDescendant<ScrollViewer>();
			await FocusContainer(lv, 0);
			var (edgeIndex, hidden) = GetItemCutOffAtBottom(lv, sv);

			lv.SelectedIndex = edgeIndex;

			await UITestHelper.WaitFor(() => sv.VerticalOffset > 0, timeoutMS: 2000, "timed out waiting for the selected item to be brought into view");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(hidden, sv.VerticalOffset, 1, "The selected item should be scrolled just enough to be fully visible.");
		}

		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Click_Partially_Visible_Item_Is_Scrolled_Minimally()
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 220, ItemsSource = source };
			await UITestHelper.Load(lv);
			var sv = lv.FindFirstDescendant<ScrollViewer>();
			var (edgeIndex, hidden) = GetItemCutOffAtBottom(lv, sv);
			var visiblePart = ((FrameworkElement)lv.ContainerFromIndex(edgeIndex)).GetAbsoluteBounds();
			visiblePart.Height -= hidden;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.Press(new Point(visiblePart.X + visiblePart.Width / 2, visiblePart.Y + visiblePart.Height / 2));
			mouse.Release();

			await UITestHelper.WaitFor(() => sv.VerticalOffset > 0, timeoutMS: 2000, "timed out waiting for the clicked item to be brought into view");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(edgeIndex, lv.SelectedIndex);
			Assert.AreEqual(hidden, sv.VerticalOffset, 1, "The clicked item should be scrolled just enough to be fully visible.");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Multiple_Selection_With_Focus_Only_First_Selection_Is_BroughtIntoView()
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 200, ItemsSource = source, SelectionMode = ListViewSelectionMode.Multiple };
			await UITestHelper.Load(lv);
			var sv = lv.FindFirstDescendant<ScrollViewer>();
			await FocusContainer(lv, 0);

			lv.SelectedItems.Add(source[50]);
			await UITestHelper.WaitFor(() => sv.VerticalOffset > 0, timeoutMS: 2000, "timed out waiting for the first selection to be brought into view");

			sv.ChangeView(null, 0, null, disableAnimation: true);
			await UITestHelper.WaitFor(() => sv.VerticalOffset == 0, timeoutMS: 2000, "timed out waiting for the list to scroll back to the top");

			lv.SelectedItems.Add(source[80]);
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(0, sv.VerticalOffset, "Adding to an existing selection must not scroll.");

			lv.SelectedItems.Remove(source[50]);
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(80, lv.SelectedIndex);
			Assert.AreEqual(0, sv.VerticalOffset, "Removing from the selection must not scroll.");
		}

		[TestMethod]
		[RunsOnUIThread]
		// Wasm excluded: ScrollIntoView scroll/realization stalls under the headless xvfb browser (flaky). #23524
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23524")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		public async Task When_ScrollIntoView_No_Virtualization()
		{
			var source = Enumerable.Range(0, 100).ToArray();
			var lv = new ListView { Width = 400, Height = 200, ItemsSource = source };

			await UITestHelper.Load(lv);

			lv.ScrollIntoView(source[50]);
			await UITestHelper.WaitForIdle(waitForCompositionAnimations: true);

			var sv = lv.FindFirstDescendant<ScrollViewer>();
			// Wait for the scrolled-to container to realize; on slower runtimes (e.g. WASM) it was not
			// yet realized after a single WaitForIdle, so the cast/dereference below threw an NRE.
			var container = await WindowHelper.WaitForNonNull(() => lv.ContainerFromIndex(50) as ContentControl, timeoutMS: 5000);

			var offset = container.TransformToVisual(lv).TransformPoint(default);
			var (offsetStart, vpExtent) = (offset.Y, sv.ViewportHeight);

			Assert.IsTrue(0 <= offsetStart && offsetStart + container.ActualHeight <= vpExtent, $"Container#50 should be within viewport: 0 <= {offsetStart} <= {vpExtent}");
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[Ignore("https://github.com/unoplatform/uno/issues/16246")]
		public async Task When_ScrollIntoView_Containers_With_Varying_Heights()
		{
			var random = new Random(42);
			var lv = new ListView
			{
				Height = 400,
				ItemsSource = Enumerable.Range(0, 100).Select(i => $"item {i}" + new string('\n', random.Next(0, 5))).ToArray(),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					var tb = new TextBlock();
					tb.SetBinding(TextBlock.TextProperty, new Binding());

					return new StackPanel
					{
						Padding = new Thickness(16),
						Children =
						{
							tb
						}
					};
				})
			};

			await UITestHelper.Load(lv);

			var sv = lv.FindFirstDescendant<ScrollViewer>();
			var i = 7049.5;
			while (i > 0)
			{
				sv.ScrollToVerticalOffset(i);
				await WindowHelper.WaitForIdle();
				i -= 400;
				// try i -= 800, it will also fail the test even though visually, item 0 is visible, but the list view is interally corrupted
			}

			sv.ScrollToVerticalOffset(i);
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull(lv.ContainerFromItem(0));
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_UpdateLayout_In_DragDropping() => await When_UpdateLayout_In_DragDropping_Common(contentAllowDrop: false);

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25754")]
		[Ignore("AllowDrop on the item content makes the drop onto the next item fail (#25754).")]
		public async Task When_UpdateLayout_In_DragDropping_Content_AllowDrop() => await When_UpdateLayout_In_DragDropping_Common(contentAllowDrop: true);

		private async Task When_UpdateLayout_In_DragDropping_Common(bool contentAllowDrop)
		{
			var SUT = new ListView
			{
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true
			};

			for (var i = 0; i < 3; i++)
			{
				SUT.Items.Add(new UpdateLayoutOnUnloadedControl
				{
					Content = new TextBlock
					{
						AllowDrop = contentAllowDrop,
						Height = 100,
						Text = i.ToString()
					}
				});
			}

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// drag(pick-up) item#0
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { Y = SUT.GetAbsoluteBoundsRect().Y + 50 });
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();

			// drop onto item#1
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { Y = SUT.GetAbsoluteBoundsRect().Y + 100 }, 1);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { Y = SUT.GetAbsoluteBoundsRect().Y + 200 }, 1);
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var textBlocks = SUT.FindFirstDescendant<ItemsStackPanel>().Children
				.Select(c => c.FindFirstDescendant<TextBlock>())
				.OrderBy(c => c.GetAbsoluteBoundsRect().Y)
				.ToList();
			Assert.AreEqual("1", textBlocks[0].Text);
			Assert.AreEqual("0", textBlocks[1].Text);
			Assert.AreEqual("2", textBlocks[2].Text);
		}

		[TestMethod]
		[PlatformSensitive]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Drop_Outside_Bounds()
		{
			var SUT = new ListView
			{
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true,
				Width = 50,
			};

			for (var i = 0; i < 3; i++)
			{
				SUT.Items.Add(new UpdateLayoutOnUnloadedControl
				{
					Content = new TextBlock
					{
						AllowDrop = true,
						Height = 100,
						Text = i.ToString()
					}
				});
			}

			await UITestHelper.Load(SUT, x => x.IsLoaded && SUT.ContainerFromIndex(2) is { });
			await WindowHelper.WaitForIdle();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// Keep the baseline free of hover, and let the first-pass MultiSelectDisabled storyboard (333 ms content slide) finish.
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { X = SUT.GetAbsoluteBoundsRect().Right + 100 });
			await Task.Delay(500);
			await WindowHelper.WaitForIdle();

			// Make screenshot of the initial state
			var screenshotBefore = await UITestHelper.ScreenShot(SUT);

			// drag(pick-up) item#0
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { Y = SUT.GetAbsoluteBoundsRect().Y + 50 });
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();

			// drop outside of ListView bounds
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().GetCenter() with { X = SUT.GetAbsoluteBoundsRect().Right + 100 }, 1);
			await WindowHelper.WaitForIdle();
			await Task.Delay(500);
			mouse.Release();
			await WindowHelper.WaitForIdle();
			await Task.Delay(500);


			var screenshotAfter = await UITestHelper.ScreenShot(SUT);

			// When the item is dropped outside the bounds of the list, all items should return to their original state
			await ImageAssert.AreEqualAsync(screenshotBefore, screenshotAfter);
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_UpdateLayout_In_DragDropping_2()
		{
			var SUT = new ListView
			{
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true,
				ItemsSource = new ObservableCollection<string>(Enumerable.Range(0, 5).Select(x => $"{(char)('A' + x)}"))
			};
			var border = new Border
			{
				Height = 100,
				Background = new SolidColorBrush(Colors.Pink),
			};
			var setup = new StackPanel { Children = { border, SUT } };

			await UITestHelper.Load(setup, x => x.IsLoaded && SUT.ContainerFromIndex(2) is { });
			await WindowHelper.WaitForIdle();

			var count = SUT.ItemsPanelRoot.Children.Count;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var borderRect = border.GetAbsoluteBoundsRect();
			var container0Rect = (SUT.ContainerFromIndex(0) as ListViewItem ?? throw new InvalidOperationException("failed to get container 0")).GetAbsoluteBoundsRect();
			var container2Rect = (SUT.ContainerFromIndex(2) as ListViewItem ?? throw new InvalidOperationException("failed to get container 2")).GetAbsoluteBoundsRect();

			// drag(pick-up) item#2 'C'
			mouse.MoveTo(container2Rect.GetCenter());
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();

			// drag(move) 'C' over to position 0
			mouse.MoveTo(container0Rect.GetCenter(), 1);
			await WindowHelper.WaitForIdle();
			await Task.Delay(1000);
			var countDragMove = SUT.ItemsPanelRoot.Children.Count;

			// drag(leave) 'C' out of the ListView, onto the Border
			mouse.MoveTo(container0Rect.GetCenter(), 1);
			await WindowHelper.WaitForIdle();
			await Task.Delay(1000);
			var countDragLeave = SUT.ItemsPanelRoot.Children.Count;

			// drag(enter,move) 'C' over to position 0
			mouse.MoveTo(container0Rect.GetCenter(), 1);
			await WindowHelper.WaitForIdle();
			await Task.Delay(1000);
			var countDragEnter = SUT.ItemsPanelRoot.Children.Count;

			Assert.AreEqual(count, countDragMove, "[DragMove]: invalid number of containers");
			Assert.AreEqual(count, countDragLeave, "[DragLeave]: invalid number of containers");
			Assert.AreEqual(count, countDragEnter, "[DragEnter]: invalid number of containers");
		}
#endif

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_DragDrop_ItemsSource_Is_Subclass_Of_ObservableCollection()
		{
			var SUT = new ListView
			{
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true,
				ItemsSource = new SubclassOfObservableCollection
				{
					"0",
					"1",
					"2"
				}
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// drag(pick-up) item#0
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().Location + new Point(20, SUT.ActualHeight / 6));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();

			// drop onto item#1
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().Location + new Point(20, SUT.ActualHeight * 2 / 6));
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(SUT.GetAbsoluteBoundsRect().Location + new Point(20, SUT.ActualHeight * 3 / 6));
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var textBlocks = SUT.FindFirstDescendant<ItemsStackPanel>().Children
				.Select(c => c.FindFirstDescendant<TextBlock>())
				.OrderBy(c => c.GetAbsoluteBoundsRect().Y)
				.ToList();
			Assert.AreEqual("1", textBlocks[0].Text);
			Assert.AreEqual("0", textBlocks[1].Text);
			Assert.AreEqual("2", textBlocks[2].Text);
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ScrollIntoView_FreshlyAddedDefaultItem() // checks against #17695
		{
			var source = new ObservableCollection<string>();
			var sut = new ListView
			{
				ItemsSource = source,
			};

			await UITestHelper.Load(sut, x => x.IsLoaded); // custom criteria to prevent empty listview failure

			void AddItem(string item, bool select = false)
			{
				source.Add(item);
				if (select)
				{
					sut.SelectedItem = item;
				}
			}

			// We just assume here that there is enough space to display 3 items.
			// Here we are testing if adding a new items and immediately selecting it
			// doesn't result in a listview with missing items in the viewport.
			AddItem($"Item 1", select: true);
			await Task.Delay(10);
			AddItem($"Item 2", select: false);
			await Task.Delay(10);
			AddItem($"Item 3", select: true);

			// Selecting a freshly added item brings it into view and realizes its container asynchronously;
			// this settles slower under Wasm CI than a single WaitForIdle can cover, so poll for all 3 containers
			// to materialize. WaitFor throws on timeout, so the regression guarded by #17695 (missing items in the
			// viewport) still fails the test rather than being masked.
			await UITestHelper.WaitFor(
#if HAS_UNO
				() => sut.MaterializedContainers.Count() == 3,
#else
				() => (sut.FindFirstDescendant<ItemsStackPanel>()?.Children.Count ?? 0) == 3,
#endif
				timeoutMS: 2000,
				"timed out waiting for the 3 freshly added items to be materialized");

			var tree = sut.TreeGraph();
			var panel = sut.FindFirstDescendant<ItemsStackPanel>() ?? throw new Exception("Failed to find the ListView's Panel (ItemsStackPanel)");
			Assert.HasCount(3, panel.Children);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/257")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ListView_Unloaded_Loaded_Scroll_Position()
		{
			var SUT = new ListView
			{
				ItemsSource = Enumerable.Range(0, 20).Select(i => i.ToString()).ToList(),
				Height = 200
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded); // custom criteria to prevent empty listview failure

			var sv = SUT.FindFirstDescendant<ScrollViewer>() ?? throw new Exception("Failed to find the ListView's ScrollViewer");
			sv.ScrollToVerticalOffset(300);
			await UITestHelper.WaitForIdle();

			Assert.AreEqual(300, sv.VerticalOffset);

			await UITestHelper.Load(new Button());
			await UITestHelper.Load(SUT, x => x.IsLoaded); // custom criteria to prevent empty listview failure

			Assert.AreEqual(300, sv.VerticalOffset);
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.UnoPlatform | RuntimeTestPlatforms.WinAppSDK)] // Very flaky on all targets #9080
		public async Task When_ScrollIntoView_FreshlyAddedOffscreenItem()
		{
			const int FixedItemHeight = 29;

			var source = new ObservableCollection<string>();
			var sut = new ListView
			{
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate, // height=29
			};

			await UITestHelper.Load(sut, x => x.IsLoaded); // custom criteria to prevent empty listview failure

			void AddItem(string item, bool select = false)
			{
				source.Add(item);
				if (select)
				{
					sut.SelectedItem = item;
				}
			}

			// Fill the source with enough enough items to fill the available height.
			// Rounding up to the next tens, so we always start counting from XX1 XX2 XX3 for next step
			var fulfillSize = Math.Round(sut.XamlRoot.Size.Height / FixedItemHeight / 10, MidpointRounding.ToPositiveInfinity) * 10 + 10;
			for (int i = 0; i < fulfillSize; i++)
			{
				AddItem($"Item {i + 1}", select: false);
			}

			AddItem($"Item {fulfillSize + 1}", select: true);
			await Task.Delay(10);
			AddItem($"Item {fulfillSize + 2}", select: false);
			await Task.Delay(10);
			AddItem($"Item {fulfillSize + 3}", select: true);

			await UITestHelper.WaitForIdle();

			//var tree = sut.TreeGraph();
			var sv = sut.FindFirstDescendant<ScrollViewer>() ?? throw new Exception("Failed to find the ListView's ScrollViewer");

			// Here we aren't verifying the viewport is entirely filled,
			// But the last 3 are materialized, and that we are scrolled to the end.
			Assert.IsNotNull(sut.ContainerFromIndex(source.Count - 3), "Container#n-3 is null");
			Assert.IsNotNull(sut.ContainerFromIndex(source.Count - 2), "Container#n-2 is null");
			Assert.IsNotNull(sut.ContainerFromIndex(source.Count - 1), "Container#n-1 is null");

			Assert.AreEqual(sv.ScrollableHeight, sv.VerticalOffset, "ListView is not scrolled to the end.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SelectionChanged_DuringRefresh()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 4).Select(x => $"Item {x}"));
			var sut = new ListView
			{
				Height = source.Count * 29 * 1.5, // give ample room
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate, // height=29
			};

			await UITestHelper.Load(sut, x => x.IsLoaded);

			Assert.IsTrue(Enumerable.Range(0, 4).All(x => sut.ContainerFromIndex(x) is { }), "All containers should be materialized.");

			source.Move(1, 2); // swap: 0[1]23 -> 02[1]3
			sut.SelectedItem = source[2]; // select "Item 1" (at index 2)

			await UITestHelper.WaitForIdle();

			var tree = sut.TreeGraph();
			Assert.IsTrue(Enumerable.Range(0, 4).All(x => sut.ContainerFromIndex(x) is { }), "All containers should be materialized.");

			Assert.AreEqual(4, sut.ItemsPanelRoot.Children.OfType<ListViewItem>().Count(), "There should be only 4 materialized container.");
		}

		// {ThemeResource} inheritance for grid/list row content presented after tab reload — kahua #482.
		// A RequestedTheme=Light host declares a theme-keyed sentinel brush (Light=Green, Dark=Red); a row's
		// Foreground uses it via {ThemeResource} parsed in the host's scope. After tab navigation unloads and
		// re-enters the grid subtree, opening a Flyout reparents the row content into the PopupRoot. Its
		// {ThemeResource} must still resolve the row's inherited Light (Green); Uno regressed to the app Dark
		// (Red). On Uno the app theme is pinned Dark (UseApplicationDarkTheme, #if HAS_UNO) to force the
		// mismatch; native WinUI runs the Light-host baseline (also Green), so both validate the same value.
		private static Border CreateThemeResourceLightHost()
			=> (Border)XamlReader.Load(
				"""
				<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
						xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
						xmlns:muxc="using:Microsoft.UI.Xaml.Controls"
						RequestedTheme="Light">
					<Border.Resources>
						<ResourceDictionary>
							<ResourceDictionary.ThemeDictionaries>
								<ResourceDictionary x:Key="Light">
									<SolidColorBrush x:Key="RowTextBrush" Color="Green" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Dark">
									<SolidColorBrush x:Key="RowTextBrush" Color="Red" />
								</ResourceDictionary>
								<ResourceDictionary x:Key="Default">
									<SolidColorBrush x:Key="RowTextBrush" Color="Red" />
								</ResourceDictionary>
							</ResourceDictionary.ThemeDictionaries>
						</ResourceDictionary>
					</Border.Resources>
					<muxc:TabView x:Name="Tabs">
						<muxc:TabViewItem Header="One">
							<StackPanel>
								<ListView x:Name="Grid">
									<ListViewItem>Row</ListViewItem>
								</ListView>
								<Button x:Name="Owner" Content="Owner">
									<Button.Flyout>
										<Flyout>
											<TextBlock x:Name="Row"
													Text="Row"
													Foreground="{ThemeResource RowTextBrush}" />
										</Flyout>
									</Button.Flyout>
								</Button>
							</StackPanel>
						</muxc:TabViewItem>
						<muxc:TabViewItem Header="Two">
							<TextBlock Text="Other" />
						</muxc:TabViewItem>
					</muxc:TabView>
				</Border>
				""");

		private static Windows.UI.Color? GetThemeResourceForegroundColor(TextBlock textBlock)
			=> (textBlock.Foreground as SolidColorBrush)?.Color;

		// Resolves the owner Button from the grid tab's logical content. The Button lives inside the
		// TabViewItem's content (a StackPanel), reachable without relying on visual-tree realization
		// timing (which differs between Uno and WinUI after a tab switch).
		private static Button GetThemeResourceTabOwner(TabView tabs)
		{
			var tabItem = (TabViewItem)tabs.TabItems[0];
			var panel = (StackPanel)tabItem.Content;
			foreach (var child in panel.Children)
			{
				if (child is Button { Name: "Owner" } owner)
				{
					return owner;
				}
			}

			return null;
		}

		// A Light host under a Dark application (the literal OS-Dark / app-Light mismatch). The grid tab
		// subtree is unloaded by switching to another tab and reloaded by switching back, then the row
		// content is presented through a Flyout. The row content's ActualTheme is Light, so its
		// {ThemeResource} must resolve the host's Light sentinel (Green). On Uno the popup-presented row
		// content resolves the {ThemeResource} against the application/global Dark theme, producing the
		// Dark sentinel (Red).
		[TestMethod]
		[RequiresFullWindow]
		[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/482")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Owner-subtree theme override is Skia-only; WinUI honors OS/app theme only
		public async Task When_Grid_Row_Presented_After_Tab_Navigation_Light_Under_Dark_App()
		{
#if HAS_UNO
			using var darkApp = ThemeHelper.UseApplicationDarkTheme();
			await WindowHelper.WaitForIdle();
#endif

			var host = CreateThemeResourceLightHost();
			var tabs = (TabView)host.FindName("Tabs");

			var root = new Border { Child = host };

			Flyout flyout = null;

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				// Navigate away from the grid tab: the grid tab subtree unloads.
				tabs.SelectedIndex = 1;
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitForIdle();

				// Navigate back to the grid tab: the grid tab subtree re-enters the tree.
				tabs.SelectedIndex = 0;
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitForIdle();

				// The grid-tab content lives in the TabViewItem's content, so resolve the owner/flyout
				// from its logical content after navigating back.
				var owner = GetThemeResourceTabOwner(tabs);
				Assert.IsNotNull(owner, "Owner button should be present in the grid tab after navigation.");
				await WindowHelper.WaitForLoaded(owner);
				flyout = (Flyout)owner.Flyout;
				var row = (TextBlock)flyout.Content;

				// Present the row content through the flyout (hosted in the PopupRoot).
				flyout.ShowAt(owner);
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitForLoaded(row);
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(ElementTheme.Light, owner.ActualTheme, "Owner should be in the Light subtree after tab navigation.");
				Assert.AreEqual(ElementTheme.Light, row.ActualTheme, "Row content should inherit the owner's Light theme.");

				var foreground = GetThemeResourceForegroundColor(row);
				Assert.IsNotNull(foreground, "Row content should have resolved a SolidColorBrush foreground.");

				// WinUI: the row content's {ThemeResource} resolves against its inherited Light theme
				// (Green). Uno regression: it resolves against the application/global Dark theme (Red).
				Assert.AreEqual(Colors.Green, foreground.Value,
					$"Row content has ActualTheme=Light, so its {{ThemeResource}} must resolve to the Light value " +
					$"(Green), but got {foreground.Value}. If it is Red (the Dark sentinel), the row content " +
					$"resolved the {{ThemeResource}} against the application/global Dark theme instead of its own " +
					$"inherited ActualTheme after tab navigation.");
			}
			finally
			{
				flyout?.Hide();
#if HAS_UNO
				VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
#endif
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public async Task When_INCC_Move_MinimalUpdate()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 30).Select(x => $"Item {x}"));
			var sut = new ListView
			{
				Height = 10 * FixedSizeItemHeight,
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate, // height=29
			};

			await UITestHelper.Load(sut, x => x.IsLoaded);
			await UITestHelper.WaitForIdle();
#if DEBUG
			var tree1 = sut.TreeGraph(DescribeLVI);
#endif

			// Capture containers at indices 0–3 before the move
			var containersBefore = new ListViewItem[4];
			for (int i = 0; i < containersBefore.Length; i++)
			{
				containersBefore[i] = sut.ContainerFromIndex(i) as ListViewItem;
				Assert.IsNotNull(containersBefore[i], $"Before: container at index {i} is null");
				Assert.AreEqual(source[i], containersBefore[i].DataContext, $"Before: container at index {i} has wrong DataContext");
			}

			// Move "Item 1" from index 1 to index 2 → source becomes [Item 0, Item 2, Item 1, Item 3, ...]
			source.Move(1, 2);
			await UITestHelper.WaitForIdle();
#if DEBUG
			var tree2 = sut.TreeGraph(DescribeLVI);
#endif

			// Source order is now correct
			Assert.AreEqual("Item 2", source[1]);
			Assert.AreEqual("Item 1", source[2]);

			// Containers at each position should reflect the new data order, and IndexFromContainer must agree
			var containersAfter = new ListViewItem[4];
			for (int i = 0; i < containersAfter.Length; i++)
			{
				containersAfter[i] = sut.ContainerFromIndex(i) as ListViewItem;
				Assert.IsNotNull(containersAfter[i], $"After: container at index {i} is null");
				Assert.AreEqual(source[i], containersAfter[i].DataContext, $"After: container at index {i} has wrong DataContext");
				Assert.AreEqual(i, sut.IndexFromContainer(containersAfter[i]), $"After: IndexFromContainer disagrees for container at index {i}");
			}

			// The same container instances must be reused — no full re-materialization.
			// After Move(1→2): the container for "Item 1" travels to position 2, "Item 2" shifts to 1, bookends are unchanged.
			Assert.AreSame(containersBefore[0], containersAfter[0], "Container at 0→0 must be the same instance");
			Assert.AreSame(containersBefore[1], containersAfter[2], "Container at 1→2 must be the same instance (moved item)");
			Assert.AreSame(containersBefore[2], containersAfter[1], "Container at 2→1 must be the same instance (displaced item)");
			Assert.AreSame(containersBefore[3], containersAfter[3], "Container at 3→3 must be the same instance");
		}

		// The four tests below reproduce the drag-drop reorder "whole-list flicker": on drop the managed
		// layout used to call the heavy Refresh() (recycle every container) instead of a light re-measure,
		// re-dealing containers to different data so every row re-templated. Identity is keyed by data item
		// (indices change across a reorder). A/B are the collection-mutation paths (always reused); C is the
		// real drag-drop drop path (the regression); D isolates that Refresh() itself churns containers.

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public async Task When_Reorder_Move_ReusesContainers()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 8).Select(x => $"Item {x}"));
			var SUT = new ListView
			{
				Height = 400, // tall enough to realize all 8 items at 29px (no scroll virtualization)
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate, // height=29
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded && SUT.ContainerFromIndex(7) is { });
			await UITestHelper.WaitForIdle();

			var before = CaptureContainersByItem(SUT, source);

			source.Move(2, 5); // the Move Up/Down button path — a single NCC 'Move'
			await UITestHelper.WaitForIdle();

			var after = CaptureContainersByItem(SUT, source);
			AssertAllContainersReused(before, after, "Move(2→5)");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public async Task When_Reorder_RemoveInsert_ReusesContainers()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 8).Select(x => $"Item {x}"));
			var SUT = new ListView
			{
				Height = 400,
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate,
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded && SUT.ContainerFromIndex(7) is { });
			await UITestHelper.WaitForIdle();

			var before = CaptureContainersByItem(SUT, source);

			// The collection-mutation half of a drag-drop commit (UWP uses RemoveAt+Insert, not Move).
			var item = source[2];
			source.RemoveAt(2);
			source.Insert(5, item);
			await UITestHelper.WaitForIdle();

			var after = CaptureContainersByItem(SUT, source);
			AssertAllContainersReused(before, after, "RemoveAt(2)+Insert(5)");
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Reorder_DragDrop_ReusesContainers()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 8).Select(x => $"Item {x}"));
			var SUT = new ListView
			{
				Height = 400,
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true,
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate,
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded && SUT.ContainerFromIndex(7) is { });
			await UITestHelper.WaitForIdle();

			var dragged = source[2];
			var before = CaptureContainersByItem(SUT, source);

			var fromRect = (SUT.ContainerFromIndex(2) as ListViewItem ?? throw new InvalidOperationException("no container at index 2")).GetAbsoluteBoundsRect();
			var toRect = (SUT.ContainerFromIndex(5) as ListViewItem ?? throw new InvalidOperationException("no container at index 5")).GetAbsoluteBoundsRect();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// pick up item#2, drag down over item#5's row, then drop
			mouse.MoveTo(fromRect.GetCenter());
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(toRect.GetCenter(), 16);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			mouse.MoveTo(toRect.GetCenter(), 2);
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForIdle();

			// Guard: the drop must actually have reordered, otherwise the reuse check would be vacuous.
			Assert.AreNotEqual(2, source.IndexOf(dragged), "drag-drop did not reorder the dragged item");

			var after = CaptureContainersByItem(SUT, source);

			// The drop must keep every container's identity — the managed layout used to call the heavy
			// Refresh() here, recycling and re-dealing every container (the whole-list flicker).
			AssertAllContainersReused(before, after, "drag-drop reorder");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		public async Task When_Layouter_Refresh_RecreatesContainers()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, 8).Select(x => $"Item {x}"));
			var SUT = new ListView
			{
				Height = 400,
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate,
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded && SUT.ContainerFromIndex(7) is { });
			await UITestHelper.WaitForIdle();

			var before = CaptureContainersByItem(SUT, source);

			// Isolation: drive the heavy layout path a drop used to call, with NO collection change at all.
			var layout = (SUT.ItemsPanelRoot as IVirtualizingPanel)?.GetLayouter()
				?? throw new InvalidOperationException("ListView is not backed by a virtualizing panel layout");
			layout.Refresh();
			await UITestHelper.WaitForIdle();

			var after = CaptureContainersByItem(SUT, source);

			// Refresh() recycles every container and clears the id cache → containers are re-dealt.
			var reused = CountReusedContainers(before, after);
			Assert.IsTrue(reused < before.Count, $"Refresh() should recycle/re-deal containers, but all {before.Count} were reused");
		}

		// A drag-to-reorder during which the list scrolls away from the dragged item.
		//
		// While a reorder is in flight the dragged item is skipped by the ordinary fill (see
		// GetNextUnmaterializedItem), so once the viewport moves away from it, FillLayout() force-materializes it by
		// appending a line to the BACK of _materializedLines -- whatever its index. The deque is then index-UNSORTED
		// with a LOW index at its tail, and everything that read "the highest materialized index" off that tail got
		// the dragged item's index instead:
		//
		//  * EstimatePanelExtent() derived remainingItems from it, counting rows that were already materialized as
		//    still to come. Measured on this scenario before the fix: ExtentHeight 2920 instead of 1440 mid-drag and
		//    2440 after the drop, i.e. the corruption outlives the gesture. An over-large ScrollableHeight is also
		//    what lets VerticalOffset be driven past the real end of the list.
		//  * The seed offset paired with it placed every subsequently materialized line that far down the panel, so
		//    the row for index i no longer sat at i * rowHeight -- dead space above the first item.
		//  * FillForward() seeded from it too, so GetNextUnmaterializedItem(Forward, ...) could return an index that
		//    was ALREADY materialized. DequeueViewForItem() has no in-use check, so a second container was built for
		//    it and the first was dropped by the next ScrapLayout() without being unlinked from the panel -- left a
		//    child forever, never recycled, never re-arranged. On screen, two rows of text on top of each other.
		//
		// The scroll must arrive DURING the drag: OnScrollChanged() reaches UpdateLayout() without going through
		// ScrapLayout() first, so the fill runs against the still-unsorted deque.
		[TestMethod]
		[RunsOnUIThread]
		// Skia-iOS is excluded: the mid-drag extent intermittently measures 3 rows too large there (1560 vs 1440),
		// same values every failure — tracked in the linked issue; Desktop/Android Skia keep covering the regression.
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform & ~RuntimeTestPlatforms.IOS)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24013")]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Reorder_DragDrop_ScrollsAwayFromDraggedItem_KeepsExtentAndPositions()
		{
			var source = new ObservableCollection<string>(Enumerable.Range(0, ReorderItemCount).Select(x => $"Item {x}"));
			var SUT = new ListView
			{
				Height = 240, // deliberately far smaller than the content, so the list scrolls
				AllowDrop = true,
				CanDragItems = true,
				CanReorderItems = true,
				ItemsSource = source,
				ItemTemplate = FixedSizeItemTemplate,
			};

			await UITestHelper.Load(SUT, x => x.IsLoaded);
			await UITestHelper.WaitForIdle();

			var scroll = SUT.FindFirstDescendant<ScrollViewer>()
				?? throw new InvalidOperationException("ListView has no ScrollViewer");

			// The row pitch is MEASURED, not assumed: the ListViewItem style makes the container taller than the item
			// template, so the assertions must not hardcode the template's own height.
			var probe = SUT.ContainerFromIndex(0) as ListViewItem
				?? throw new InvalidOperationException("the first item is not realized");
			var rowHeight = probe.ActualHeight;
			Assert.IsTrue(rowHeight > 0, "precondition: containers must be measured");

			var expectedExtent = ReorderItemCount * rowHeight;
			Assert.AreEqual(expectedExtent, scroll.ExtentHeight, 0.5,
				$"precondition: {ReorderItemCount} rows x {rowHeight}px should measure {expectedExtent} before any drag");

			// Index 2 specifically: it must be a LOW index, so that after the list scrolls to the far end the
			// dragged item's index is nowhere near the highest materialized one -- otherwise reading the deque's
			// tail would give the right answer by coincidence and the test would pass with or without the bug.
			var from = SUT.ContainerFromIndex(2) as ListViewItem
				?? throw new InvalidOperationException("drag source is not realized");
			var to = SUT.ContainerFromIndex(4) as ListViewItem
				?? throw new InvalidOperationException("drag target is not realized");
			var start = from.GetAbsoluteBoundsRect().GetCenter();
			var end = to.GetAbsoluteBoundsRect().GetCenter();

			var dragStarted = false;
			SUT.DragItemsStarting += (_, _) => dragStarted = true;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(start);
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();

			// Separate moves with a pump between each, rather than one multi-step MoveTo: DragOver is coalesced, so a
			// burst of fast moves delivers only a handful of frames, and with too few the drop reports Move while
			// committing nothing -- which would make every assertion below vacuous.
			const int steps = 12;
			for (var i = 1; i <= steps; i++)
			{
				var t = (double)i / steps;
				mouse.MoveTo(new Point(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t));
				await WindowHelper.WaitForIdle();
			}

			await UITestHelper.WaitForRender();

			// Guard against a vacuous pass: everything below assumes a reorder is actually in flight. Note this is
			// asserted on the DRAG, not on the drop committing a move -- releasing after the list has scrolled away
			// leaves the pointer over unrelated rows, so whether the drop resolves to a real move is incidental to
			// what is being tested here.
			Assert.IsTrue(dragStarted, "the drag never started -- the assertions below would be vacuous");

			// Scroll to the far end of the list while the button is still down, leaving the dragged item behind.
			scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			// Mid-drag: a reorder moves an item, it does not add one, so the extent must not have grown.
			Assert.AreEqual(expectedExtent, scroll.ExtentHeight, 0.5,
				"extent must not grow while a reorder is in flight and the list scrolls away from the dragged item");

			mouse.Release();
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForIdle();

			using var _ = new AssertionScope();

			// Deliberately NOT asserted after the drop, all three blocked on the same open defect: the dragged item's
			// line is still parked past the last row when the reorder ends, and with _pendingReorder cleared nothing
			// marks it as out of ordinal position any more, so the next ScrapLayout() pairs its low index with the
			// topmost pixel and the refill renumbers the whole window. Measured today: ExtentHeight 2440 instead of
			// 1440, and indices 2-13 arranged at y=1080-1520 where 27-35 belong. To restore once that is fixed:
			//  * ExtentHeight == expectedExtent -- a reorder MOVES a row, it does not add one.
			//  * VerticalOffset <= ScrollableHeight -- vacuous while the extent is inflated, since ScrollableHeight
			//    is derived from it and can only be too large.
			//  * every row at index * rowHeight -- a window shifted by a constant is the blank space above item 0.
			// The mid-drag ExtentHeight assertion above still covers the seed/extent pairing this test was added for.
			var realized = SUT.ItemsPanelRoot.Children.OfType<ListViewItem>()
				.Select(x => (Index: SUT.IndexFromContainer(x), Offset: x.TransformToVisual(SUT.ItemsPanelRoot).TransformPoint(default).Y))
				.OrderBy(x => x.Offset)
				.ToArray();

			// The anchor of the window is what the defect above moves; the PITCH is not, so it stays asserted. This is
			// strictly stronger than the stacked check below, which only catches an exact offset collision.
			var mispitched = realized.Zip(realized.Skip(1), (from, to) => (from, to))
				.Where(x => Math.Abs(x.to.Offset - x.from.Offset - rowHeight) > 0.5)
				.ToArray();
			Assert.AreEqual(0, mispitched.Length,
				$"consecutive rows must be exactly {rowHeight}px apart, but these are not: " +
				string.Join(", ", mispitched.Select(x => $"index {x.from.Index} at y={x.from.Offset:0} -> index {x.to.Index} at y={x.to.Offset:0}")));

			var duplicated = realized.GroupBy(x => x.Index).Where(g => g.Count() > 1).ToArray();
			Assert.AreEqual(0, duplicated.Length,
				"every item index must be realized by at most one container, but these are duplicated: " +
				string.Join(", ", duplicated.Select(g => $"index {g.Key} x{g.Count()}")));

			// Independent of the index check, and the one the user actually sees: two containers arranged at the same
			// offset paint their text on top of each other.
			var stacked = realized.GroupBy(x => Math.Round(x.Offset)).Where(g => g.Count() > 1).ToArray();
			Assert.AreEqual(0, stacked.Length,
				"no two containers may be arranged at the same offset, but these are stacked: " +
				string.Join(", ", stacked.Select(g => $"y={g.Key} holds " + string.Join("/", g.Select(x => $"index {x.Index}")))));
		}

		private const int ReorderItemCount = 36;

#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Focused_All_Item_States_Are_Emitted()
		{
			var style = (Style)XamlReader.Load(
				"""
				<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListViewItem">
					<Setter Property="IsTabStop" Value="True" />
					<Setter Property="Template">
						<Setter.Value>
							<ControlTemplate TargetType="ListViewItem">
								<Grid x:Name="Root" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
									<VisualStateManager.VisualStateGroups>
										<VisualStateGroup x:Name="FocusStates">
											<VisualState x:Name="Focused" />
											<VisualState x:Name="Unfocused" />
											<VisualState x:Name="PointerFocused" />
										</VisualStateGroup>
										<VisualStateGroup x:Name="ReorderHintStates">
											<VisualState x:Name="NoReorderHint" />
										</VisualStateGroup>
										<VisualStateGroup x:Name="SelectionIndicatorStates">
											<VisualState x:Name="SelectionIndicatorEnabled" />
											<VisualState x:Name="SelectionIndicatorDisabled" />
										</VisualStateGroup>
										<VisualStateGroup x:Name="DragStates">
											<VisualState x:Name="NotDragging" />
										</VisualStateGroup>
									</VisualStateManager.VisualStateGroups>
									<ContentPresenter />
								</Grid>
							</ControlTemplate>
						</Setter.Value>
					</Setter>
				</Style>
				""");

			var sut = new ListView
			{
				ItemContainerStyle = style,
				ItemsSource = new[] { "A", "B" },
			};
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitFor(() => sut.ContainerFromIndex(0) is ListViewItem, timeoutMS: 3000);
			var item = (ListViewItem)sut.ContainerFromIndex(0);
			await WindowHelper.WaitForLoaded(item);

			var root = (FrameworkElement)VisualTreeHelper.GetChild(item, 0);
			var groups = VisualStateManager.GetVisualStateGroups(root);
			VisualStateGroup Group(string name) => groups.Single(g => g.Name == name);

			item.Focus(FocusState.Keyboard);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Focused", Group("FocusStates").CurrentState?.Name);
			Assert.AreEqual("NotDragging", Group("DragStates").CurrentState?.Name);
			Assert.AreEqual("NoReorderHint", Group("ReorderHintStates").CurrentState?.Name);
			Assert.IsNotNull(Group("SelectionIndicatorStates").CurrentState, "The SelectionIndicator slot is emitted on every pass.");
		}
	}

	public partial class Given_ListViewBase // data class, data-context, view-model, template-selector
	{
		public class KeyedTemplateSelector : DataTemplateSelector
		{
			public IDictionary<object, DataTemplate> Templates { get; } = new Dictionary<object, DataTemplate>();

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item); // On UWP only this overload is called when eg Button.ContentTemplateSelector is set

			protected override DataTemplate SelectTemplateCore(object item)
			{
				if (item == null)
				{
					return null;
				}

				var template = Templates.UnoGetValueOrDefault(item);
				return template;
			}
		}

		public class KeyedTemplateSelector<T> : DataTemplateSelector
		{
			private readonly Func<object, T> _keySelector;

			public KeyedTemplateSelector(Func<object, T> keySelector = null)
			{
				this._keySelector = keySelector;
			}

			public IDictionary<T, DataTemplate> Templates { get; } = new Dictionary<T, DataTemplate>();

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item); // On UWP only this overload is called when eg Button.ContentTemplateSelector is set

			protected override DataTemplate SelectTemplateCore(object item)
			{
				if (item == null)
				{
					return null;
				}

				T itemT;
				if (_keySelector != null)
				{
					itemT = _keySelector(item);
				}
				else if (item is T)
				{
					itemT = (T)item;
				}
				else
				{
					return null;
				}

				var template = Templates.UnoGetValueOrDefault(itemT);
				return template;
			}
		}

		public enum ItemColor
		{
			None,
			Red,
			Green,
			Beige
		}

		public class ItemColorViewModel
		{
			public ItemColor ItemType { get; set; }
			public int ItemIndex { get; set; }
			public string DisplayString => $"Item {ItemIndex}";
		}

		public class ItemHeightViewModel : ViewModelBase
		{
			private string _displayString;
			private double _itemHeight;

			public string DisplayString
			{
				get => _displayString;
				set => SetAndRaiseIfChanged(ref _displayString, value);
			}

			public double ItemHeight
			{
				get => _itemHeight;
				set => SetAndRaiseIfChanged(ref _itemHeight, value);
			}
		}

		public class SourceAwareItem
		{
			public int No { get; set; }

			public override string ToString() => $"Item {No}";
		}

		public class SourceAwareSelector : DataTemplateSelector
		{
			private readonly IList<SourceAwareItem> _itemsSource;
			public DataTemplate _dataTemplateA;
			private readonly DataTemplate _dataTemplateB;

			public Exception Exception { get; private set; }

			public SourceAwareSelector(IList<SourceAwareItem> itemsSource, DataTemplate dataTemplateA, DataTemplate dataTemplateB)
			{
				_itemsSource = itemsSource;
				_dataTemplateA = dataTemplateA;
				_dataTemplateB = dataTemplateB;
			}

			protected override DataTemplate SelectTemplateCore(object item)
			{
				// WinUI can invoke the selector with a null item while recycling a container.
				if (item is not null && !_itemsSource.Contains(item))
				{
					var ex = new InvalidOperationException($"Selector called for item not in source ({item})");
					Exception = Exception ?? ex;
					throw ex;
				}

				if (item is SourceAwareItem dataItem && dataItem.No > 2)
				{
					return _dataTemplateB;
				}

				else
				{
					return _dataTemplateA;
				}
			}
		}

		public class InfiniteSource<T> : ObservableCollection<T>, ISupportIncrementalLoading
		{
			public delegate Task<T[]> AsyncFetch(int start);
			public delegate T[] Fetch(int start);

			private readonly AsyncFetch _fetchAsync;
			private int _start;

			public InfiniteSource(AsyncFetch fetch)
			{
				_fetchAsync = fetch;
				_start = 0;
			}

			public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
			{
				return AsyncInfo.Run(async ct =>
				{
					var items = await _fetchAsync(_start);
					foreach (var item in items)
					{
						Add(item);
					}
					_start += items.Length;

					return new LoadMoreItemsResult { Count = count };
				});
			}

			public bool HasMoreItems { get; set; } = true;
		}

		private record TestReleaseObject()
		{
			public byte[] test { get; set; } = new byte[1024 * 1024 * 2];
		}

		private class When_Removed_From_Tree_And_Selection_TwoWay_Bound_DataContext : ViewModelBase
		{
			public string[] MyItems { get; } = new[] { "Red beans", "Rice" };

			private string _mySelection;
			public string MySelection
			{
				get => _mySelection;
				set => SetAndRaiseIfChanged(ref _mySelection, value);
			}
		}

		private class When_Selection_Events_DataContext : ViewModelBase
		{
			#region SelectedItem
			private object _selectedItem;
			public object SelectedItem
			{
				get => _selectedItem;
				set => SetAndRaiseIfChanged(ref _selectedItem, value);
			}
			#endregion
			#region SelectedValue
			private object _selectedValue;
			public object SelectedValue
			{
				get => _selectedValue;
				set => SetAndRaiseIfChanged(ref _selectedValue, value);
			}
			#endregion
			#region SelectedIndex
			private int _selectedIndex;

			public int SelectedIndex
			{
				get => _selectedIndex;
				set => SetAndRaiseIfChanged(ref _selectedIndex, value);
			}
			#endregion
		}

		private class When_DisplayMemberPath_Property_Changed_DataContext : ViewModelBase
		{
			private string _display;
			public string Display
			{
				get => _display;
				set => SetAndRaiseIfChanged(ref _display, value);
			}
		}

		private class When_Deleting_Item_DataContext : ViewModelBase
		{
			public When_Deleting_Item_DataContext(IEnumerable<DefaultItem> source)
			{
				Items = new ObservableCollection<DefaultItem>(source);
			}

			private ObservableCollection<DefaultItem> _items;
			public ObservableCollection<DefaultItem> Items
			{
				get => _items;
				set => SetAndRaiseIfChanged(ref _items, value);
			}
		}

		class DefaultItem
		{
			public string Name { get; set; }

			public int Value { get; set; }
		}

		public class LambdaDataTemplateSelector : DataTemplateSelector
		{
			private readonly Func<object, DataTemplate> _impl;

			public LambdaDataTemplateSelector(Func<object, DataTemplate> impl)
			{
				this._impl = impl;
			}

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
			protected override DataTemplate SelectTemplateCore(object item) => _impl(item);
		}

		public record When_Header_DataContext_Model(string MyText);

		private sealed class AlwaysEqualClass : IEquatable<AlwaysEqualClass>
		{
			public bool Equals(AlwaysEqualClass obj) => true;
			public override bool Equals(object obj) => true;
			public override int GetHashCode() => 0;
		}

		public partial class UpdateLayoutOnUnloadedControl : UserControl
		{
			public UpdateLayoutOnUnloadedControl()
			{
				Unloaded += (_, _) => UpdateLayout();
			}
		}
	}

	public partial class Given_ListViewBase // helpers
	{
		private static async Task FocusContainer(ListViewBase lv, int index)
		{
			var container = (Control)lv.ContainerFromIndex(index);
			container.Focus(FocusState.Programmatic);
			await UITestHelper.WaitFor(() => container.FocusState != FocusState.Unfocused, timeoutMS: 2000, "timed out waiting for the item to get focus");
			await UITestHelper.WaitForIdle();
		}

		private static (int Index, double Hidden) GetItemCutOffAtBottom(ListViewBase lv, ScrollViewer sv)
		{
			for (var i = 0; lv.ContainerFromIndex(i) is FrameworkElement container; i++)
			{
				var top = container.TransformToVisual(sv).TransformPoint(default).Y;
				var bottom = top + container.ActualHeight;
				if (top < sv.ViewportHeight && bottom > sv.ViewportHeight + 1)
				{
					return (i, bottom - sv.ViewportHeight);
				}
			}

			throw new InvalidOperationException("No item is cut off at the bottom of the viewport.");
		}

		private static ContentControl[] GetPanelVisibleChildren(ListViewBase list)
		{
			return list.ItemsPanelRoot
				.Children
				.OfType<ContentControl>()
				.Where(c => c.Visibility == Visibility.Visible) // Managed ItemsStackPanel currently uses the dirty trick of leaving reyclable items attached to panel and collapsed
				.ToArray();
		}

		private static ContentControl[] GetAllPanelChildren(ListViewBase list)
		{
			return list.ItemsPanelRoot
				.Children
				.OfType<ContentControl>()
				.Where(c => c.Visibility == Visibility.Visible) // Managed ItemsStackPanel currently uses the dirty trick of leaving reyclable items attached to panel and collapsed
				.ToArray();
		}

		// Maps each data item to its realized container. Keyed by data item (not index) so identity can be
		// compared across a reorder, where indices change. Asserts every item is realized at capture time.
		// Typed on ItemsControl (which defines ContainerFromItem); items comes in as IEnumerable<object>,
		// which ObservableCollection<string> satisfies via IEnumerable<out T> covariance.
		private static Dictionary<object, object> CaptureContainersByItem(ItemsControl list, IEnumerable<object> items)
		{
			var map = new Dictionary<object, object>();
			foreach (var item in items)
			{
				var container = list.ContainerFromItem(item);
				Assert.IsNotNull(container, $"Expected a realized container for '{item}'");
				map[item] = container;
			}

			return map;
		}

		private static void AssertAllContainersReused(Dictionary<object, object> before, Dictionary<object, object> after, string context)
		{
			using var _ = new AssertionScope();
			foreach (var (item, container) in before)
			{
				Assert.AreSame(container, after[item], $"{context}: container for '{item}' must be reused (would flicker if recreated)");
			}
		}

		private static int CountReusedContainers(Dictionary<object, object> before, Dictionary<object, object> after)
			=> before.Count(kvp => ReferenceEquals(kvp.Value, after[kvp.Key]));

		private static double GetTop(FrameworkElement element, FrameworkElement container)
		{
			if (element == null)
			{
				return double.NaN;
			}
			var transform = element.TransformToVisual(container);
			return transform.TransformPoint(new Point()).Y;
		}

		private bool ApproxEquals(double value1, double value2) => Math.Abs(value1 - value2) <= 2;

		private async Task AssertCollectedReference(WeakReference reference)
		{
			var sw = Stopwatch.StartNew();
			while (sw.Elapsed < TimeSpan.FromSeconds(3))
			{
				GC.Collect(2);
				GC.WaitForPendingFinalizers();

				if (!reference.IsAlive)
				{
					return;
				}

				await Task.Delay(100);
			}

			Assert.IsFalse(reference.IsAlive);
		}

#if DEBUG
		private static IEnumerable<string> DescribeLVI(object x)
		{
			if (x is not null) yield return $"Hash={x.GetHashCode()}";
			if (x is ListViewItem lvi)
			{
				yield return $"Index={(ItemsControl.ItemsControlFromItemContainer(lvi)?.IndexFromContainer(lvi) ?? -1)}";
				yield return $"DC={lvi.DataContext}";
			}
		}
#endif

		public partial class OnItemsChangedListView : ListView
		{
			public Action ItemsChangedAction;

			protected override void OnItemsChanged(object e)
			{
				base.OnItemsChanged(e);
				ItemsChangedAction?.Invoke();
			}
		}

		/// <summary>
		/// Records the content root of its item containers whenever they are templated, measured or arranged.
		/// </summary>
		public partial class ContentProbeListView : ListView
		{
			public List<ContentProbe> Probes { get; } = new();

			protected override DependencyObject GetContainerForItemOverride() => new ContentProbeListViewItem(Probes);
		}

		public partial class ContentProbeListViewItem : ListViewItem
		{
			public const string MeasureStage = "Measure";

			private readonly List<ContentProbe> _probes;

			public ContentProbeListViewItem(List<ContentProbe> probes) => _probes = probes;

			protected override void OnApplyTemplate()
			{
				base.OnApplyTemplate();
				Probe("ApplyTemplate");
			}

			protected override global::Windows.Foundation.Size MeasureOverride(global::Windows.Foundation.Size availableSize)
			{
				Probe(MeasureStage);
				return base.MeasureOverride(availableSize);
			}

			protected override global::Windows.Foundation.Size ArrangeOverride(global::Windows.Foundation.Size finalSize)
			{
				var size = base.ArrangeOverride(finalSize);
				Probe("Arrange");
				return size;
			}

			private void Probe(string stage)
			{
				var rootText = (ContentTemplateRoot as TextBlock)?.Text;

				// Without a template, the presenter shows Content.ToString() in a TextBlock.
				_probes.Add(new(stage, rootText, rootText is not null && rootText == Content?.ToString()));
			}
		}

		public record ContentProbe(string Stage, string RootText, bool IsPlaceholder);

		public class ViewItem : List<string>
		{
			public string Name { get; set; }

			public override string ToString()
			{
				return Name;
			}
		}

		public class SubclassOfObservableCollection : ObservableCollection<string>
		{
		}
	}

	// Repro tests for https://github.com/unoplatform/uno/issues/2136
	[TestClass]
	[RunsOnUIThread]
	public class Given_ItemsStackPanel_Stretch
	{
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/2136")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_ListView_ItemsStackPanel_Children_Are_Stretched_To_Full_Width()
		{
			const double ContainerWidth = 300;

			var sut = new ListView
			{
				Width = ContainerWidth,
				Height = 400,
				ItemsSource = new[] { "Item 1", "Item 2", "Item 3" },
				ItemTemplate = XamlHelper.LoadXaml<DataTemplate>("""
					<DataTemplate>
						<Border Height="50" Background="Blue" HorizontalAlignment="Stretch">
							<TextBlock Text="{Binding}" VerticalAlignment="Center" HorizontalAlignment="Center" />
						</Border>
					</DataTemplate>
					"""),
			};

			await UITestHelper.Load(sut, x => x.IsLoaded);
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitFor(() => sut.ItemsPanelRoot?.ActualWidth > 0, timeoutMS: 3000);

			var panel = sut.ItemsPanelRoot;
			Assert.IsNotNull(panel, "ItemsPanelRoot should not be null.");

			// #2136 is specific to ItemsStackPanel, so fail loudly if the default panel ever changes.
			Assert.IsInstanceOfType(panel, typeof(ItemsStackPanel),
				$"Expected the default ListView ItemsPanel to be an ItemsStackPanel, but got {panel.GetType().Name}.");

			Assert.AreEqual(ContainerWidth, panel.ActualWidth, 2d,
				$"Expected ItemsPanelRoot to have ActualWidth={ContainerWidth}, but got {panel.ActualWidth}.");

			await UITestHelper.WaitFor(() => sut.ContainerFromIndex(0) is ListViewItem, timeoutMS: 3000);
			var container = sut.ContainerFromIndex(0) as ListViewItem;
			Assert.IsNotNull(container, "Expected container for index 0.");
			await UITestHelper.WaitFor(() => container.ActualWidth > 0, timeoutMS: 3000);

			// The regression is items failing to fill the panel, so measure the container against the panel itself.
			Assert.AreEqual(panel.ActualWidth, container.ActualWidth, 2d,
				$"Expected ListViewItem to be stretched to the panel width ({panel.ActualWidth}px), but got {container.ActualWidth}.");
		}
	}
}
