using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// An element has one parent. Adding it to a second one throws before anything changes, as on WinUI (measured natively):
// a children or items collection throws 0x800F1000 (WinUI as a COMException, Uno as an InvalidOperationException),
// a content property ArgumentException 0x80070057.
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

	private static void AssertPropertyRejects(Action set)
	{
		var e = Assert.ThrowsExactly<ArgumentException>(set);
		Assert.AreEqual(unchecked((int)0x80070057), e.HResult);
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
	[DataRow("IndexerSame")]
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
				case "IndexerOther": p.Children[0] = x; break;
				default: p.Children[1] = x; break;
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
	public async Task When_ItemsControl_Item_Is_Set_To_Itself()
	{
		var i0 = B("i0");
		var items = new ItemsControl { Items = { i0 } };
		await Host(items);

		AssertCollectionRejects(() => items.Items[0] = items.Items[0]);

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
		var border = new Border();
		var root = state == "NeverInTree" ? await Host(p, border) : await Host(q, p, border);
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
		AssertPropertyRejects(() => border.Child = x);

		AssertChildren(p);
		AssertChildren(q, x);
		Assert.IsNull(border.Child);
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

	// ---- Content properties ----

	// The flag is set from the owner and the name, so it is pinned here: exactly the element-typed properties WinUI
	// flags RequiresMultipleAssociationCheck (StaticMetadata.g.cpp), and no other property Uno.UI declares.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public void When_A_Property_Rejects_An_Element_With_A_Parent()
	{
#if HAS_UNO
		var expected = new[]
		{
			Border.ChildProperty,
			ContentControl.ContentProperty,
			ContentPresenter.ContentProperty,
			UserControl.ContentProperty,
			Popup.ChildProperty,
			InlineUIContainer.ChildProperty,
		};

		foreach (var property in expected)
		{
			Assert.IsTrue(property.RejectsElementWithParent, $"{property.OwnerType.Name}.{property.Name} isn't flagged");
		}

		const System.Reflection.BindingFlags Statics = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
			| System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
		var others = typeof(DependencyProperty).Assembly.GetTypes()
			.Where(type => !type.ContainsGenericParameters)
			.SelectMany(type => type.GetProperties(Statics)
				.Where(member => member.PropertyType == typeof(DependencyProperty) && member.GetIndexParameters().Length == 0)
				.Select(member => member.GetValue(null))
				.Concat(type.GetFields(Statics).Where(member => member.FieldType == typeof(DependencyProperty)).Select(member => member.GetValue(null))))
			.OfType<DependencyProperty>()
			.Where(property => property.RejectsElementWithParent && !expected.Contains(property))
			.Select(property => $"{property.OwnerType.FullName}.{property.Name}")
			.Distinct()
			.ToArray();

		Assert.AreEqual(0, others.Length, "Only the element-typed properties WinUI flags RequiresMultipleAssociationCheck "
			+ "(StaticMetadata.g.cpp) reject an element that has a parent; also flagged: " + string.Join(", ", others));
#endif
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("Border")]
	[DataRow("ContentControl")]
	[DataRow("Button")]
	[DataRow("ScrollViewer")]
	[DataRow("ContentPresenter")]
	[DataRow("UserControl")]
	[DataRow("Page")]
	[DataRow("Viewbox")]
	[DataRow("Popup")]
	[DataRow("ToolTip")]
	[DataRow("InlineUIContainer")]
	public async Task When_Content_Property_Gets_A_Child_Of_A_Panel(string kind)
	{
		var a = B("a");
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { a, x } };
		FrameworkElement? host = null;
		Action set;
		Func<object?> get;
		switch (kind)
		{
			case "Border": { var t = new Border(); host = t; set = () => t.Child = x; get = () => t.Child; break; }
			case "ContentControl": { var t = new ContentControl(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "Button": { var t = new Button(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "ScrollViewer": { var t = new ScrollViewer(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "ContentPresenter": { var t = new ContentPresenter(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "UserControl": { var t = new UserControl(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "Page": { var t = new Page(); host = t; set = () => t.Content = x; get = () => t.Content; break; }
			case "Viewbox": { var t = new Viewbox(); host = t; set = () => t.Child = x; get = () => t.Child; break; }
			case "Popup": { var t = new Popup(); set = () => t.Child = x; get = () => t.Child; break; }
			case "ToolTip": { var t = new ToolTip(); set = () => t.Content = x; get = () => t.Content; break; }
			default:
				{
					var t = new RichTextBlock();
					host = t;
					var container = new InlineUIContainer();
					var paragraph = new Paragraph();
					paragraph.Inlines.Add(container);
					t.Blocks.Add(paragraph);
					set = () => container.Child = x;
					get = () => container.Child;
					break;
				}
		}

		await (host is null ? Host(q) : Host(q, host));

		AssertPropertyRejects(set);

		Assert.IsNull(get());
		AssertChildren(q, a, x);
		AssertParent(q, x);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_Popup_Opens_With_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		await Host(q);
		var popup = new Popup { XamlRoot = q.XamlRoot };

		AssertPropertyRejects(() => popup.Child = x);
		popup.IsOpen = true;
		try
		{
			await WindowHelper.WaitForIdle();
			Assert.IsNull(popup.Child);
			AssertChildren(q, x);
			AssertParent(q, x);
		}
		finally
		{
			popup.IsOpen = false;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_Window_Content_Is_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		await Host(q);
		var window = new Window();
		try
		{
			AssertPropertyRejects(() => window.Content = x);

			Assert.IsNull(window.Content);
			AssertChildren(q, x);
		}
		finally
		{
			window.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("Border")]
	[DataRow("ContentControl")]
	[DataRow("ContentPresenter")]
	[DataRow("Viewbox")]
	[DataRow("Popup")]
	public async Task When_Content_Moves_To_Another_Element_Of_The_Same_Kind(string kind)
	{
		var x = B("x");
		FrameworkElement h1, h2;
		Action set;
		Func<object?> first, second;
		switch (kind)
		{
			case "Border": { var t1 = new Border { Child = x }; var t2 = new Border(); h1 = t1; h2 = t2; set = () => t2.Child = x; first = () => t1.Child; second = () => t2.Child; break; }
			case "ContentControl": { var t1 = new ContentControl { Content = x }; var t2 = new ContentControl(); h1 = t1; h2 = t2; set = () => t2.Content = x; first = () => t1.Content; second = () => t2.Content; break; }
			case "ContentPresenter": { var t1 = new ContentPresenter { Content = x }; var t2 = new ContentPresenter(); h1 = t1; h2 = t2; set = () => t2.Content = x; first = () => t1.Content; second = () => t2.Content; break; }
			case "Viewbox": { var t1 = new Viewbox { Child = x }; var t2 = new Viewbox(); h1 = t1; h2 = t2; set = () => t2.Child = x; first = () => t1.Child; second = () => t2.Child; break; }
			default: { var t1 = new Popup { Child = x }; var t2 = new Popup(); h1 = new StackPanel { Children = { t1 } }; h2 = new StackPanel { Children = { t2 } }; set = () => t2.Child = x; first = () => t1.Child; second = () => t2.Child; break; }
		}

		await Host(h1, h2);
		var parent = VisualTreeHelper.GetParent(x);

		// A closed popup's child is outside the live tree, and is rejected all the same.
		AssertPropertyRejects(set);

		Assert.AreSame(x, first());
		Assert.IsNull(second());
		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
	}

	// A ContentPresenter outside the live tree lets go of the element it presents as its Content, so that a content property
	// can take it (WinUI's PerformEmergencyInvalidation); the presenter's Content, and its ContentControl's, keep naming the
	// element. Any other parent outside the tree keeps it. Back in the tree once the element is free, the presenter shows it.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("ContentControl")]
	[DataRow("ContentPresenter")]
	[DataRow("Border")]
	public async Task When_Content_Property_Gets_The_Content_Of_A_Holder_Out_Of_The_Tree(string kind)
	{
		var x = B("x");
		FrameworkElement holder = kind switch
		{
			"ContentControl" => new ContentControl { Content = x },
			"ContentPresenter" => new ContentPresenter { Content = x },
			_ => new Border { Child = x },
		};
		var target = new Border { Name = "target" };
		var root = await Host(holder, target);
		await WindowHelper.WaitFor(() => x.IsLoaded);
		var oldParent = VisualTreeHelper.GetParent(x);

		root.Children.Remove(holder);
		await WindowHelper.WaitForIdle();

		if (kind == "Border")
		{
			AssertPropertyRejects(() => target.Child = x);
			Assert.IsNull(target.Child);
			Assert.AreSame(x, ((Border)holder).Child);
			return;
		}

		target.Child = x;

		AssertParent(target, x);
		Assert.AreSame(x, holder is ContentControl contentControl ? contentControl.Content : ((ContentPresenter)holder).Content);
		Assert.IsInstanceOfType(oldParent, typeof(ContentPresenter));
		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(oldParent), "The old presenter still lists the element");

		target.Child = null;
		root.Children.Add(holder);
		await WindowHelper.WaitFor(() => IsInside(x, holder) && x.IsLoaded, message: "The presenter doesn't show its content again");
	}

	// The Content of a ContentControl, handed to a ContentControl, Popup or Viewbox: WinUI's AddLogicalChild throws 0x800F1000
	// while the first ContentControl still holds it, live tree or not, and its Popup and Viewbox take the element before they
	// throw (measured). Uno keeps no logical parent and accepts; out of the tree, the old presenter lets go first.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("Removed", "ContentControl")]
	[DataRow("Removed", "Popup")]
	[DataRow("Removed", "Viewbox")]
	[DataRow("Removed", "InlineUIContainer")]
	[DataRow("NeverLoaded", "ContentControl")]
	[DataRow("NeverLoaded", "Popup")]
	[DataRow("NeverLoaded", "Viewbox")]
	[DataRow("NeverLoaded", "InlineUIContainer")]
	public async Task When_The_Content_Of_A_ContentControl_Goes_To_Another_Logical_Owner(string state, string kind)
	{
		var x = B("x");
		var old = B("old");
		var holder = new ContentControl { Content = x };
		FrameworkElement target;
		Func<object?> get;
		Action set;
		switch (kind)
		{
			case "ContentControl":
				{
					var t = new ContentControl { Content = old };
					(target, get, set) = (t, () => t.Content, () => t.Content = x);
					break;
				}
			case "Popup":
				{
					var t = new Popup { Child = old };
					(target, get, set) = (new StackPanel { Children = { t } }, () => t.Child, () => t.Child = x);
					break;
				}
			case "Viewbox":
				{
					var t = new Viewbox { Child = old };
					(target, get, set) = (t, () => t.Child, () => t.Child = x);
					break;
				}
			default:
				{
					var t = new InlineUIContainer { Child = old };
					(target, get, set) = (new RichTextBlock { Blocks = { new Paragraph { Inlines = { t } } } }, () => t.Child, () => t.Child = x);
					break;
				}
		}

		var removed = state == "Removed";
		var root = removed ? await Host(holder, target) : await Host(target);
		DependencyObject? presenter = null;
		if (removed)
		{
			await WindowHelper.WaitFor(() => x.IsLoaded);
			presenter = VisualTreeHelper.GetParent(x);
			root.Children.Remove(holder);
			await WindowHelper.WaitForIdle();
		}

#if HAS_UNO
		var throws = false;
		var keepsNew = true;
#else
		var throws = kind != "InlineUIContainer";
		var keepsNew = kind != "ContentControl";
#endif
		if (throws)
		{
			Exception? error = null;
			try
			{
				set();
			}
			catch (Exception e)
			{
				error = e;
			}

			AssertAlreadyChildError(error);
		}
		else
		{
			set();
		}

		Assert.AreSame(keepsNew ? x : old, get());
		Assert.AreSame(x, holder.Content);
		if (presenter is not null)
		{
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(presenter), "The old presenter still lists the element");
		}
	}

	// Back in the tree while the element is elsewhere, the presenter shows nothing and the element stays where it is.
	// Uno-only: WinUI's CContentPresenter::ApplyTemplate fails there with E_INVALIDARG, raised from layout.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_Presenter_That_Gave_Its_Content_Away_Is_Back_In_The_Tree()
	{
		var x = B("x");
		var contentControl = new ContentControl { Content = x };
		var target = new Border { Name = "target" };
		var root = await Host(contentControl, target);
		await WindowHelper.WaitFor(() => x.IsLoaded);
		root.Children.Remove(contentControl);
		await WindowHelper.WaitForIdle();
		target.Child = x;

		root.Children.Add(contentControl);
		await WindowHelper.WaitForIdle();

		AssertParent(target, x);
		Assert.AreSame(x, target.Child);
		Assert.AreSame(x, contentControl.Content);
		Assert.IsFalse(IsInside(x, contentControl));
	}

	[TestMethod]
	[DataRow("Border")]
	[DataRow("ContentControl")]
	[DataRow("ContentPresenter")]
	public async Task When_Content_Is_Set_To_The_Same_Element_Again(string kind)
	{
		var x = B("x");
		FrameworkElement h;
		Action set;
		switch (kind)
		{
			case "Border": { var t = new Border { Child = x }; h = t; set = () => t.Child = x; break; }
			case "ContentControl": { var t = new ContentControl { Content = x }; h = t; set = () => t.Content = x; break; }
			default: { var t = new ContentPresenter { Content = x }; h = t; set = () => t.Content = x; break; }
		}

		await Host(h);
		var parent = VisualTreeHelper.GetParent(x);

		set();
		await WindowHelper.WaitForIdle();

		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
	}

	[TestMethod]
	public async Task When_Moved_After_Leaving_The_Old_Parent()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p" };
		var first = new ContentControl();
		var second = new ContentControl();
		await Host(q, p, first, second);

		q.Children.Remove(x);
		p.Children.Insert(0, x);
		AssertParent(p, x);

		p.Children.Remove(x);
		first.Content = x;
		await WindowHelper.WaitForIdle();

		first.Content = null;
		second.Content = x;
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, second.Content);
		await WindowHelper.WaitFor(() => x.IsLoaded); // Loaded is raised asynchronously on WinUI.
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference PutInThrowawayBorder(UIElement x) => new WeakReference(new Border { Child = x });

	// As for a panel, WinUI's native border can outlive its collected wrapper, so it may reject the element.
	[TestMethod]
	public async Task When_The_Old_Border_Was_Collected_Then_The_Element_Can_Be_Content()
	{
		var x = B("x");
		var cc = new ContentControl();
		await Host(cc);
		var oldParent = PutInThrowawayBorder(x);
		await CollectOldParent(oldParent);

#if !HAS_UNO
		try
		{
			cc.Content = x;
		}
		catch (ArgumentException e) when (e.HResult == unchecked((int)0x80070057))
		{
			Assert.IsNull(cc.Content);
			return;
		}
#else
		cc.Content = x;
#endif
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, cc.Content);
		await WindowHelper.WaitFor(() => x.IsLoaded);
	}

	[TestMethod]
	public async Task When_Flyout_Content_Is_A_Child_Of_A_Panel_Then_It_Is_Kept()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		await Host(q);
		var flyout = new Flyout();

		flyout.Content = x;

		Assert.AreSame(x, flyout.Content);
		AssertChildren(q, x);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_Flyout_Opens_With_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var target = new Button { Content = "t" };
		await Host(q, target);
		var flyout = new Flyout { Content = x };

		try
		{
			AssertPropertyRejects(() => flyout.ShowAt(target));
		}
		finally
		{
			flyout.Hide();
			await WindowHelper.WaitForIdle();
		}

		AssertChildren(q, x);
		Assert.AreSame(x, flyout.Content);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_Flyout_That_Opened_Gets_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var target = new Button { Content = "t" };
		await Host(q, target);
		var flyout = new Flyout { Content = B("first") };
		flyout.ShowAt(target);
		await WindowHelper.WaitForIdle();
		flyout.Hide();
		await WindowHelper.WaitForIdle();

		AssertPropertyRejects(() => flyout.Content = x);

		AssertChildren(q, x);
	}

	// ---- Bindings ----

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_Binding_Source_Is_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var cc = new ContentControl();
		await Host(q, cc);

		AssertPropertyRejects(() => cc.SetBinding(ContentControl.ContentProperty, new Binding { Source = x }));

		Assert.IsNull(cc.Content);
		AssertChildren(q, x);
	}

	// An ElementName source that SetBinding resolves fails SetBinding, as an explicit Source does.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_An_ElementName_Binding_Source_Holds_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var scope = (StackPanel)XamlReader.Load(
			"""
			<StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
				<Border x:Name="holder" />
				<ContentControl x:Name="target" />
			</StackPanel>
			""");
		await Host(q, scope);
		var holder = (Border)scope.Children[0];
		var target = (ContentControl)scope.Children[1];
		holder.Tag = x;

		AssertPropertyRejects(() => target.SetBinding(ContentControl.ContentProperty, new Binding { ElementName = "holder", Path = new PropertyPath("Tag") }));
		await WindowHelper.WaitForIdle();

		Assert.IsNull(target.Content);
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// The property takes the element; the template's presenter, which the property is template-bound to, rejects it.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("SplitView.Content")]
	[DataRow("SplitView.Pane")]
	[DataRow("Expander.Header")]
	public async Task When_A_Template_Bound_Property_Gets_A_Child_Of_A_Panel(string property)
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var splitView = new SplitView { IsPaneOpen = true };
		var expander = new Expander();
		await Host(q, property.StartsWith("SplitView", StringComparison.Ordinal) ? splitView : expander);

		AssertPropertyRejects(() =>
		{
			switch (property)
			{
				case "SplitView.Content": splitView.Content = x; break;
				case "SplitView.Pane": splitView.Pane = x; break;
				default: expander.Header = x; break;
			}
		});

		// The property isn't checked itself: it keeps the element, which nothing shows.
		Assert.AreSame(x, property switch
		{
			"SplitView.Content" => splitView.Content,
			"SplitView.Pane" => splitView.Pane,
			_ => expander.Header,
		});
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// A template binding applied with the template, rather than by the app's setter: nothing throws, the presenter stays
	// empty and the element stays where it was. WinUI raises the ArgumentException as unhandled there and the app ends
	// (measured), so Uno logs it as it does other binding errors.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_Template_Applies_With_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		await Host(q);
		var splitView = new SplitView { IsPaneOpen = true, Content = x };

		((Panel)q.Parent).Children.Add(splitView);
		await WindowHelper.WaitFor(() => splitView.IsLoaded);
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, splitView.Content);
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// A control that hands its content to a part of its template while the template is applied, after the app put that
	// element in a panel (a control whose template isn't applied yet isn't the element's parent). WinUI's ScrollViewer,
	// AppBarButton and AppBarToggleButton move the element to the part (measured), and so does Uno.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("ScrollViewer")]
	[DataRow("AppBarButton")]
	[DataRow("AppBarToggleButton")]
	public async Task When_A_Template_Part_Takes_Content_That_Is_In_A_Panel(string kind)
	{
		var x = B("x");
		ContentControl control = kind switch
		{
			"ScrollViewer" => new ScrollViewer { Content = x },
			"AppBarButton" => new AppBarButton { Content = x, Label = "L" },
			_ => new AppBarToggleButton { Content = x, Label = "L" },
		};
		var q = new StackPanel { Name = "q" };
		var root = await Host(q);
		q.Children.Add(x);

		root.Children.Add(control);
		await WindowHelper.WaitFor(() => control.IsLoaded && x.IsLoaded, timeoutMS: 3000, message: "The control or its content is not shown");
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, control.Content);
		AssertChildren(q);
		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(q), "The panel still shows the element");
		var presenter = VisualTreeHelper.GetParent(x) as ContentPresenter;
		Assert.IsNotNull(presenter, "The element is not in a presenter");
		Assert.AreSame(x, presenter.Content);
		Assert.AreSame(control, FindAncestor<ContentControl>(presenter));
	}

	// The same for a part that WinUI fills from the control's code: WinUI raises the ArgumentException as unhandled and the
	// app ends (measured), so Uno logs it, and the element stays in the panel.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TabViewItem")]
	[DataRow("MediaPlayerElement")]
	public async Task When_A_Template_Part_Gets_Content_That_Is_In_A_Panel(string kind)
	{
		FrameworkElement x;
		FrameworkElement control;
		Func<object> held;
		if (kind == "TabViewItem")
		{
			x = B("x");
			var item = new TabViewItem { Header = x };
			control = new TabView { TabItems = { item } };
			held = () => item.Header;
		}
		else
		{
			x = new MediaTransportControls { Name = "x" };
			var player = new MediaPlayerElement { Width = 200, Height = 100, AreTransportControlsEnabled = true, TransportControls = (MediaTransportControls)x };
			control = player;
			held = () => player.TransportControls;
		}

		var q = new StackPanel { Name = "q" };
		var root = await Host(q);
		q.Children.Add(x);

		root.Children.Add(control);
		await WindowHelper.WaitFor(() => control.IsLoaded, timeoutMS: 3000, message: "The control is not shown");
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, held());
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// A binding that two targets share: the second one to apply it fails like a direct set, and the binding reports it
	// rather than throwing.
	[TestMethod]
	public async Task When_Two_ContentControls_Bind_To_The_Same_Element()
	{
		var x = B("x");
		var first = new ContentControl();
		var second = new ContentControl();
		first.SetBinding(ContentControl.ContentProperty, new Binding());
		second.SetBinding(ContentControl.ContentProperty, new Binding());
		var root = new StackPanel { DataContext = x, Children = { first } };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root, e => e.IsLoaded);

		root.Children.Add(second);
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, first.Content);
		Assert.IsTrue(IsInside(x, first), "The first control doesn't show the element");
		Assert.IsNull(second.Content);
	}

	// A binding whose source changes later to an element that already has a parent: the source's change notification
	// throws, as on WinUI (measured), and the property keeps its old value.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_Binding_Updates_To_A_Child_Of_A_Panel()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var cc = new ContentControl();
		await Host(q, cc);
		var source = new ValueHolder();
		cc.SetBinding(ContentControl.ContentProperty, new Binding { Source = source, Path = new PropertyPath(nameof(ValueHolder.Value)) });

		AssertPropertyRejects(() => source.Value = x);

		Assert.IsNull(cc.Content);
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// The same, after re-applying the binding without a source (as a theme change does for a {ThemeResource}
	// FallbackValue) made the target throw something else: the source's change notification still throws.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_Binding_Updates_To_A_Child_Of_A_Panel_After_Its_Fallback_Threw()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var cc = new RejectingContentControl();
		await Host(q, cc);
		var binding = new Binding { Path = new PropertyPath(nameof(ValueHolder.Value)), FallbackValue = "fallback" };
		cc.SetBinding(ContentControl.ContentProperty, binding);

		binding.FallbackValue = RejectingContentControl.Rejected;
		cc.RejectsFallback = true;
#if HAS_UNO
		Assert.ThrowsExactly<InvalidOperationException>(() => cc.GetBindingExpression(ContentControl.ContentProperty).Reapply());
#endif
		cc.RejectsFallback = false;

		var source = new ValueHolder();
		cc.DataContext = source;
		AssertPropertyRejects(() => source.Value = x);

		AssertChildren(q, x);
		AssertParent(q, x);
	}

	private sealed class RejectingContentControl : ContentControl
	{
		public const string Rejected = "rejected";

		public bool RejectsFallback { get; set; }

		protected override void OnContentChanged(object oldContent, object newContent)
		{
			base.OnContentChanged(oldContent, newContent);
			if (RejectsFallback && Rejected.Equals(newContent))
			{
				throw new InvalidOperationException("The target rejects this value.");
			}
		}
	}

	// Its element items get ContentPresenter containers rather than being their own.
	private sealed class ItemsInPresenters : ItemsControl
	{
		protected override bool IsItemItsOwnContainerOverride(object item) => false;
	}

	private static DataTemplate TextTemplate()
		=> (DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding}' /></DataTemplate>");

	private sealed class ValueHolder : System.ComponentModel.INotifyPropertyChanged
	{
		private object? _value;

		public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

		public object? Value
		{
			get => _value;
			set
			{
				_value = value;
				PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Value)));
			}
		}
	}

	// ---- Uno's own controls that hand an element from one property to another ----

	// A dialog declared in a page is shown again after it was hidden. WinUI shows it in place; Uno shows it in its popup,
	// so it leaves its host when it is first shown, as before.
	[TestMethod]
	public async Task When_A_ContentDialog_In_The_Tree_Is_Shown_Twice()
	{
		var dialog = new ContentDialog { Title = "t", Content = "c", CloseButtonText = "x" };
		var grid = new Grid { Name = "g", Children = { B("a"), dialog } };
		await Host(grid);

		for (var i = 0; i < 2; i++)
		{
			var showing = dialog.ShowAsync();
			await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(grid.XamlRoot).Count > 0);
			dialog.Hide();
			await showing;
			await WindowHelper.WaitForIdle();
		}

		Assert.AreEqual(0, VisualTreeHelper.GetOpenPopupsForXamlRoot(grid.XamlRoot).Count);
