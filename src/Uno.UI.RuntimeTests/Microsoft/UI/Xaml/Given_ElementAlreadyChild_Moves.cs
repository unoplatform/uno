using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;
#if HAS_UNO
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
#endif

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// An element has one parent, but an app moves one by taking it out and putting it back (or by setting it again, or by
// giving a list the same elements again). Each move below is accepted wherever WinUI accepts it (measured natively), and
// the element is then listed once, at its new place, and shown.
// Not covered: Hub (not implemented in Uno), SwipeItems (a SwipeItem is not an element), and a BreadcrumbBar of element
// items (moving one crashes WinUI itself with an unhandled COMException 0x800F1000).
[TestClass]
[RunsOnUIThread]
public class Given_ElementAlreadyChild_Moves
{
	// The moves WinUI itself rejects (measured, RULES.md): setting a shown item of an ItemCollection, or a panel's child,
	// to itself. Uno either rejects them the same way, before anything changes, or accepts them.
	private static readonly HashSet<string> _rejectedByWinUI = new()
	{
		"ItemsControl.Items/SetToItself",
		"ListView.Items(ListViewItem)/SetToItself",
		"ListView.Items(Border)/SetToItself",
		"ListView(StackPanel).Items(ListViewItem)/SetToItself",
		"ListView(StackPanel).Items(Border)/SetToItself",
		"GridView.Items(GridViewItem)/SetToItself",
		"ListBox(StackPanel).Items(ListBoxItem)/SetToItself",
		"FlipView.Items/SetToItself",
		"Pivot.Items/SetToItself",
		"CommandBar.PrimaryCommands/SetToItself",
		"StackPanel.Children/SetToItself",
		"Grid.Children/SetToItself",
		"RelativePanel.Children/SetToItself",
		"Canvas.Children/SetToItself",
	};

	// The content properties WinUI rejects the element on again (measured): the TabView's presenter still shows the
	// selected tab's old content when the tab gets it back.
	private static readonly HashSet<string> _contentRejectedByWinUI = new()
	{
		"TabViewItem.Content/NullThenSame",
	};

	private sealed class Surface
	{
		public FrameworkElement Root = null!;
		public object[] Items = null!;
		public Func<int> Count = null!;
		public Func<int, object> Get = null!;
		public Action<int, object> Set = null!;
		public Action<int, object> Insert = null!;
		public Action<int> RemoveAt = null!;
		public Func<object, bool> Remove = null!;
		public Action<object> Add = null!;
		public Action Clear = null!;
		public Action<int, int>? Move;
		public Action<IEnumerable>? SetItemsSource;
		public Func<object, FrameworkElement>? ShownElement = item => (FrameworkElement)item;
		public Func<object, Task>? Reveal;
		public Func<Task>? Conceal;
		public bool InPopup;

		public object[] Snapshot() => Enumerable.Range(0, Count()).Select(Get).ToArray();
	}

	private static Surface Of<T>(FrameworkElement root, IList<T> list, Func<int, T> create, Action<int, int>? move = null)
		where T : class
	{
		var items = Enumerable.Range(0, 3).Select(create).ToArray();
		foreach (var item in items)
		{
			list.Add(item);
		}

		return new Surface
		{
			Root = root,
			Items = items,
			Count = () => list.Count,
			Get = i => list[i],
			Set = (i, v) => list[i] = (T)v,
			Insert = (i, v) => list.Insert(i, (T)v),
			RemoveAt = list.RemoveAt,
			Remove = v => list.Remove((T)v),
			Add = v => list.Add((T)v),
			Clear = list.Clear,
			Move = move,
		};
	}

	// The control shows its ItemsSource, an ObservableCollection the moves go through.
	private static Surface OfItemsSource(FrameworkElement root, Action<IEnumerable> setItemsSource, Func<int, object> create)
	{
		var source = new ObservableCollection<object>();
		var surface = Of(root, source, create, (from, to) => source.Move(from, to));
		surface.SetItemsSource = setItemsSource;
		setItemsSource(source);
		return surface;
	}

