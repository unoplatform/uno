using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

#if HAS_UNO
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// An items panel that doesn't generate its own containers gets one GroupItem per group, as on WinUI.
[TestClass]
[RunsOnUIThread]
public class Given_ListViewBase_GroupItems
{
	public sealed class Group : ObservableCollection<string>
	{
		public Group(string key, params string[] items)
			: base(items) => Key = key;

		public string Key { get; }

		public void ReplaceAll(params string[] items)
		{
			Items.Clear();
			foreach (var item in items)
			{
				Items.Add(item);
			}

			OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
		}
	}

	public sealed class ElementGroup : ObservableCollection<ListViewItem>
	{
		public ElementGroup(string key, params string[] items)
			: base(items.Select(item => new ListViewItem { Content = item })) => Key = key;

		public string Key { get; }
	}

	// Keeps the view source alive for the lifetime of the test.
	private CollectionViewSource _source;

	[TestCleanup]
	public void Cleanup() => WindowHelper.WindowContent = null;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_StackPanel_Then_Each_Group_Has_A_Header(bool grid)
	{
		var list = await Load(CreateList(CreateGroups(), grid));

		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
		Assert.AreEqual(2, list.ItemsPanelRoot.Children.OfType<GroupItem>().Count());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Custom_Panel_Then_Each_Group_Is_One_Child(bool grid)
	{
		var list = await Load(CreateList(
			CreateGroups(),
			grid,
			"<local:GroupColumnsPanel xmlns:local='using:Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls' />"));

		Assert.AreEqual(2, list.ItemsPanelRoot.Children.Count);

		var north = Origin(list, "North");
		var east = Origin(list, "East");
		Assert.AreEqual(north.Y, east.Y, 1);
		Assert.IsTrue(east.X > north.X + 50, "The second group should be in the second column.");

		foreach (var item in new[] { "N1", "N2" })
		{
			Assert.IsTrue(Origin(list, item).Y > north.Y, $"{item} should be below its header.");
			Assert.IsTrue(Origin(list, item).X < east.X, $"{item} should be in the column of its header.");
		}

		Assert.IsTrue(Origin(list, "E1").Y > east.Y, "E1 should be below its header.");
		Assert.IsTrue(Origin(list, "E1").X >= east.X, "E1 should be in the column of its header.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_Grouped_Then_Containers_Are_Indexed_Across_Groups()
	{
		var list = await Load(CreateList(CreateGroups()));

		var items = new[] { "N1", "N2", "E1" };
		for (var i = 0; i < items.Length; i++)
		{
			var container = (ListViewItem)list.ContainerFromIndex(i);
			Assert.IsNotNull(container, $"No container for {items[i]}");
			Assert.AreEqual(i, list.IndexFromContainer(container));
			Assert.AreEqual(items[i], list.ItemFromContainer(container));
			Assert.AreSame(container, list.ContainerFromItem(items[i]));
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_Group_Has_Equal_Items_Then_Selection_Stays_On_Its_Position()
	{
		var groups = new ObservableCollection<Group> { new("North", "A", "A"), new("East", "E1") };
		var list = await Load(CreateList(groups));
		list.SelectedIndex = 0;

		groups[0].Insert(0, "A");
		await Idle();
		AssertSelected(list, 1);

		groups[0].RemoveAt(0);
		await Idle();
		AssertSelected(list, 0);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_A_Group_Is_Reset_Then_Other_Groups_Keep_Their_Containers()
	{
		var groups = CreateGroups();
		var list = await Load(CreateList(groups));
		var east = list.ContainerFromIndex(2);

		groups[0].ReplaceAll("N3", "N4", "N5");
		await Idle();

		await AssertTexts(list, "North", "N3", "N4", "N5", "East", "E1");
#if HAS_UNO // WinUI gives the other group a new container.
		Assert.AreSame(east, list.ContainerFromIndex(3));
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI: "Element is already the child of another element".
	public async Task When_Grouping_Is_Toggled_Then_Own_Containers_Keep_Their_Content()
	{
		var groups = new ObservableCollection<ElementGroup> { new("North", "N1"), new("East", "E1") };
		var list = await Load(CreateList(groups));

		list.GroupStyle.Clear();
		await Idle();
		await AssertTexts(list, "N1", "E1");

		list.GroupStyle.Add(CreateGroupStyle());
		await Idle();
		await AssertTexts(list, "North", "N1", "East", "E1");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_GroupStyleSelector_Then_Headers_Use_Its_Style()
	{
		var list = CreateList(CreateGroups());
		list.ItemsSource = null;
		list.GroupStyle.Clear();
		list.GroupStyleSelector = new SingleGroupStyleSelector(CreateGroupStyle());
		list.ItemsSource = _source.View;

		await Load(list);

		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_ListBox_Then_Each_Group_Has_A_Header()
	{
		// The default VirtualizingStackPanel groups by itself, so the panel is replaced to take the GroupItem path.
		var listBox = new ListBox
		{
			Width = 300,
			Height = 500,
			ItemTemplate = Template("<TextBlock Text='{Binding}' />"),
			ItemsPanel = Panel("<StackPanel />"),
		};
		listBox.GroupStyle.Add(CreateGroupStyle());
		_source = new CollectionViewSource { IsSourceGrouped = true, Source = CreateGroups() };
		listBox.ItemsSource = _source.View;

		await Load(listBox);
		listBox.SelectedIndex = 2;
		await Idle();

		await AssertTexts(listBox, "North", "N1", "N2", "East", "E1");
		Assert.IsTrue(((ListBoxItem)listBox.ContainerFromIndex(2)).IsSelected);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_Items_And_Groups_Change_Then_Headers_Follow()
	{
		var groups = CreateGroups();
		var list = await Load(CreateList(groups));
		list.SelectedItem = "E1";
		var selected = list.ContainerFromIndex(2);

		groups[0].Insert(0, "N0");
		await Idle();
		await AssertTexts(list, "North", "N0", "N1", "N2", "East", "E1");
		Assert.AreEqual(3, list.SelectedIndex);
		Assert.AreSame(selected, list.ContainerFromIndex(3));
		Assert.AreEqual(3, list.IndexFromContainer(selected));

		groups[0].Remove("N1");
		await Idle();
		await AssertTexts(list, "North", "N0", "N2", "East", "E1");
		Assert.AreSame(selected, list.ContainerFromIndex(2));
		Assert.AreEqual(2, list.IndexFromContainer(selected));

		groups.Add(new Group("West", "W1"));
		await Idle();
		await AssertTexts(list, "North", "N0", "N2", "East", "E1", "West", "W1");

		groups[2].Add("W2");
		await Idle();
		await AssertTexts(list, "North", "N0", "N2", "East", "E1", "West", "W1", "W2");

		groups.RemoveAt(0);
		await Idle();
		await AssertTexts(list, "East", "E1", "West", "W1", "W2");
		Assert.AreEqual("E1", list.ItemFromContainer(list.ContainerFromIndex(0)));

		groups[1] = new Group("South", "S1");
		await Idle();
		await AssertTexts(list, "East", "E1", "South", "S1");

		groups[0].Clear();
		await Idle();
#if HAS_UNO // WinUI shows no group after an emptied one.
		await AssertTexts(list, "East", "South", "S1");
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI shows no group after a hidden one.
	public async Task When_HidesIfEmpty_Then_Empty_Group_Is_Hidden()
	{
		var groups = new ObservableCollection<Group> { new("North", "N1"), new("Empty"), new("East", "E1") };
		var list = await Load(CreateList(groups, hidesIfEmpty: true));

		await AssertTexts(list, "North", "N1", "East", "E1");

		groups[1].Add("X1");
		await Idle();
		await AssertTexts(list, "North", "N1", "Empty", "X1", "East", "E1");

		groups[1].Clear();
		await Idle();
		await AssertTexts(list, "North", "N1", "East", "E1");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_GroupStyle_Is_Removed_And_Added_Then_Headers_Follow()
	{
		var list = await Load(CreateList(CreateGroups()));

		list.GroupStyle.Clear();
		await Idle();
		await AssertTexts(list, "N1", "N2", "E1");
		Assert.IsFalse(Descendants(list).OfType<GroupItem>().Any());
		Assert.AreEqual("E1", list.ItemFromContainer(list.ContainerFromIndex(2)));

		list.GroupStyle.Add(CreateGroupStyle());
		await Idle();
		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
		Assert.AreEqual("E1", list.ItemFromContainer(list.ContainerFromIndex(2)));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_Source_Stops_Being_Grouped_Then_Headers_Are_Removed()
	{
		var list = await Load(CreateList(CreateGroups()));

		list.ItemsSource = new[] { "A", "B" };
		await Idle();
		await AssertTexts(list, "A", "B");
		Assert.IsFalse(Descendants(list).OfType<GroupItem>().Any());

		list.ItemsSource = _source.View;
		await Idle();
		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_ItemsPanel_Is_Changed_Then_Headers_Remain()
	{
		var list = await Load(CreateList(CreateGroups()));

		list.ItemsPanel = Panel("<ItemsStackPanel />");
		await Idle();
		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
		Assert.IsFalse(Descendants(list).OfType<GroupItem>().Any());

		list.ItemsPanel = Panel("<StackPanel />");
		await Idle();
		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
		Assert.AreEqual(2, list.ItemsPanelRoot.Children.OfType<GroupItem>().Count());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_ItemTemplate_Is_Changed_Then_Containers_Use_It()
	{
		var list = await Load(CreateList(CreateGroups()));

		list.ItemTemplate = Template("<TextBlock Text='{Binding}' Tag='new' />");
		await Idle();

		await AssertTexts(list, "North", "N1", "N2", "East", "E1");
		Assert.AreEqual(3, Descendants(list).OfType<TextBlock>().Count(t => "new".Equals(t.Tag)));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI doesn't show the moved element.
	public async Task When_Items_Are_Their_Own_Containers_Then_They_Move_Between_Groups()
	{
		var groups = new ObservableCollection<ElementGroup> { new("North", "N1", "N2"), new("East", "E1") };
		var list = await Load(CreateList(groups));
		await AssertTexts(list, "North", "N1", "N2", "East", "E1");

		var item = groups[0][1];
		groups[0].Remove(item);
		groups[1].Add(item);
		await Idle();

		await AssertTexts(list, "North", "N1", "East", "E1", "N2");
		Assert.AreSame(item, list.ContainerFromIndex(2));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_ItemsControl_Then_Each_Group_Has_A_Header()
	{
		var control = new ItemsControl { ItemTemplate = Template("<TextBlock Text='{Binding}' />") };
		control.GroupStyle.Add(CreateGroupStyle());
		_source = new CollectionViewSource { IsSourceGrouped = true, Source = CreateGroups() };
		control.ItemsSource = _source.View;

		await Load(control);

		await AssertTexts(control, "North", "N1", "N2", "East", "E1");
		Assert.AreEqual("E1", ((ContentPresenter)control.ContainerFromIndex(2)).Content);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Down_Key_On_Last_Item_Of_Group_Then_Next_Group_Is_Focused()
	{
		var list = await Load(CreateList(CreateGroups()));
		list.SelectedIndex = 1;
		await FocusManager.TryFocusAsync(list.ContainerFromIndex(1), FocusState.Keyboard);

		await KeyboardHelper.Down();
		await Idle();
		Assert.AreSame(list.ContainerFromIndex(2), FocusManager.GetFocusedElement(list.XamlRoot));
		Assert.AreEqual(2, list.SelectedIndex);

		await KeyboardHelper.Up();
		await Idle();
		Assert.AreSame(list.ContainerFromIndex(1), FocusManager.GetFocusedElement(list.XamlRoot));
		Assert.AreEqual(1, list.SelectedIndex);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Item_Of_Another_Group_Is_Tapped_Then_It_Is_Selected(bool grouped)
	{
#if HAS_UNO
		var list = CreateList(CreateGroups());
		if (!grouped)
		{
			list.ItemsSource = new[] { "N1", "N2", "E1" };
		}

		await Load(list);
		list.SelectedIndex = 0;
		object clicked = null;
		list.IsItemClickEnabled = true;
		list.ItemClick += (_, e) => clicked = e.ClickedItem;

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.Press(((FrameworkElement)list.ContainerFromIndex(2)).GetAbsoluteBounds().GetCenter());
		mouse.Release();
		await Idle();

		Assert.AreEqual("E1", clicked);
		Assert.AreEqual(2, list.SelectedIndex);
		Assert.IsTrue(((ListViewItem)list.ContainerFromIndex(2)).IsSelected);
		Assert.IsFalse(((ListViewItem)list.ContainerFromIndex(0)).IsSelected);
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27584")]
	public async Task When_Automation_Then_Each_Group_Exposes_Its_Header_And_Items()
	{
		var list = await Load(CreateList(CreateGroups()));

		var groups = FrameworkElementAutomationPeer.CreatePeerForElement(list)
			.GetChildren()
			.Where(peer => peer.GetAutomationControlType() == AutomationControlType.Group)
			.ToArray();

		Assert.AreEqual(2, groups.Length);
		CollectionAssert.AreEqual(new[] { "North", "N1", "N2" }, groups[0].GetChildren().Select(peer => peer.GetName()).ToArray());
		CollectionAssert.AreEqual(new[] { "East", "E1" }, groups[1].GetChildren().Select(peer => peer.GetName()).ToArray());
	}

	private sealed partial class SingleGroupStyleSelector(GroupStyle style) : GroupStyleSelector
	{
		protected override GroupStyle SelectGroupStyleCore(object group, uint level) => style;
	}

	private static void AssertSelected(ListViewBase list, int index)
	{
		var selected = Enumerable.Range(0, list.Items.Count)
			.Where(i => ((SelectorItem)list.ContainerFromIndex(i)).IsSelected)
			.ToArray();

		Assert.AreEqual(index, list.SelectedIndex);
		CollectionAssert.AreEqual(new[] { index }, selected, $"Selected: {string.Join(", ", selected)}");
	}

	private static ObservableCollection<Group> CreateGroups() => new()
	{
		new Group("North", "N1", "N2"),
		new Group("East", "E1"),
	};

	private static DataTemplate Template(string xaml) => (DataTemplate)XamlReader.Load(
		$"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{xaml}</DataTemplate>");

	private static ItemsPanelTemplate Panel(string xaml) => (ItemsPanelTemplate)XamlReader.Load(
		$"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{xaml}</ItemsPanelTemplate>");

	private static GroupStyle CreateGroupStyle(bool hidesIfEmpty = false) => new()
	{
		HidesIfEmpty = hidesIfEmpty,
		HeaderTemplate = Template("<TextBlock Text='{Binding Key}' />"),
	};

	private ListViewBase CreateList(object groups, bool grid = false, string panel = "<StackPanel />", bool hidesIfEmpty = false)
	{
		ListViewBase list = grid ? new GridView() : new ListView();
		list.Width = 300;
		list.Height = 500;
		list.ItemTemplate = Template("<TextBlock Text='{Binding}' />");
		list.ItemsPanel = Panel(panel);
		list.GroupStyle.Add(CreateGroupStyle(hidesIfEmpty));
		_source = new CollectionViewSource { IsSourceGrouped = true, Source = groups };
		list.ItemsSource = _source.View;
		return list;
	}

	private static async Task<T> Load<T>(T control)
		where T : FrameworkElement
	{
		WindowHelper.WindowContent = control;
		await WindowHelper.WaitForLoaded(control);
		await Idle();
		return control;
	}

	// The containers of a group are created once the template of its GroupItem is applied, a layout pass later.
	private static async Task Idle()
	{
		await WindowHelper.WaitForIdle();
		await WindowHelper.WaitForIdle();
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			yield return child;

			foreach (var descendant in Descendants(child))
			{
				yield return descendant;
			}
		}
	}

	private static bool IsShown(DependencyObject element, DependencyObject root)
	{
		for (var current = element; current is not null && current != root; current = VisualTreeHelper.GetParent(current))
		{
			if (current is UIElement { Visibility: Visibility.Collapsed })
			{
				return false;
			}
		}

		return true;
	}

	private static Point Origin(FrameworkElement root, TextBlock textBlock) => textBlock.TransformToVisual(root).TransformPoint(default);

	private static Point Origin(FrameworkElement root, string text) =>
		Origin(root, Descendants(root).OfType<TextBlock>().Single(t => t.Text == text));

	// Waits for them: WinUI shows a group's changes some frames after it is idle.
	private static async Task AssertTexts(FrameworkElement root, params string[] expected)
	{
		for (var attempt = 0; attempt < 40 && !Texts(root).SequenceEqual(expected); attempt++)
		{
			await Task.Delay(50);
		}

		var actual = Texts(root);
		CollectionAssert.AreEqual(expected, actual, $"Expected: {string.Join(", ", expected)}. Shown: {string.Join(", ", actual)}");
	}

	// The texts shown by the control, from top to bottom.
	private static string[] Texts(FrameworkElement root) => Descendants(root)
		.OfType<TextBlock>()
		.Where(t => t.Text.Length > 0 && IsShown(t, root))
		.OrderBy(t => Origin(root, t).Y)
		.Select(t => t.Text)
		.ToArray();
}

// Stacks its children in two columns, each one below the shorter column, as CommunityToolkit's StaggeredPanel does.
[Bindable] // For XamlReader to find it on WinAppSDK.
public sealed partial class GroupColumnsPanel : Panel
{
	protected override Size MeasureOverride(Size availableSize)
	{
		var heights = new double[2];
		foreach (var child in Children)
		{
			child.Measure(new Size(availableSize.Width / 2, double.PositiveInfinity));
			heights[heights[0] <= heights[1] ? 0 : 1] += child.DesiredSize.Height;
		}

		return new Size(availableSize.Width, Math.Max(heights[0], heights[1]));
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		var heights = new double[2];
		foreach (var child in Children)
		{
			var column = heights[0] <= heights[1] ? 0 : 1;
			child.Arrange(new Rect(column * finalSize.Width / 2, heights[column], finalSize.Width / 2, child.DesiredSize.Height));
			heights[column] += child.DesiredSize.Height;
		}

		return finalSize;
	}
}
