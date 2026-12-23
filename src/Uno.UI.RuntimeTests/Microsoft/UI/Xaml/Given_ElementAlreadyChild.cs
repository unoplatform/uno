using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// An element has one parent. Adding it to a second one through a children or items collection throws 0x800F1000
// before anything changes, as on WinUI (measured natively). Content properties still move the element, as
// before: WinUI throws ArgumentException there, which is left to a follow-up.
[TestClass]
[RunsOnUIThread]
public class Given_ElementAlreadyChild
{
	private const int E_ALREADY_CHILD = unchecked((int)0x800F1000);

	private static Border B(string name) => new Border { Name = name, Width = 10, Height = 10 };

	private static async Task<StackPanel> Host(params UIElement[] children)
	{
		var root = new StackPanel();
		foreach (var child in children)
		{
			root.Children.Add(child);
		}

		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root, e => e.IsLoaded);
		await WindowHelper.WaitForIdle();
		return root;
	}

	private static void AssertCollectionRejects(Action add)
	{
		Exception? error = null;
		try
		{
			add();
		}
		catch (Exception e)
		{
			error = e;
		}

		AssertAlreadyChildError(error);
	}

	private static void AssertAlreadyChildError(Exception? error)
	{
#if HAS_UNO // WinUI uses COMException here, we use InvalidOperationException instead.
		var expected = typeof(InvalidOperationException);
#else
		var expected = typeof(System.Runtime.InteropServices.COMException);
#endif
		Assert.AreEqual(expected, error?.GetType(), error?.ToString());
		Assert.AreEqual(E_ALREADY_CHILD, error!.HResult);
	}

	private static void AssertChildren(Panel panel, params UIElement[] expected)
		=> CollectionAssert.AreEqual(expected, panel.Children.ToArray(), panel.Name);

	private static void AssertParent(DependencyObject expected, UIElement element)
		=> Assert.AreSame(expected, VisualTreeHelper.GetParent(element));

	private static T? FindAncestor<T>(DependencyObject element)
		where T : DependencyObject
	{
		for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
		{
			if (parent is T match)
			{
				return match;
			}
		}

		return null;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Add")]
	[DataRow("Insert")]
	[DataRow("Indexer")]
	public async Task When_Panel_Gets_A_Child_Of_Another_Panel(string operation)
	{
		var a = B("a");
		var x = B("x");
		var c = B("c");
		var q = new StackPanel { Name = "q", Children = { a, x } };
		var p = new StackPanel { Name = "p", Children = { c } };
		await Host(q, p);

		AssertCollectionRejects(() =>
		{
			switch (operation)
			{
				case "Add": p.Children.Add(x); break;
				case "Insert": p.Children.Insert(0, x); break;
				default: p.Children[0] = x; break;
			}
		});

		AssertChildren(p, c);
		AssertChildren(q, a, x);
		AssertParent(q, x);
		AssertParent(p, c);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Add")]
	[DataRow("InsertFirst")]
	[DataRow("InsertLast")]
	[DataRow("IndexerOther")]
	public async Task When_Panel_Gets_Its_Own_Child_Again(string operation)
	{
		var a = B("a");
		var x = B("x");
		var p = new StackPanel { Name = "p", Children = { a, x } };
		await Host(p);

		AssertCollectionRejects(() =>
		{
			switch (operation)
			{
				case "Add": p.Children.Add(x); break;
				case "InsertFirst": p.Children.Insert(0, x); break;
				case "InsertLast": p.Children.Insert(2, x); break;
				default: p.Children[0] = x; break;
			}
		});

		AssertChildren(p, a, x);
		AssertParent(p, a);
		AssertParent(p, x);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Border")]
	[DataRow("ContentControl")]
	[DataRow("ContentPresenter")]
	[DataRow("Popup")]
	[DataRow("ItemsControl")]
	public async Task When_Panel_Gets_The_Content_Of_A_Loaded_Element(string kind)
	{
		var x = B("x");
		var p = new StackPanel { Name = "p" };
		FrameworkElement host;
		Func<bool> stillHolds;
		switch (kind)
		{
			case "Border": { var t = new Border { Child = x }; host = t; stillHolds = () => t.Child == x; break; }
			case "ContentControl": { var t = new ContentControl { Content = x }; host = t; stillHolds = () => ReferenceEquals(t.Content, x); break; }
			case "ContentPresenter": { var t = new ContentPresenter { Content = x }; host = t; stillHolds = () => ReferenceEquals(t.Content, x); break; }
			case "Popup": { var t = new Popup { Child = x }; host = new StackPanel { Children = { t } }; stillHolds = () => t.Child == x; break; }
			default: { var t = new ItemsControl(); t.Items.Add(x); host = t; stillHolds = () => t.Items.Count == 1 && ReferenceEquals(t.Items[0], x); break; }
		}

		await Host(p, host);
		var parent = VisualTreeHelper.GetParent(x);

		// A closed popup's child is outside the live tree, and is rejected all the same.
		AssertCollectionRejects(() => p.Children.Add(x));

		AssertChildren(p);
		Assert.IsTrue(stillHolds());
		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
	}

	[TestMethod]
	[DataRow("ContentControl")]
	[DataRow("ToolTip")]
	[DataRow("Flyout")]
	public async Task When_Panel_Gets_Content_That_Is_Not_Presented_Then_It_Is_Added(string kind)
	{
		// WinUI only rejects what is presented: a control that never entered the tree, or a closed flyout, holds the
		// element as a value, not as a child.
		var x = B("x");
		var p = new StackPanel { Name = "p" };
		object owner = kind switch
		{
			"ContentControl" => new ContentControl { Content = x },
			"ToolTip" => new ToolTip { Content = x },
			_ => new Flyout { Content = x },
		};
		await Host(p);

		p.Children.Add(x);

		AssertChildren(p, x);
		AssertParent(p, x);
		Assert.IsNotNull(owner);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	public async Task When_ItemsControl_Gets_An_Item_Of_Another_ItemsControl()
	{
		var x = B("x");
		var first = new ItemsControl();
		first.Items.Add(x);
		var second = new ItemsControl();
		await Host(first, second);
		var parent = VisualTreeHelper.GetParent(x);

		AssertCollectionRejects(() => second.Items.Add(x));

		Assert.AreEqual(0, second.Items.Count);
		Assert.AreEqual(1, first.Items.Count);
		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Add")]
	[DataRow("Insert")]
	[DataRow("Indexer")]
	public async Task When_ItemsControl_Gets_A_Child_Of_A_Panel(string operation)
	{
		var x = B("x");
		var i0 = B("i0");
		var q = new StackPanel { Name = "q", Children = { x } };
		var items = new ItemsControl { Items = { i0 } };
		await Host(q, items);

		AssertCollectionRejects(() =>
		{
			switch (operation)
			{
				case "Add": items.Items.Add(x); break;
				case "Insert": items.Items.Insert(0, x); break;
				default: items.Items[0] = x; break;
			}
		});

		Assert.AreEqual(1, items.Items.Count);
		Assert.AreSame(i0, items.Items[0]);
		AssertChildren(q, x);
	}

	// An element of ItemsSource is its own container, and it already lives in a panel. WinUI's layout fails when it adds
	// the element to its panel, and the app ends (measured). Uno logs it and gives the item an empty container instead.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_An_ItemsSource_Element_Lives_In_A_Panel_Then_Its_Container_Stays_Empty(bool addedLater)
	{
		var x = B("x");
		var y = B("y");
		var q = new StackPanel { Name = "q", Children = { x } };
		var source = new ObservableCollection<UIElement> { y };
		if (!addedLater)
		{
			source.Insert(0, x);
		}

		var items = new ItemsControl { ItemsSource = source };
		await Host(q, items);
		if (addedLater)
		{
			source.Insert(0, x);
			await WindowHelper.WaitForIdle();
		}

		await WindowHelper.WaitFor(() => y.IsLoaded, message: "The other item is not shown");
		AssertChildren(q, x);
		var panel = items.ItemsPanelRoot;
		Assert.AreEqual(2, panel.Children.Count);
		Assert.IsInstanceOfType(panel.Children[0], typeof(ContentPresenter));
		Assert.IsNull(((ContentPresenter)panel.Children[0]).Content);
		Assert.AreSame(y, panel.Children[1]);
	}

	// WinUI checks the index before the element's parent (PresentationFrameworkCollection::InsertAt and SetAt,
	// ItemCollection::InsertAt and SetAt), so an index out of range is reported as such, and nothing moves.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Children.InsertPastEnd")]
	[DataRow("Children.InsertNegative")]
	[DataRow("Children.Indexer")]
	[DataRow("Items.InsertPastEnd")]
	[DataRow("Items.InsertNegative")]
	[DataRow("Items.Indexer")]
	public async Task When_The_Index_Is_Out_Of_Range_And_The_Element_Has_A_Parent(string operation)
	{
		var x = B("x");
		var c = B("c");
		var i0 = B("i0");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p", Children = { c } };
		var items = new ItemsControl { Items = { i0 } };
		await Host(q, p, items);

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
		{
			switch (operation)
			{
				case "Children.InsertPastEnd": p.Children.Insert(2, x); break;
				case "Children.InsertNegative": p.Children.Insert(-1, x); break;
				case "Children.Indexer": p.Children[1] = x; break;
				case "Items.InsertPastEnd": items.Items.Insert(2, x); break;
				case "Items.InsertNegative": items.Items.Insert(-1, x); break;
				default: items.Items[1] = x; break;
			}
		});

		AssertChildren(q, x);
		AssertParent(q, x);
		AssertChildren(p, c);
		AssertParent(p, c);
		Assert.AreEqual(1, items.Items.Count);
		Assert.AreSame(i0, items.Items[0]);
	}

	// The same for an element without a parent: it doesn't get one.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Children.InsertPastEnd")]
	[DataRow("Children.InsertNegative")]
	[DataRow("Children.Indexer")]
	[DataRow("Items.InsertPastEnd")]
	[DataRow("Items.InsertNegative")]
	[DataRow("Items.Indexer")]
	public async Task When_The_Index_Is_Out_Of_Range_And_The_Element_Has_No_Parent(string operation)
	{
		var x = B("x");
		var c = B("c");
		var i0 = B("i0");
		var p = new StackPanel { Name = "p", Children = { c } };
		var items = new ItemsControl { Items = { i0 } };
		await Host(p, items);

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
		{
			switch (operation)
			{
				case "Children.InsertPastEnd": p.Children.Insert(2, x); break;
				case "Children.InsertNegative": p.Children.Insert(-1, x); break;
				case "Children.Indexer": p.Children[1] = x; break;
				case "Items.InsertPastEnd": items.Items.Insert(2, x); break;
				case "Items.InsertNegative": items.Items.Insert(-1, x); break;
				default: items.Items[1] = x; break;
			}
		});

		Assert.IsNull(VisualTreeHelper.GetParent(x));
		Assert.IsNull(x.Parent);
		AssertChildren(p, c);
		AssertParent(p, c);
		Assert.AreEqual(1, items.Items.Count);
		Assert.AreSame(i0, items.Items[0]);
	}

	// The same with an old parent outside the live tree.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Children.InsertPastEnd")]
	[DataRow("Children.InsertNegative")]
	[DataRow("Children.Indexer")]
	[DataRow("Items.InsertPastEnd")]
	[DataRow("Items.InsertNegative")]
	[DataRow("Items.Indexer")]
	public async Task When_The_Index_Is_Out_Of_Range_And_The_Old_Parent_Is_Not_In_The_Tree(string operation)
	{
		var x = B("x");
		var c = B("c");
		var i0 = B("i0");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p", Children = { c } };
		var items = new ItemsControl { Items = { i0 } };
		await Host(p, items);

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
		{
			switch (operation)
			{
				case "Children.InsertPastEnd": p.Children.Insert(2, x); break;
				case "Children.InsertNegative": p.Children.Insert(-1, x); break;
				case "Children.Indexer": p.Children[1] = x; break;
				case "Items.InsertPastEnd": items.Items.Insert(2, x); break;
				case "Items.InsertNegative": items.Items.Insert(-1, x); break;
				default: items.Items[1] = x; break;
			}
		});

		AssertChildren(q, x);
		AssertChildren(p, c);
		AssertParent(p, c);
		Assert.AreEqual(1, items.Items.Count);
		Assert.AreSame(i0, items.Items[0]);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("Removed")]
	[DataRow("Collapsed")]
	[DataRow("NeverInTree")]
	public async Task When_The_Old_Parent_Is_Not_Shown(string state)
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p" };
		var root = state == "NeverInTree" ? await Host(p) : await Host(q, p);
		if (state == "Removed")
		{
			root.Children.Remove(q);
		}
		else if (state == "Collapsed")
		{
			q.Visibility = Visibility.Collapsed;
		}

		await WindowHelper.WaitForIdle();

		AssertCollectionRejects(() => p.Children.Add(x));
		AssertCollectionRejects(() => p.Children.Insert(0, x));

		AssertChildren(p);
		AssertChildren(q, x);
	}

	// An ItemsControl out of the tree still lists the element, and shows it again when it regenerates its containers.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow("ItemsControl")]
	[DataRow("ListView")]
	public async Task When_An_ItemsControl_Out_Of_The_Tree_Still_Lists_The_Element(string kind)
	{
		var a = B("a");
		var b = B("b");
		var c = B("c");
		var items = new ObservableCollection<Border> { a, b, c };
		ItemsControl list = kind == "ListView" ? new ListView { ItemsSource = items } : new ItemsControl { ItemsSource = items };
		var p = new StackPanel { Name = "p" };
		var root = await Host(list, p);
		await WindowHelper.WaitFor(() => a.IsLoaded && b.IsLoaded && c.IsLoaded);

		root.Children.Remove(list);
		await WindowHelper.WaitForIdle();

		AssertCollectionRejects(() => p.Children.Add(a));
		AssertChildren(p);

		root.Children.Add(list);
		await WindowHelper.WaitForIdle();
		items.Move(1, 2);
		await WindowHelper.WaitFor(() => a.IsLoaded && b.IsLoaded && c.IsLoaded, timeoutMS: 3000, message: "An item is not shown");
		Assert.IsTrue(IsInside(a, list) && IsInside(b, list) && IsInside(c, list), "An item is not in the list");
	}

	// A ContentControl out of the tree still holds its content, and shows it again when it is back.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	public async Task When_A_ContentControl_Out_Of_The_Tree_Still_Holds_Its_Content()
	{
		var x = B("x");
		var cc = new ContentControl { Content = x };
		var p = new StackPanel { Name = "p" };
		var root = await Host(cc, p);
		await WindowHelper.WaitFor(() => x.IsLoaded);

		root.Children.Remove(cc);
		await WindowHelper.WaitForIdle();

		AssertCollectionRejects(() => p.Children.Add(x));
		AssertChildren(p);
		Assert.AreSame(x, cc.Content);

		root.Children.Add(cc);
		await WindowHelper.WaitFor(() => x.IsLoaded, message: "The ContentControl doesn't show its content again");
		Assert.IsTrue(IsInside(x, cc));
	}

	// From the old parent's Unloaded handler or the element's own: the old parent still lists the element.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Added_While_The_Old_Parent_Unloads(bool fromTheElement)
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p" };
		var root = await Host(q, p);
		Exception? error = null;
		var raised = false;
		RoutedEventHandler onUnloaded = (s, e) =>
		{
			raised = true;
			try
			{
				p.Children.Add(x);
			}
			catch (Exception ex)
			{
				error = ex;
			}
		};
		if (fromTheElement)
		{
			x.Unloaded += onUnloaded;
		}
		else
		{
			q.Unloaded += onUnloaded;
		}

		root.Children.Remove(q);
		await WindowHelper.WaitFor(() => raised);

		AssertAlreadyChildError(error);
		AssertChildren(p);
		AssertChildren(q, x);
	}

	// As the LoadEvents sample does: taken out from its Loaded handler, put back from its own Unloaded handler (each through
	// the dispatcher), then its panel leaves the tree. A removal lets go at once, so putting it back works.
	[TestMethod]
	public async Task When_Put_Back_From_Its_Own_Unloaded_Handler()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var root = await Host(q);
		Exception? error = null;
		var unloadedCount = 0;
		void Enqueue(Action action) => x.DispatcherQueue.TryEnqueue(() =>
		{
			try
			{
				action();
			}
			catch (Exception e)
			{
				error ??= e;
			}
		});
		RoutedEventHandler? onUnloaded = null;
		onUnloaded = (s, e) =>
		{
			unloadedCount++;
			x.Unloaded -= onUnloaded;
			Enqueue(() => q.Children.Add(x));
		};
		x.Unloaded += onUnloaded;

		Enqueue(() => q.Children.Remove(x));
		await WindowHelper.WaitFor(() => unloadedCount == 1 && x.IsLoaded, message: "The element wasn't put back");
		AssertChildren(q, x);
		AssertParent(q, x);

		root.Children.Remove(q);
		await WindowHelper.WaitForIdle();

		Assert.IsNull(error, error?.ToString());
		Assert.AreEqual(1, unloadedCount);
		AssertChildren(q, x);
	}

	// ---- What "has a parent" means: a parent that still lists the element ----

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference PutInThrowawayPanel(UIElement x) => new WeakReference(new StackPanel { Children = { x } });

	// The rows that call this are about a parent that was garbage-collected, so they force a collection.
	private static async Task CollectOldParent(WeakReference oldParent)
	{
		for (var i = 0; i < 10 && oldParent.IsAlive; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			await Task.Delay(50);
		}

		Assert.IsFalse(oldParent.IsAlive, "The old parent was not collected.");
	}

	// On WinUI the native panel can outlive its collected wrapper and still be the parent, so it may reject the element.
	[TestMethod]
	public async Task When_The_Old_Panel_Was_Collected_Then_The_Element_Can_Be_Added()
	{
		var x = B("x");
		var p = new StackPanel { Name = "p" };
		await Host(p);
		var oldParent = PutInThrowawayPanel(x);
		await CollectOldParent(oldParent);

#if !HAS_UNO
		try
		{
			p.Children.Add(x);
		}
		catch (System.Runtime.InteropServices.COMException e) when (e.HResult == E_ALREADY_CHILD)
		{
			AssertChildren(p);
			return;
		}
#else
		p.Children.Add(x);
#endif

		AssertChildren(p, x);
		AssertParent(p, x);
	}

	[TestMethod]
	public async Task When_The_Old_Panel_Was_Cleared_Then_The_Element_Can_Be_Added()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { B("a"), x } };
		var p = new StackPanel { Name = "p" };
		await Host(q, p);

		q.Children.Clear();
		p.Children.Add(x);

		AssertChildren(q);
		AssertChildren(p, x);
	}

	// WinUI's new presenter shows nothing here (measured: the element ends up without a parent).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_The_Old_Template_Was_Replaced_Then_Its_Content_Moves_To_The_New_One()
	{
		var x = B("x");
		var cc = new ContentControl { Content = x };
		await Host(cc);
		var oldPresenter = VisualTreeHelper.GetParent(x);

		cc.Template = (ControlTemplate)XamlReader.Load(
			"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentControl'>"
			+ "<Border Padding='1'><ContentPresenter /></Border></ControlTemplate>");
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, cc.Content);
		Assert.IsInstanceOfType(VisualTreeHelper.GetParent(x), typeof(ContentPresenter));
		Assert.AreNotSame(oldPresenter, VisualTreeHelper.GetParent(x));
	}

	// ---- Uno's own controls: the old holder lets go first ----

	// WinUI binds the header to the item itself, which fails for an element the PivotItem already shows: Items.Add
	// throws 0x800F1000 after the item is added (measured). Uno leaves that header empty and shows the item.
	[TestMethod]
	public async Task When_A_Pivot_Item_Is_An_Element()
	{
		var x = B("x");
		var pivot = new Pivot();
#if HAS_UNO
		pivot.Items.Add(x);
#else
		AssertCollectionRejects(() => pivot.Items.Add(x));
		Assert.AreEqual(1, pivot.Items.Count);
#endif
		await Host(pivot);

		await WindowHelper.WaitFor(() => x.IsLoaded);
		Assert.IsInstanceOfType(pivot.ContainerFromIndex(0), typeof(PivotItem));
		Assert.AreSame(x, ((PivotItem)pivot.ContainerFromIndex(0)).Content);
	}

	[TestMethod]
	public async Task When_A_ListView_With_A_StackPanel_Moves_An_Element_Item()
	{
		var a = B("a");
		var b = B("b");
		var c = B("c");
		var source = new ObservableCollection<UIElement> { a, b, c };
		var list = new ListView
		{
			ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
				"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><StackPanel /></ItemsPanelTemplate>"),
			ItemsSource = source,
		};
		await Host(list);

		source.Move(0, 2);
		await WindowHelper.WaitForIdle();

		await WindowHelper.WaitFor(() => a.IsLoaded && b.IsLoaded && c.IsLoaded);
		Assert.IsNotNull(FindAncestor<ListViewItem>(a));
		Assert.IsNotNull(FindAncestor<ListViewItem>(b));
		Assert.IsNotNull(FindAncestor<ListViewItem>(c));
	}

	[TestMethod]
	public async Task When_A_FlipView_Moves_An_Element_Item()
	{
		var a = B("a");
		var b = B("b");
		var source = new ObservableCollection<UIElement> { a, b };
		var flip = new FlipView { Width = 100, Height = 100, ItemsSource = source };
		await Host(flip);

		source.Move(0, 1);

		// WinUI generates the containers again after the move, a few frames later.
		await WindowHelper.WaitFor(
			() => flip.ContainerFromIndex(1) is ContentControl { Content: var content } && ReferenceEquals(content, a) && VisualTreeHelper.GetParent(a) is not null,
			timeoutMS: 3000,
			message: "The moved item is not shown by its new container");
	}

	[TestMethod]
	public async Task When_A_ListView_Recycles_Element_Items_While_Scrolling()
	{
		var source = Enumerable.Range(0, 60).Select(i => new Border { Name = "e" + i, Height = 40, Width = 40 }).ToList();
		var list = new ListView { Height = 120, ItemsSource = source };
		await Host(list);

		list.ScrollIntoView(source[^1]);
		await WindowHelper.WaitForIdle();
		list.ScrollIntoView(source[0]);
		await WindowHelper.WaitForIdle();

		await WindowHelper.WaitFor(() => source[0].IsLoaded && source[1].IsLoaded);
		Assert.AreSame(source[0], list.ContainerFromIndex(0) is ContentControl container ? container.Content : null);
	}

	// An item that is its own container moves to a list earlier in the tree. The new list, measured first, adds it to its
	// panel only if it has no parent, so the old list lets go of it when it is removed rather than at its next measure.
	[TestMethod]
	public async Task When_An_Own_Container_Moves_To_A_ListView_Earlier_In_The_Tree()
	{
		var x = new ListViewItem { Content = "x" };
		var z = new ListViewItem { Content = "z" };
		var source = new ObservableCollection<object> { x, new ListViewItem { Content = "y" } };
		var target = new ObservableCollection<object> { z };
		var targetList = new ListView { ItemsSource = target, Height = 150 };
		var sourceList = new ListView { ItemsSource = source, Height = 150 };
		await Host(targetList, sourceList);
		await WindowHelper.WaitFor(() => x.IsLoaded && z.IsLoaded);

		source.Remove(x);
		target.Add(x);
		await WindowHelper.WaitForIdle();

		await WindowHelper.WaitFor(() => IsInside(x, targetList) && x.IsLoaded, message: "x is not shown in the new list");
		Assert.IsTrue(IsInside(x, targetList));
		Assert.IsFalse(IsInside(x, sourceList));
	}

	// ---- Content properties: unchanged by the collection check ----

	// Uno moves the element a content property is given from its old parent, as it did before collections rejected it:
	// the old panel lets go of it and its new parent lists it once. (WinUI throws ArgumentException.)
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("Border")]
	[DataRow("ContentControl")]
	[DataRow("ContentPresenter")]
	[DataRow("Popup")]
	public async Task When_Content_Property_Gets_A_Child_Of_A_Panel_Then_It_Moves(string kind)
	{
		var a = B("a");
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { a, x } };
		var popup = new Popup();
		FrameworkElement host = kind switch
		{
			"Border" => new Border(),
			"ContentControl" => new ContentControl(),
			"ContentPresenter" => new ContentPresenter(),
			_ => new StackPanel { Children = { popup } },
		};
		await Host(q, host);

		switch (kind)
		{
			case "Border": ((Border)host).Child = x; break;
			case "ContentControl": ((ContentControl)host).Content = x; break;
			case "ContentPresenter": ((ContentPresenter)host).Content = x; break;
			default: popup.Child = x; popup.IsOpen = true; break;
		}

		try
		{
			await WindowHelper.WaitForIdle();

			AssertChildren(q, a);
			if (kind == "Popup")
			{
				// A popup's child has no parent for VisualTreeHelper: the popup's panel hosts it.
				Assert.AreSame(x, popup.Child);
				await WindowHelper.WaitFor(() => x.IsLoaded, message: "The popup's child is not shown");
#if HAS_UNO
				Assert.AreEqual(1, popup.PopupPanel.Children.Count(child => ReferenceEquals(child, x)), "The popup's panel doesn't list the element once");
#endif
			}
			else
			{
				AssertListedOnce(x);
				Assert.IsTrue(IsInside(x, host), "The element is not in its new parent");
			}
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	// The selection box shows the selected element while the dropdown is closed, and its item shows it again when it opens.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_ComboBox_Shows_A_Selected_Element_Then_It_Is_Listed_Once()
	{
		var items = Enumerable.Range(0, 3).Select(i => B("c" + i)).ToArray();
		var comboBox = new ComboBox { ItemsSource = items };
		await Host(comboBox);

		try
		{
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitFor(() => items[1].IsLoaded);
			Assert.IsTrue(IsInside(items[1], comboBox), "The selected element is not in the selection box");
			AssertListedOnce(items[1]);

			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitFor(() => items.All(item => item.IsLoaded), timeoutMS: 3000, message: "An item is not shown in the dropdown");
			foreach (var item in items)
			{
				AssertListedOnce(item);
			}
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	private static void AssertListedOnce(UIElement element)
	{
		var parent = VisualTreeHelper.GetParent(element);
		Assert.IsNotNull(parent, "The element has no parent");
		var count = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Count(i => ReferenceEquals(VisualTreeHelper.GetChild(parent, i), element));
		Assert.AreEqual(1, count, "The parent lists the element more than once");
	}

	private static bool IsInside(DependencyObject element, DependencyObject ancestor)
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

	// A view the app keeps from a page it navigated away from: the old page's grid still lists it, so it is rejected until
	// the app takes it out of that grid, through its own reference (WinUI's Parent and VisualTreeHelper.GetParent give
	// nothing outside the live tree). The page stays referenced, so that a garbage collection can't take it first.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_A_View_Of_A_Page_That_Left_Is_Added_Elsewhere(bool detachFirst)
	{
		var shared = B("shared");
		var frame = new Frame();
		await Host(frame);
		var oldGrid = await ShowAndLeave(frame, shared);

		var grid = new Grid { Name = "new" };
		((Page)frame.Content).Content = grid;
		await WindowHelper.WaitForIdle();

		if (!detachFirst)
		{
			AssertCollectionRejects(() => grid.Children.Add(shared));
			AssertChildren(grid);
			AssertChildren(oldGrid, shared);
			return;
		}

		oldGrid.Children.Remove(shared);

		grid.Children.Add(shared);

		AssertChildren(grid, shared);
		AssertChildren(oldGrid);
		await WindowHelper.WaitFor(() => shared.IsLoaded, message: "The view isn't shown in its new grid");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<Grid> ShowAndLeave(Frame frame, UIElement view)
	{
		var grid = new Grid { Name = "old", Children = { view } };
		frame.Content = new Page { Content = grid };
		await WindowHelper.WaitForIdle();
		frame.Content = new Page();
		await WindowHelper.WaitForIdle();
		return grid;
	}

	// A control templated again keeps its element content: what its old template shows goes to the new one. WinUI's result
	// depends on whether the old template is freed by then (measured): TabView leaves the tab header out, SplitView and
	// TeachingTip throw E_INVALIDARG, and TwoPaneView throws or shows its panes.
	[TestMethod]
	[DataRow("TabView")]
	public async Task When_A_Control_Is_Templated_Again_Then_It_Keeps_Its_Content(string kind)
	{
		var elements = new System.Collections.Generic.List<FrameworkElement>();
		Border E(string name)
		{
			var element = B(name);
			elements.Add(element);
			return element;
		}

		Control control = kind switch
		{
			"TabView" => new TabView { TabStripHeader = E("stripHeader"), TabItems = { new TabViewItem { Header = E("tabHeader"), Content = E("tabContent") } } },
			_ => throw new ArgumentOutOfRangeException(nameof(kind)),
		};

		// The sized sibling lets the host load when the control itself takes no room (a TeachingTip).
		var host = new StackPanel { Children = { new Border { Width = 10, Height = 10 }, control } };
		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(host);
		await WindowHelper.WaitFor(() => elements.All(e => e.IsLoaded), message: "premise: every element is shown");

		Exception? error = null;
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			error ??= e.Exception;
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandled;
		try
		{
			var template = control.Template;
			control.Template = null;
			await WindowHelper.WaitForIdle();
			control.Template = template;
			control.UpdateLayout();
			await WindowHelper.WaitForIdle();
		}
		catch (Exception e)
		{
			error ??= e;
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandled;
		}

		try
		{
#if HAS_UNO
			Assert.IsNull(error, error?.ToString());
			foreach (var element in elements)
			{
				await WindowHelper.WaitFor(() => element.IsLoaded, message: $"{element.Name} is not shown again");
				var parent = VisualTreeHelper.GetParent(element);
				Assert.AreEqual(1, Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Count(i => VisualTreeHelper.GetChild(parent, i) == element));
			}
#else
			if (kind == "TabView")
			{
				Assert.IsNull(error, error?.ToString());
				await Task.Delay(2000);
				Assert.IsFalse(elements.Single(e => e.Name == "tabHeader").IsLoaded, "WinUI leaves the tab header out");
			}
			else
			{
				// WinUI's layout throws again on each pass while the control stays in the tree.
				host.Children.Remove(control);
				Assert.AreEqual(unchecked((int)0x80070057), error?.HResult, error?.ToString());
			}
#endif
		}
		finally
		{
			host.Children.Remove(control);
		}
	}
}