#if WINAPPSDK
		AssertParent(grid, dialog);
#endif
	}

	// The selection box shows the selected element while the dropdown is closed, and its item shows it again when it opens.
	[TestMethod]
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
			await WaitForEachInItsItem(comboBox, items);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	// Every item is shown again when the dropdown opens after the selection changed, as on WinUI (measured).
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_A_ComboBox_With_Element_Items_Changes_Its_Selection(bool whileOpen)
	{
		var items = Enumerable.Range(0, 4).Select(i => B("c" + i)).ToArray();
		var comboBox = new ComboBox { ItemsSource = items };
		await Host(comboBox);

		try
		{
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			if (!whileOpen)
			{
				comboBox.IsDropDownOpen = false;
				await WindowHelper.WaitForIdle();
			}

			comboBox.SelectedIndex = 2;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();

			await WindowHelper.WaitFor(() => items[2].IsLoaded && IsInside(items[2], comboBox), message: "The selected element is not in the selection box");
			Assert.AreSame(items[2], comboBox.SelectedItem);

			comboBox.IsDropDownOpen = true;
			await WaitForEachInItsItem(comboBox, items);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	// The repeater takes the radio buttons that wrapped the old items out of the tree, and their presenters let go of the
	// items (as a ContentPresenter outside the live tree does on WinUI), so each item moves to its new radio button. WinUI
	// itself raises 0x800F1000 as unhandled here and the app ends (measured).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_RadioButtons_Get_Their_Element_Items_Again()
	{
		var items = Enumerable.Range(0, 3).Select(i => B("r" + i)).ToArray();
		var radioButtons = new RadioButtons { ItemsSource = items };
		await Host(radioButtons);
		await WindowHelper.WaitFor(() => items.All(item => item.IsLoaded));

		var reversed = items.Reverse().ToArray();
		radioButtons.ItemsSource = reversed;
		await WindowHelper.WaitForIdle();

		await WindowHelper.WaitFor(
			() => Enumerable.Range(0, reversed.Length).All(i => radioButtons.ContainerFromIndex(i) is RadioButton container && FindAncestor<RadioButton>(reversed[i]) == container),
			message: "An item is not shown by its new RadioButton");
		foreach (var item in items)
		{
			AssertListedOnce(item);
		}
	}

	// New containers for the same elements, while the selection box shows one of them.
	[TestMethod]
	public async Task When_A_ComboBox_Gets_Its_Element_Items_Again()
	{
		var elements = Enumerable.Range(0, 3).Select(i => B("c" + i)).ToArray();
		var comboBox = new ComboBox { ItemsSource = elements };
		await Host(comboBox);

		try
		{
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			comboBox.ItemsSource = elements.ToArray();
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitFor(() => elements[1].IsLoaded && IsInside(elements[1], comboBox), message: "The selected element is not in the selection box");

			comboBox.IsDropDownOpen = true;
			await WaitForEachInItsItem(comboBox, elements);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	// The same with the elements reached through DisplayMemberPath beside an item template, the one case where the box
	// still gets the element as its content: the item lets go of it while the box holds it and gets it back on opening.
	// Uno-only: WinUI rejects an item template beside the path (ItemsControl::PrepareContainerForItemOverrideImpl).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_ComboBox_Gets_Its_DisplayMemberPath_Elements_Again()
	{
		var elements = Enumerable.Range(0, 3).Select(i => B("c" + i)).ToArray();
		var items = elements.Select(e => new ValueHolder { Value = e }).ToArray();
		var comboBox = new ComboBox { ItemsSource = items, DisplayMemberPath = nameof(ValueHolder.Value), ItemTemplate = TextTemplate() };
		await Host(comboBox);

		try
		{
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitForIdle();

			comboBox.ItemsSource = items.ToArray();
			comboBox.SelectedIndex = 1;
			var box = FindDescendant<ContentPresenter>(comboBox, "ContentPresenter")!;
			await WindowHelper.WaitFor(() => ReferenceEquals(box.Content, elements[1]), message: "The selection box doesn't hold the selected element");
			if (comboBox.ContainerFromItem(items[1]) is ComboBoxItem selected)
			{
				Assert.IsNull(selected.Content, "The selected item still holds the element the box holds");
			}

			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitFor(
				() => items.Select((item, i) => comboBox.ContainerFromItem(item) is ComboBoxItem container && ReferenceEquals(container.Content, elements[i])).All(b => b),
				timeoutMS: 3000,
				message: "An item doesn't hold its element");
			Assert.IsFalse(ReferenceEquals(box.Content, elements[1]), "The selection box still holds the element while the drop-down is open");
			foreach (var element in elements)
			{
				Assert.IsNull(VisualTreeHelper.GetParent(element), $"{element.Name} was placed although the item template shows it");
			}
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	// An item whose DisplayMemberPath points at an element that already has a parent, beside an item template (the case
	// where the container still gets the path's value): its container stays empty, the element stays where it is, and the
	// other containers are prepared. Uno-only: WinUI rejects an item template beside the path
	// (ItemsControl::PrepareContainerForItemOverrideImpl); without one, the value is shown as text (Given_DisplayMemberPath).
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_A_DisplayMemberPath_Points_At_A_Child_Of_A_Panel(bool afterLoad)
	{
		var x = B("x");
		var z = B("z");
		var q = new StackPanel { Name = "q", Children = { x } };
		var items = new ObservableCollection<ValueHolder>();
		var list = new ListView { Height = 200, DisplayMemberPath = nameof(ValueHolder.Value), ItemTemplate = TextTemplate(), ItemsSource = items };
		if (!afterLoad)
		{
			items.Add(new ValueHolder { Value = x });
			items.Add(new ValueHolder { Value = z });
		}

		await Host(q, list);
		if (afterLoad)
		{
			items.Add(new ValueHolder { Value = x });
			items.Add(new ValueHolder { Value = z });
		}

		await WindowHelper.WaitFor(() => ReferenceEquals((list.ContainerFromIndex(1) as ContentControl)?.Content, z), timeoutMS: 3000, message: "The item after the rejected one is not prepared");

		Assert.IsNull(((ContentControl)list.ContainerFromIndex(0)).Content);
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// An element item that already lives elsewhere when its container is prepared: in a panel, or in another list that
	// shares the ItemsSource. WinUI's layout fails there and the app ends (measured for both lists). Uno logs it, leaves
	// that container empty and prepares the others, as for DisplayMemberPath.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ListView")]
	[DataRow("PresenterContainers")]
	[DataRow("TwoListViews")]
	public async Task When_An_Element_Item_Lives_Elsewhere_Then_Its_Container_Stays_Empty(string kind)
	{
		var x = B("x");
		var y = B("y");
		ItemsControl list = kind == "PresenterContainers" ? new ItemsInPresenters() : new ListView { Height = 100 };
		list.ItemsSource = new[] { x, y };
		if (kind == "TwoListViews")
		{
			// The first list shows both elements, so the second one has nothing to show.
			var first = new ListView { Height = 100, ItemsSource = list.ItemsSource };
			var root = await Host(first);
			await WindowHelper.WaitFor(() => x.IsLoaded && y.IsLoaded);
			root.Children.Add(list);
			await WindowHelper.WaitFor(() => list.ContainerFromIndex(1) is not null, message: "The second list has no containers");
			await WindowHelper.WaitForIdle();

			Assert.IsNull(((ContentControl)list.ContainerFromIndex(0)).Content);
			Assert.IsNull(((ContentControl)list.ContainerFromIndex(1)).Content);
			Assert.IsTrue(IsInside(x, first) && IsInside(y, first), "The first list no longer shows its elements");
			return;
		}

		var q = new StackPanel { Name = "q", Children = { x } };
		await Host(q, list);

		await WindowHelper.WaitFor(() => list.ContainerFromIndex(1) is { } container && IsInside(y, (UIElement)container), message: "The other item is not shown");
		var empty = list.ContainerFromIndex(0);
		Assert.IsNull(empty is ContentControl contentControl ? contentControl.Content : ((ContentPresenter)empty).Content);
		AssertChildren(q, x);
	}

	// With nothing selected, the selection box shows its placeholder, also while the drop-down is open: WinUI's
	// ComboBox::SetContentPresenter puts the presenter's original content back at index -1. It is visible exactly when
	// nothing is selected (WinUI also hides it while open).
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_ComboBox_Without_A_Selection_Opens_Then_It_Shows_Its_Placeholder()
	{
		var comboBox = new ComboBox { ItemsSource = Enumerable.Range(0, 3).Select(i => B("c" + i)).ToArray(), PlaceholderText = "pick" };
		await Host(comboBox);

		try
		{
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			AssertShowsPlaceholder(comboBox, UnselectedOpacity(comboBox));
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}

		AssertShowsPlaceholder(comboBox, 1);
	}

	// A selected element leaves the selection box when the selection is cleared: the box shows its placeholder, and the
	// element goes back to its drop-down item while it is still an item.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	[DataRow("SelectedIndex", false)]
	[DataRow("SelectedIndex", true)]
	[DataRow("SelectedItem", false)]
	[DataRow("SelectedItem", true)]
	[DataRow("Remove", false)]
	[DataRow("Remove", true)]
	[DataRow("Reset", false)]
	[DataRow("Reset", true)]
	public async Task When_A_ComboBox_Selection_Of_An_Element_Is_Cleared(string how, bool whileOpen)
	{
		var items = new ObservableCollection<Border>(Enumerable.Range(0, 3).Select(i => B("c" + i)));
		var comboBox = new ComboBox { ItemsSource = items, PlaceholderText = "pick" };
		await Host(comboBox);
		var selected = items[1];

		try
		{
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
			comboBox.SelectedIndex = 1;
			await WindowHelper.WaitFor(() => selected.IsLoaded && IsInside(selected, comboBox), message: "The selected element is not in the selection box");

			if (whileOpen)
			{
				comboBox.IsDropDownOpen = true;
				await WindowHelper.WaitForIdle();
				AssertShowsPlaceholder(comboBox, 0);
			}

			switch (how)
			{
				case "SelectedIndex": comboBox.SelectedIndex = -1; break;
				case "SelectedItem": comboBox.SelectedItem = null; break;
				case "Remove": items.Remove(selected); break;
				// A Reset notification. (A new ItemsSource set while open keeps the index on WinUI, selecting a new item.)
				default: items.Clear(); break;
			}

			await WindowHelper.WaitForIdle();
			AssertShowsPlaceholder(comboBox, UnselectedOpacity(comboBox));

			if (how is "SelectedIndex" or "SelectedItem")
			{
				comboBox.IsDropDownOpen = true;
				await WaitForEachInItsItem(comboBox, items.ToArray());
			}
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}

		AssertShowsPlaceholder(comboBox, 1);
	}

	// The placeholder comes back after a plain item replaced the selected element.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27578")]
	public async Task When_A_ComboBox_Selection_Goes_From_An_Element_To_A_Plain_Item_Then_Is_Cleared()
	{
		var element = B("c0");
		var comboBox = new ComboBox { ItemsSource = new object[] { element, "plain" }, PlaceholderText = "pick" };
		await Host(comboBox);

		try
		{
			comboBox.SelectedIndex = 0;
			await WindowHelper.WaitFor(() => element.IsLoaded && IsInside(element, comboBox), message: "The selected element is not in the selection box");
			comboBox.IsDropDownOpen = true;
			await WindowHelper.WaitForIdle();
			AssertShowsPlaceholder(comboBox, 0);

			comboBox.SelectedIndex = 1;
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
			comboBox.SelectedIndex = -1;
			await WindowHelper.WaitForIdle();
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}

		AssertShowsPlaceholder(comboBox, 1);
	}

	// Without a selection the placeholder is visible; WinUI also hides it while the drop-down is open, as its popup covers
	// the box (ComboBox::OnIsDropDownOpenChanged), where Uno's drop-down can leave the box in view.
	private static double UnselectedOpacity(ComboBox comboBox)
#if WINAPPSDK
		=> comboBox.IsDropDownOpen ? 0 : 1;
#else
		=> 1;
#endif

	private static void AssertShowsPlaceholder(ComboBox comboBox, double opacity)
	{
		var content = FindDescendant<ContentPresenter>(comboBox, "ContentPresenter") is { } presenter ? presenter.Content : "no presenter";
		if (content is not TextBlock { Name: "PlaceholderTextBlock" } placeholder)
		{
			Assert.Fail($"The selection box shows [{content ?? "null"}], not its placeholder");
			return;
		}

		Assert.AreEqual(opacity, placeholder.Opacity, "The placeholder's opacity");
	}

	// Each element is shown by its own drop-down item, not by the selection box.
	private static async Task WaitForEachInItsItem(ComboBox comboBox, FrameworkElement[] elements)
	{
		await WindowHelper.WaitFor(
			() => elements.All(element => element.IsLoaded && comboBox.ContainerFromItem(element) is ComboBoxItem container && IsInside(element, container)),
			timeoutMS: 3000,
			message: "An item is not shown by its drop-down item");
		foreach (var element in elements)
		{
			AssertListedOnce(element);
		}
	}

	private static T? FindDescendant<T>(DependencyObject root, string name)
		where T : FrameworkElement
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T { } match && match.Name == name)
			{
				return match;
			}

			if (FindDescendant<T>(child, name) is { } found)
			{
				return found;
			}
		}

		return null;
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
	[DataRow("SplitView")]
	[DataRow("TwoPaneView")]
	[DataRow("TeachingTip")]
	public async Task When_A_Control_Is_Templated_Again_Then_It_Keeps_Its_Content(string kind)
	{
#if !HAS_UNO
		if (kind == "TwoPaneView")
		{
			Assert.Inconclusive("WinUI throws or shows the panes, depending on when the old template is freed (measured both).");
		}
#endif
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
			"SplitView" => new SplitView { Pane = E("pane"), Content = E("content"), IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline },
			"TwoPaneView" => new TwoPaneView { Pane1 = E("pane1"), Pane2 = E("pane2"), Width = 400, Height = 200 },
			"TeachingTip" => new TeachingTip { Content = E("content"), HeroContent = E("hero") },
			_ => throw new ArgumentOutOfRangeException(nameof(kind)),
		};

		// The sized sibling lets the host load when the control itself takes no room (a TeachingTip).
		var host = new StackPanel { Children = { new Border { Width = 10, Height = 10 }, control } };
		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(host);
		if (control is TeachingTip tip)
		{
			// Its content shows in a popup.
			tip.IsOpen = true;
		}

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
			if (control is TeachingTip openTip)
			{
				openTip.IsOpen = false;
			}

			host.Children.Remove(control);
		}
	}

	// After a control is templated again, its new template shows its content, also when the content changes later and when it
	// reaches a control in the template. Uno only: WinUI's result depends on whether the old template is freed (see above).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("SplitView.Pane", "Again")]
	[DataRow("SplitView.Content", "Again")]
	[DataRow("TwoPaneView.Pane1", "Again")]
	[DataRow("SplitView.Pane", "Twice")]
	[DataRow("Nested", "Again")]
	[DataRow("Nested", "NewTemplate")]
	[DataRow("Nested", "Style")]
	[DataRow("Popup", "NewTemplate")]
	public async Task When_A_Control_Is_Templated_Again_Then_Its_Content_Can_Change(string property, string how)
	{
		const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";
		var first = B("first");
		var second = B("second");

		// The control in the template shows the content in its own template's Border (Uno's SplitView template).
		ControlTemplate NewTemplate() => (ControlTemplate)XamlReader.Load(
			$"<ControlTemplate {Ns} TargetType='ContentControl'><SplitView IsPaneOpen='True' DisplayMode='Inline' Width='200' Height='100' Pane='{{TemplateBinding Content}}'/></ControlTemplate>");
		Func<ControlTemplate> newTemplate = NewTemplate;
#if HAS_UNO
		// A Border in an open Popup of the template shows the content. Built in code: a XamlReader Border.Child binding shows
		// nothing on Uno.
		static ControlTemplate PopupTemplate() => new ControlTemplate(null, (_, settings) =>
		{
			var grid = new Grid { MinWidth = 10, MinHeight = 10 };
			var popup = new Popup();
			var border = new Border { MinWidth = 10, MinHeight = 10 };
			settings.OnMemberCreated(grid);
			settings.OnMemberCreated(popup);
			settings.OnMemberCreated(border);
			border.SetBinding(Border.ChildProperty, new TemplateBinding(new PropertyPath("Content")));
			popup.Child = border;
			grid.Children.Add(popup);
			grid.Loaded += (_, _) => popup.IsOpen = true;
			return grid;
		});

		if (property == "Popup")
		{
			newTemplate = PopupTemplate;
		}
#endif

		Control control = property switch
		{
			"SplitView.Pane" => new SplitView { Pane = first, IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline, Width = 200, Height = 100 },
			"SplitView.Content" => new SplitView { Content = first, IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline, Width = 200, Height = 100 },
			"TwoPaneView.Pane1" => new TwoPaneView { Pane1 = first, Width = 400, Height = 200 },
			"Nested" => new ContentControl { Content = first, Style = new Style(typeof(ContentControl)) { Setters = { new Setter(Control.TemplateProperty, NewTemplate()) } } },
			"Popup" => new ContentControl { Content = first, Template = newTemplate() },
			_ => throw new ArgumentOutOfRangeException(nameof(property)),
		};

		Action<UIElement> set = control switch
		{
			SplitView splitView when property == "SplitView.Content" => value => splitView.Content = value,
			SplitView splitView => value => splitView.Pane = value,
			TwoPaneView twoPaneView => value => twoPaneView.Pane1 = value,
			_ => value => ((ContentControl)control).Content = value,
		};

		var host = await Host(control);
		await WindowHelper.WaitFor(() => first.IsLoaded, message: "premise: first is shown");

		async Task TemplateAgain()
		{
			var template = control.Template;
			control.Template = null;
			await WindowHelper.WaitForIdle();
			control.Template = template;
			control.UpdateLayout();
			await WindowHelper.WaitForIdle();
		}

		Exception? error = null;
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			error ??= e.Exception;
			e.Handled = true;
		}

		async Task Capture(Func<Task> action)
		{
			Application.Current.UnhandledException += OnUnhandled;
			try
			{
				await action();
			}
			catch (Exception e)
			{
				error ??= e;
			}
			finally
			{
				Application.Current.UnhandledException -= OnUnhandled;
			}
		}

		try
		{
			await Capture(async () =>
			{
				switch (how)
				{
					case "Again":
						await TemplateAgain();
						break;
					case "Twice":
						await TemplateAgain();
						await TemplateAgain();
						break;
					case "NewTemplate":
						control.Template = null;
						await WindowHelper.WaitForIdle();
						control.Template = newTemplate();
						control.UpdateLayout();
						await WindowHelper.WaitForIdle();
						break;
					case "Style":
						control.Style = new Style(control.GetType()) { Setters = { new Setter(Control.TemplateProperty, NewTemplate()) } };
						control.UpdateLayout();
						await WindowHelper.WaitForIdle();
						break;
				}
			});

			Assert.IsNull(error, error?.ToString());
			await WindowHelper.WaitFor(() => first.IsLoaded, message: "first is not shown again");

			await Capture(async () =>
			{
				set(second);
				control.UpdateLayout();
				await WindowHelper.WaitForIdle();
			});

			Assert.IsNull(error, error?.ToString());
			await WindowHelper.WaitFor(() => second.IsLoaded, message: "second is not shown");
			var parent = VisualTreeHelper.GetParent(second);
			Assert.AreEqual(1, Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Count(i => VisualTreeHelper.GetChild(parent, i) == second));
		}
		finally
		{
			host.Children.Remove(control);
		}
	}

	// A part the app takes out of a template isn't a dropped template: the element it holds still has a parent. Uno only: the
	// part is the Border that Uno's SplitView template shows the pane in.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_The_App_Takes_A_Part_Out_Of_A_Template_Then_Its_Content_Still_Has_A_Parent()
	{
		var x = B("x");
		var control = new SplitView { Pane = x, IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline, Width = 200, Height = 100 };
		await Host(control);
		await WindowHelper.WaitFor(() => x.IsLoaded, message: "premise: x is shown");
		var part = (Border)VisualTreeHelper.GetParent(x);
		((Panel)VisualTreeHelper.GetParent(part)).Children.Remove(part);
		await WindowHelper.WaitForIdle();

		var border = new Border();
		Assert.ThrowsExactly<ArgumentException>(() => border.Child = x);
		Assert.AreSame(part, VisualTreeHelper.GetParent(x));
		Assert.IsNull(border.Child);
	}

	// A flyout, tip, popup or dialog that is open keeps the element it shows: another one of the same kind gets an error.
	// WinUI throws too: for a Flyout its ShowAt closes the open one first, and the new one then fails to open
	// (0x800F1000, measured), so neither shows the element.
	[TestMethod]
	[DataRow("Flyout")]
	[DataRow("ToolTip")]
	[DataRow("Popup")]
	[DataRow("TeachingTip")]
	[DataRow("ContentDialog")]
	public async Task When_Another_Open_Surface_Shows_The_Content_Then_It_Is_Rejected(string kind)
	{
		var x = B("x");
		var target = new Button { Content = "b" };
		var target2 = new Button { Content = "c" };
		var tip1 = new TeachingTip();
		var tip2 = new TeachingTip();
		var host = await Host(B("sized"), target, target2, tip1, tip2);

		Action showFirst, showSecond, close;
		Func<bool> firstOpen, secondOpen;
		switch (kind)
		{
			case "Flyout":
				{
					var f1 = new Flyout { Content = x };
					var f2 = new Flyout();
					showFirst = () => f1.ShowAt(target);
					showSecond = () => { f2.Content = x; f2.ShowAt(target); };
					firstOpen = () => f1.IsOpen;
					secondOpen = () => f2.IsOpen;
					close = () => { f2.Hide(); f1.Hide(); };
					break;
				}
			case "ToolTip":
				{
					var t1 = new ToolTip { Content = x };
					var t2 = new ToolTip();
					ToolTipService.SetToolTip(target, t1);
					ToolTipService.SetToolTip(target2, t2);
					showFirst = () => t1.IsOpen = true;
					showSecond = () => { t2.Content = x; t2.IsOpen = true; };
					firstOpen = () => t1.IsOpen;
					secondOpen = () => t2.IsOpen;
					close = () => { t2.IsOpen = false; t1.IsOpen = false; };
					break;
				}
			case "Popup":
				{
					var p1 = new Popup { XamlRoot = host.XamlRoot, Child = x };
					var p2 = new Popup { XamlRoot = host.XamlRoot };
					showFirst = () => p1.IsOpen = true;
					showSecond = () => { p2.Child = x; p2.IsOpen = true; };
					firstOpen = () => p1.IsOpen;
					secondOpen = () => p2.IsOpen;
					close = () => { p2.IsOpen = false; p1.IsOpen = false; };
					break;
				}
			case "TeachingTip":
				{
					tip1.Content = x;
					showFirst = () => tip1.IsOpen = true;
					showSecond = () => { tip2.Content = x; tip2.IsOpen = true; };
					firstOpen = () => tip1.IsOpen;
					secondOpen = () => tip2.IsOpen;
					close = () => { tip2.IsOpen = false; tip1.IsOpen = false; };
					break;
				}
			default:
				{
					// Two dialogs can't be open at once, so the second one only gets the element.
					var d1 = new ContentDialog { XamlRoot = host.XamlRoot, CloseButtonText = "x", Content = x };
					var d2 = new ContentDialog { XamlRoot = host.XamlRoot, CloseButtonText = "x" };
					showFirst = () => _ = d1.ShowAsync();
					showSecond = () => d2.Content = x;
					firstOpen = () => VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot).Count > 0;
					secondOpen = () => false;
					close = () => d1.Hide();
					break;
				}
		}

		showFirst();
		await WindowHelper.WaitFor(() => x.IsLoaded, message: "premise: the first one shows x");
		var parent = VisualTreeHelper.GetParent(x);

		Exception? error = null;
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			error ??= e.Exception;
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandled;
		try
		{
			try
			{
				showSecond();
			}
			catch (Exception e)
			{
				error = e;
			}

			await WindowHelper.WaitForIdle();
			if (kind == "Flyout")
			{
				// On WinUI the new flyout opens once the old one has closed.
				await WindowHelper.WaitFor(() => error is not null, timeoutMS: 3000, message: "no error");
				await WindowHelper.WaitForIdle();
			}
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandled;
		}

		try
		{
			Assert.IsNotNull(error, "the second one took x");
			Assert.IsFalse(secondOpen(), "the second one is open");
#if WINAPPSDK
			if (kind == "Flyout")
			{
				Assert.AreEqual(unchecked((int)0x800F1000), error.HResult, error.ToString());
				Assert.IsFalse(firstOpen(), "the first flyout is still open");
				Assert.IsNull(VisualTreeHelper.GetParent(x));
				return;
			}
#endif
			Assert.IsInstanceOfType<ArgumentException>(error, error.ToString());
			Assert.IsTrue(firstOpen(), "the first one closed");
			Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
			Assert.IsTrue(x.IsLoaded, "x is no longer shown");
		}
		finally
		{
			close();
			await WindowHelper.WaitForIdle();
		}
	}
}