	private static Border B(int i) => new Border { Name = "B" + i, Width = 20, Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };

	private static ItemsPanelTemplate StackPanelTemplate()
		=> (ItemsPanelTemplate)XamlReader.Load(
			"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><StackPanel /></ItemsPanelTemplate>");

	private static Surface Create(string name)
	{
		switch (name)
		{
			case "ItemsControl.Items":
				{
					var c = new ItemsControl();
					return Of(c, c.Items, i => (object)B(i));
				}
			case "ItemsControl.ItemsSource":
				{
					var c = new ItemsControl();
					return OfItemsSource(c, s => c.ItemsSource = s, i => B(i));
				}
			case "ListView.Items(ListViewItem)":
				{
					var c = new ListView();
					return Of(c, c.Items, i => (object)new ListViewItem { Content = "Item " + i });
				}
			case "ListView.Items(Border)":
				{
					var c = new ListView();
					var s = Of(c, c.Items, i => (object)B(i));
					return s;
				}
			case "ListView.ItemsSource(ListViewItem)":
				{
					var c = new ListView();
					return OfItemsSource(c, s => c.ItemsSource = s, i => new ListViewItem { Content = "Item " + i });
				}
			case "ListView.ItemsSource(Border)":
				{
					var c = new ListView();
					return OfItemsSource(c, s => c.ItemsSource = s, i => B(i));
				}
			case "ListView(StackPanel).Items(ListViewItem)":
				{
					var c = new ListView { ItemsPanel = StackPanelTemplate() };
					return Of(c, c.Items, i => (object)new ListViewItem { Content = "Item " + i });
				}
			case "ListView(StackPanel).Items(Border)":
				{
					var c = new ListView { ItemsPanel = StackPanelTemplate() };
					return Of(c, c.Items, i => (object)B(i));
				}
			case "GridView.Items(GridViewItem)":
				{
					var c = new GridView();
					return Of(c, c.Items, i => (object)new GridViewItem { Content = "Item " + i });
				}
			case "ListBox(StackPanel).Items(ListBoxItem)":
				{
					// Uno has no VirtualizingStackPanel, ListBox's default panel.
					var c = new ListBox { ItemsPanel = StackPanelTemplate() };
					return Of(c, c.Items, i => (object)new ListBoxItem { Content = "Item " + i });
				}
			case "ComboBox.Items(ComboBoxItem)":
				{
					var c = new ComboBox();
					var s = Of(c, c.Items, i => (object)new ComboBoxItem { Content = "Item " + i });
					s.InPopup = true;
					s.Reveal = async _ =>
					{
						c.IsDropDownOpen = true;
						await WindowHelper.WaitForIdle();
					};
					s.Conceal = async () =>
					{
						c.IsDropDownOpen = false;
						await WindowHelper.WaitForIdle();
					};
					return s;
				}
			case "FlipView.Items":
				{
					var c = new FlipView { Width = 100, Height = 100 };
					var s = Of(c, c.Items, i => (object)B(i));
					s.Reveal = async item =>
					{
						c.SelectedItem = item;
						await WindowHelper.WaitForIdle();
					};
					return s;
				}
			case "Pivot.Items":
				{
					var c = new Pivot();
					var s = Of(c, c.Items, i => (object)new PivotItem { Header = "H" + i, Content = "Item " + i });
					s.Reveal = async item =>
					{
						c.SelectedItem = item;
						await WindowHelper.WaitForIdle();
					};
					return s;
				}
			case "TabView.TabItems":
				{
					var c = new TabView();
					return Of(c, c.TabItems, i => (object)new TabViewItem { Header = "Tab " + i, Content = "Item " + i });
				}
			case "NavigationView.MenuItems":
				{
					var c = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsPaneOpen = true };
					return Of(c, c.MenuItems, i => (object)new NavigationViewItem { Content = "Item " + i });
				}
			case "NavigationView.FooterMenuItems":
				{
					var c = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsPaneOpen = true, IsSettingsVisible = false };
					return Of(c, c.FooterMenuItems, i => (object)new NavigationViewItem { Content = "Item " + i });
				}
			case "CommandBar.PrimaryCommands":
				{
					var c = new CommandBar();
					return Of(c, c.PrimaryCommands, i => (ICommandBarElement)new AppBarButton { Label = "Item " + i });
				}
			case "CommandBar.SecondaryCommands":
				{
					var c = new CommandBar();
					var s = Of(c, c.SecondaryCommands, i => (ICommandBarElement)new AppBarButton { Label = "Item " + i });
					s.InPopup = true;
					s.Reveal = async _ =>
					{
						c.IsOpen = true;
						await WindowHelper.WaitForIdle();
					};
					s.Conceal = async () =>
					{
						c.IsOpen = false;
						await WindowHelper.WaitForIdle();
					};
					return s;
				}
			case "MenuBar.Items":
				{
					var c = new MenuBar();
					return Of(c, c.Items, i => new MenuBarItem { Title = "Item " + i });
				}
			case "MenuFlyout.Items":
				{
					var flyout = new MenuFlyout();
					var c = new Button { Content = "Menu" };
					var s = Of(c, flyout.Items, i => (MenuFlyoutItemBase)new MenuFlyoutItem { Text = "Item " + i });
					s.InPopup = true;
					s.Reveal = async _ =>
					{
						flyout.ShowAt(c);
						await WindowHelper.WaitForIdle();
					};
					s.Conceal = async () =>
					{
						flyout.Hide();
						await WindowHelper.WaitForIdle();
					};
					return s;
				}
			case "TreeView.RootNodes":
				{
					var c = new TreeView();
					var s = Of(c, c.RootNodes, i => new TreeViewNode { Content = B(i) });
					// A node's element Content isn't shown by the default TreeViewItem template, on WinUI either (measured).
					s.ShownElement = null;
					return s;
				}
			case "SelectorBar.Items":
				{
					var c = new SelectorBar();
					return Of(c, c.Items, i => new SelectorBarItem { Text = "Item " + i });
				}
			case "RadioButtons.Items":
				{
					var c = new RadioButtons();
					return Of(c, c.Items, i => (object)new RadioButton { Content = "Item " + i });
				}
			case "ItemsRepeater.ItemsSource":
				{
					var c = new ItemsRepeater();
					return OfItemsSource(c, s => c.ItemsSource = s, i => B(i));
				}
			case "StackPanel.Children":
				return OfPanel(new StackPanel());
			case "Grid.Children":
				return OfPanel(new Grid());
			case "RelativePanel.Children":
				return OfPanel(new RelativePanel());
			case "Canvas.Children":
				return OfPanel(new Canvas { Width = 100, Height = 100 });
			default:
				throw new ArgumentException(name);
		}

		static Surface OfPanel(Panel panel)
			=> Of(panel, panel.Children, i => (UIElement)B(i), (from, to) => panel.Children.Move((uint)from, (uint)to));
	}

	private static readonly string[] _surfaces =
	{
		"ItemsControl.Items",
		"ItemsControl.ItemsSource",
		"ListView.Items(ListViewItem)",
		"ListView.Items(Border)",
		"ListView.ItemsSource(ListViewItem)",
		"ListView.ItemsSource(Border)",
		"ListView(StackPanel).Items(ListViewItem)",
		"ListView(StackPanel).Items(Border)",
		"GridView.Items(GridViewItem)",
		"ListBox(StackPanel).Items(ListBoxItem)",
		"ComboBox.Items(ComboBoxItem)",
		"FlipView.Items",
		"Pivot.Items",
		"TabView.TabItems",
		"NavigationView.MenuItems",
		"NavigationView.FooterMenuItems",
		"CommandBar.PrimaryCommands",
		"CommandBar.SecondaryCommands",
		"MenuBar.Items",
		"MenuFlyout.Items",
		"TreeView.RootNodes",
		"SelectorBar.Items",
		"RadioButtons.Items",
		"ItemsRepeater.ItemsSource",
		"StackPanel.Children",
		"Grid.Children",
		"RelativePanel.Children",
		"Canvas.Children",
	};

	public static IEnumerable<object[]> GetCollectionMoves()
	{
		foreach (var surface in _surfaces)
		{
			var hasMove = surface.EndsWith("ItemsSource", StringComparison.Ordinal) || surface.EndsWith(".Children", StringComparison.Ordinal);
			foreach (var op in new[] { "RemoveAtThenInsert", "RemoveThenAdd", "Move", "SetToItself", "ClearThenAddAgain", "SameItemsInNewItemsSource" })
			{
				if ((op == "Move" && !hasMove) || (op == "SameItemsInNewItemsSource" && !surface.EndsWith("ItemsSource", StringComparison.Ordinal)))
				{
					continue;
				}

				yield return new object[] { surface, op };
			}
		}
	}

	[TestMethod]
	[DynamicData(nameof(GetCollectionMoves))]
	public async Task When_A_Collection_Moves_An_Element(string surfaceName, string op)
	{
		var surface = Create(surfaceName);
		var root = new StackPanel { Children = { surface.Root } };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root);
		await WindowHelper.WaitForIdle();

		var items = surface.Items;
		var expected = items.ToList();
		Action move;
		switch (op)
		{
			case "RemoveAtThenInsert":
				// A tab dragged to the front: TabView reorders this way.
				move = () =>
				{
					surface.RemoveAt(2);
					surface.Insert(0, items[2]);
				};
				expected = new List<object> { items[2], items[0], items[1] };
				break;
			case "RemoveThenAdd":
				move = () =>
				{
					surface.Remove(items[0]);
					surface.Add(items[0]);
				};
				expected = new List<object> { items[1], items[2], items[0] };
				break;
			case "Move":
				move = () => surface.Move!(2, 0);
				expected = new List<object> { items[2], items[0], items[1] };
				break;
			case "SetToItself":
				move = () => surface.Set(1, surface.Get(1));
				break;
			case "ClearThenAddAgain":
				move = () =>
				{
					surface.Clear();
					foreach (var item in items)
					{
						surface.Add(item);
					}
				};
				break;
			case "SameItemsInNewItemsSource":
				move = () => surface.SetItemsSource!(new ObservableCollection<object>(items));
				break;
			default:
				throw new ArgumentException(op);
		}

		var row = surfaceName + "/" + op;
		try
		{
			move();
		}
		catch (Exception e) when (_rejectedByWinUI.Contains(row))
		{
			// Rejected before anything changed, as on WinUI.
			CollectionAssert.AreEqual(items, surface.Snapshot(), $"{row}: the rejected move changed the collection ({e.GetType().Name})");
			return;
		}
		catch (Exception e)
		{
			Assert.Fail($"{row}: threw {e.GetType().Name} 0x{e.HResult:X8}: {e.Message}");
		}

		await WindowHelper.WaitForIdle();
		CollectionAssert.AreEqual(expected, surface.Snapshot(), $"{row}: the collection after the move");

		foreach (var item in expected)
		{
			if (surface.Reveal is { } reveal)
			{
				await reveal(item);
			}

			if (surface.ShownElement is not { } shownElement)
			{
				break;
			}

			var shown = shownElement(item);
			try
			{
				await WindowHelper.WaitFor(
					() => shown.IsLoaded && shown.ActualWidth > 0 && shown.ActualHeight > 0,
					timeoutMS: 3000,
					message: $"{row}: item {Array.IndexOf(items, item)} is not shown (loaded, with a size) after the move");
				if (!surface.InPopup)
				{
					Assert.IsTrue(IsDescendantOf(shown, surface.Root), $"{row}: item {Array.IndexOf(items, item)} is not shown in its control");
				}
			}
			finally
			{
				if (surface.Conceal is { } conceal)
				{
					await conceal();
				}
			}
		}
	}

	private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
	{
		for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
		{
			if (parent == ancestor)
			{
				return true;
			}
		}

		return false;
	}

	private sealed class ContentSurface
	{
		public FrameworkElement Root = null!;
		public Func<object?> Get = null!;
		public Action<object?> Set = null!;
		public Func<Task>? Reveal;
		public bool InPopup;
	}

	private static ContentSurface CreateContent(string name, UIElement x)
	{
		switch (name)
		{
			case "Border.Child":
				{
					var c = new Border { Child = x };
					return new() { Root = c, Get = () => c.Child, Set = v => c.Child = (UIElement?)v };
				}
			case "ContentControl.Content":
				{
					var c = new ContentControl { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "Button.Content":
				{
					var c = new Button { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "ContentPresenter.Content":
				{
					var c = new ContentPresenter { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "UserControl.Content":
				{
					var c = new UserControl { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = (UIElement)v! };
				}
			case "ScrollViewer.Content":
				{
					var c = new ScrollViewer { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "Viewbox.Child":
				{
					var c = new Viewbox { Child = x, Width = 50, Height = 50 };
					return new() { Root = c, Get = () => c.Child, Set = v => c.Child = (UIElement?)v };
				}
			case "Frame.Content":
				{
					var c = new Frame { Content = x };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "Popup.Child":
				{
					var popup = new Popup { Child = x };
					var c = new Border { Width = 10, Height = 10 };
					return new()
					{
						Root = c,
						Get = () => popup.Child,
						Set = v => popup.Child = (UIElement?)v,
						InPopup = true,
						Reveal = async () =>
						{
							popup.XamlRoot = c.XamlRoot;
							popup.IsOpen = true;
							await WindowHelper.WaitForIdle();
						},
					};
				}
			case "SplitView.Content":
				{
					var c = new SplitView { Content = x, Width = 200, Height = 100 };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = (UIElement)v! };
				}
			case "SplitView.Pane":
				{
					var c = new SplitView { Pane = x, IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline, Width = 400, Height = 100 };
					return new() { Root = c, Get = () => c.Pane, Set = v => c.Pane = (UIElement)v! };
				}
			case "Expander.Header":
				{
					var c = new Expander { Header = x };
					return new() { Root = c, Get = () => c.Header, Set = v => c.Header = v };
				}
			case "Expander.Content":
				{
					var c = new Expander { Content = x, IsExpanded = true };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "NavigationView.Content":
				{
					var c = new NavigationView { Content = x, Width = 400, Height = 200 };
					return new() { Root = c, Get = () => c.Content, Set = v => c.Content = v };
				}
			case "TabViewItem.Content":
				{
					var item = new TabViewItem { Header = "Tab", Content = x };
					var c = new TabView { TabItems = { item }, Width = 400, Height = 200 };
					return new() { Root = c, Get = () => item.Content, Set = v => item.Content = v };
				}
			default:
				throw new ArgumentException(name);
		}
	}

	public static IEnumerable<object[]> GetContentMoves()
	{
		foreach (var surface in new[]
		{
			"Border.Child", "ContentControl.Content", "Button.Content", "ContentPresenter.Content", "UserControl.Content",
			"ScrollViewer.Content", "Viewbox.Child", "Frame.Content", "Popup.Child", "SplitView.Content", "SplitView.Pane",
			"Expander.Header", "Expander.Content", "NavigationView.Content", "TabViewItem.Content",
		})
		{
			yield return new object[] { surface, "NullThenSame" };
			yield return new object[] { surface, "SetToItself" };
		}
	}

	[TestMethod]
	[DynamicData(nameof(GetContentMoves))]
	public async Task When_A_Content_Property_Gets_Its_Element_Again(string surfaceName, string op)
	{
		var x = B(0);
		var surface = CreateContent(surfaceName, x);
		var root = new StackPanel { Children = { surface.Root } };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root);
		if (surface.Reveal is { } reveal)
		{
			await reveal();
		}

		await WindowHelper.WaitForIdle();

		var row = surfaceName + "/" + op;
		try
		{
			if (op == "NullThenSame")
			{
				surface.Set(null);
			}

			surface.Set(x);
		}
		catch (Exception e) when (_contentRejectedByWinUI.Contains(row))
		{
			Assert.AreNotSame(x, surface.Get(), $"{row}: the rejected set changed the property ({e.GetType().Name})");
			return;
		}
		catch (Exception e)
		{
			Assert.Fail($"{row}: threw {e.GetType().Name} 0x{e.HResult:X8}: {e.Message}");
		}

		await WindowHelper.WaitForIdle();
		Assert.AreSame(x, surface.Get(), row);
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, timeoutMS: 3000, message: $"{row}: the element is not shown (loaded, with a size)");
		if (!surface.InPopup)
		{
			Assert.IsTrue(IsDescendantOf(x, surface.Root), $"{row}: the element is not shown in its control");
		}
		else if (VisualTreeHelper.GetParent(x) is null)
		{
			Assert.Fail($"{row}: the element has no parent");
		}

		if (surface.InPopup)
		{
			foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(surface.Root.XamlRoot))
			{
				popup.IsOpen = false;
			}
		}
	}

#if HAS_UNO
	// The user reorders items that are their own containers by dragging: the list takes the item out and puts it back.
	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_A_ListView_Item_Is_Dragged_To_Another_Place()
	{
		var items = Enumerable.Range(0, 3).Select(i => new ListViewItem { Content = "Item " + i, Height = 100 }).ToArray();
		var list = new ListView { AllowDrop = true, CanDragItems = true, CanReorderItems = true, Width = 200 };
		foreach (var item in items)
		{
			list.Items.Add(item);
		}

		await UITestHelper.Load(list);

		// The gesture of Given_ListViewBase.When_UpdateLayout_In_DragDropping: from the first item's center to its lower
		// edge, then to the second item's lower edge.
		var first = items[0].GetAbsoluteBounds();
		var second = items[1].GetAbsoluteBounds();
		await Drag(first.GetCenter(), first.GetCenter() with { Y = first.Bottom }, first.GetCenter() with { Y = second.Bottom });

		AssertMovedOnce(list.Items.ToArray(), items, items[0]);
	}

	[TestMethod]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_A_Tab_Is_Dragged_To_Another_Place()
	{
		var tabs = Enumerable.Range(0, 3).Select(i => new TabViewItem { Header = "Tab " + i, Content = "Item " + i }).ToArray();
		var tabView = new TabView { CanDragTabs = true, CanReorderTabs = true, Width = 600, Height = 200 };
		foreach (var tab in tabs)
		{
			tabView.TabItems.Add(tab);
		}

		await UITestHelper.Load(tabView);

		var first = tabs[0].GetAbsoluteBounds();
		var second = tabs[1].GetAbsoluteBounds();
		await Drag(first.GetCenter(), first.GetCenter() with { X = first.Right }, first.GetCenter() with { X = second.Right });

		AssertMovedOnce(tabView.TabItems.ToArray(), tabs, tabs[0]);
	}

	private static async Task Drag(global::Windows.Foundation.Point start, global::Windows.Foundation.Point through, global::Windows.Foundation.Point end)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();

		mouse.MoveTo(start);
		await WindowHelper.WaitForIdle();
		mouse.Press();
		await WindowHelper.WaitForIdle();

		mouse.MoveTo(through, 1);
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
		mouse.MoveTo(end, 1);
		await WindowHelper.WaitForIdle();
		mouse.Release();
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
	}

	private static void AssertMovedOnce(object[] after, FrameworkElement[] items, FrameworkElement moved)
	{
		Assert.AreEqual(items.Length, after.Length, "The number of items after the drag");
		CollectionAssert.AreEquivalent(items, after, "Each item is listed once after the drag");
		Assert.AreNotEqual(0, Array.IndexOf(after, moved), "The dragged item did not move");
		foreach (var item in items)
		{
			Assert.IsTrue(item.IsLoaded, $"Item {Array.IndexOf(items, item)} is not shown after the drag");
			Assert.IsTrue(item.ActualWidth > 0 && item.ActualHeight > 0, $"Item {Array.IndexOf(items, item)} has no size after the drag");
		}
	}
#endif
}
