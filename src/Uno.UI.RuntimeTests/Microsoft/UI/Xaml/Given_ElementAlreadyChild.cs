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

	// An old parent outside the live tree: WinUI rejects the element (unless a garbage collection took that parent);
	// Uno's old parent lets go of it either way.
#if WINAPPSDK
	private static readonly bool _parentOutsideTheTreeLetsGo = false;
#else
	private static readonly bool _parentOutsideTheTreeLetsGo = true;
#endif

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

		if (kind == "Popup" && _parentOutsideTheTreeLetsGo)
		{
			// A closed popup's child is outside the live tree.
			p.Children.Add(x);
			AssertChildren(p, x);
			return;
		}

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

	// The index is checked before an old parent outside the live tree lets go, so nothing moves.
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

		if (state != "Collapsed" && _parentOutsideTheTreeLetsGo)
		{
			p.Children.Add(x);
			AssertChildren(p, x);
			AssertChildren(q);
			return;
		}

		AssertCollectionRejects(() => p.Children.Add(x));
		AssertCollectionRejects(() => p.Children.Insert(0, x));
		AssertPropertyRejects(() => border.Child = x);

		AssertChildren(p);
		AssertChildren(q, x);
		Assert.IsNull(border.Child);
	}

	// An ItemsControl out of the tree still lists the element: WinUI rejects it, and so does Uno, rather than let go of it
	// and have the list claim it back when it regenerates its containers.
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

	// The old parent is a ContentControl out of the tree, which nothing regenerates: Uno lets go of the element, and the
	// ContentControl's Content keeps naming it, though it shows nothing when it is back. WinUI rejects it (measured).
	[TestMethod]
	public async Task When_A_ContentControl_Out_Of_The_Tree_Gives_Its_Content_Away()
	{
		var x = B("x");
		var cc = new ContentControl { Content = x };
		var p = new StackPanel { Name = "p" };
		var root = await Host(cc, p);
		await WindowHelper.WaitFor(() => x.IsLoaded);

		root.Children.Remove(cc);
		await WindowHelper.WaitForIdle();

		if (!_parentOutsideTheTreeLetsGo)
		{
			AssertCollectionRejects(() => p.Children.Add(x));
			AssertChildren(p);
			Assert.AreSame(x, cc.Content);
			return;
		}

		p.Children.Add(x);
		root.Children.Add(cc);
		await WindowHelper.WaitForIdle();

		AssertChildren(p, x);
		Assert.AreSame(x, cc.Content);
		Assert.IsFalse(IsInside(x, cc));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26954")]
	public async Task When_Added_While_The_Old_Parent_Unloads()
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p = new StackPanel { Name = "p" };
		var root = await Host(q, p);
		Exception? error = null;
		var raised = false;
		q.Unloaded += (s, e) =>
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

		root.Children.Remove(q);
		await WindowHelper.WaitFor(() => raised);

		AssertAlreadyChildError(error);
		AssertChildren(p);
		AssertChildren(q, x);
	}

	// ---- What "has a parent" means: a live parent that still lists the element ----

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

	[TestMethod]
	public async Task When_The_Old_Panel_Was_Collected_Then_The_Element_Can_Be_Added()
	{
		var x = B("x");
		var p = new StackPanel { Name = "p" };
		await Host(p);
		var oldParent = PutInThrowawayPanel(x);
		await CollectOldParent(oldParent);

		p.Children.Add(x);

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
	// throws there (measured). Uno leaves that header empty and shows the item.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_Pivot_Item_Is_An_Element()
	{
		var x = B("x");
		var pivot = new Pivot { Items = { x } };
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
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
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

		await WindowHelper.WaitFor(() => x.IsLoaded, message: "x is not shown in the new list");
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

		if (kind == "Popup" && _parentOutsideTheTreeLetsGo)
		{
			// A closed popup's child is outside the live tree: it lets go, while its property keeps naming the element.
			set();
			Assert.AreSame(x, second());
			Assert.AreSame(x, first());
			return;
		}

		AssertPropertyRejects(set);

		Assert.AreSame(x, first());
		Assert.IsNull(second());
		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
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

	[TestMethod]
	public async Task When_The_Old_Border_Was_Collected_Then_The_Element_Can_Be_Content()
	{
		var x = B("x");
		var cc = new ContentControl();
		await Host(cc);
		var oldParent = PutInThrowawayBorder(x);
		await CollectOldParent(oldParent);

		cc.Content = x;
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

	// The repeater takes the radio buttons that wrapped the old items out of the tree, so they let go of them, and each
	// item moves to its new radio button. WinUI itself raises 0x800F1000 as unhandled here and the app ends (measured).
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
	public Task When_A_ComboBox_Gets_Its_Element_Items_Again() => ComboBoxGetsItsElementsAgain(throughDisplayMemberPath: false);

	// The same with the elements reached through DisplayMemberPath. Uno-only: WinUI shows the path's value through a
	// template and never places the element (measured).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public Task When_A_ComboBox_Gets_Its_DisplayMemberPath_Elements_Again() => ComboBoxGetsItsElementsAgain(throughDisplayMemberPath: true);

	private static async Task ComboBoxGetsItsElementsAgain(bool throughDisplayMemberPath)
	{
		var elements = Enumerable.Range(0, 3).Select(i => B("c" + i)).ToArray();
		var items = throughDisplayMemberPath ? elements.Select(e => (object)new ValueHolder { Value = e }).ToArray() : elements;
		var comboBox = new ComboBox { ItemsSource = items, DisplayMemberPath = throughDisplayMemberPath ? nameof(ValueHolder.Value) : "" };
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
			await WindowHelper.WaitFor(() => elements[1].IsLoaded && IsInside(elements[1], comboBox), message: "The selected element is not in the selection box");

			comboBox.IsDropDownOpen = true;
			await WaitForEachInItsItem(comboBox, elements, items);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	// An item whose DisplayMemberPath points at an element that already has a parent: its container stays empty, the
	// element stays where it is, and the other containers are prepared. Uno-only: WinUI shows the path's value through a
	// template and never places the element (measured).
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
		var list = new ListView { Height = 200, DisplayMemberPath = nameof(ValueHolder.Value), ItemsSource = items };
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

		await WindowHelper.WaitFor(() => z.IsLoaded, timeoutMS: 3000, message: "The item after the rejected one is not shown");

		Assert.IsTrue(IsInside(z, (UIElement)list.ContainerFromIndex(1)), "The second item's container doesn't show its element");
		Assert.IsNull(((ContentControl)list.ContainerFromIndex(0)).Content);
		AssertChildren(q, x);
		AssertParent(q, x);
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
	private static async Task WaitForEachInItsItem(ComboBox comboBox, FrameworkElement[] elements, object[]? items = null)
	{
		await WindowHelper.WaitFor(
			() => elements.Select((element, i) => (element, item: items?[i] ?? element))
				.All(e => e.element.IsLoaded && comboBox.ContainerFromItem(e.item) is ComboBoxItem container && IsInside(e.element, container)),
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

	// A view the app keeps from a page it navigated away from: its old parent is outside the live tree, so it lets go of
	// it, whether or not a garbage collection ran (WinUI rejects it until one did, and when the page is still referenced).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("Dropped")]
	[DataRow("DroppedAndCollected")]
	[DataRow("StillReferenced")]
	public async Task When_A_View_Of_A_Page_That_Left_Is_Added_Elsewhere(string state)
	{
		var shared = B("shared");
		var frame = new Frame();
		await Host(frame);
		var oldGrid = await ShowAndLeave(frame, shared);
		if (state != "StillReferenced")
		{
			oldGrid = null;
		}

		if (state == "DroppedAndCollected")
		{
			for (var i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				await WindowHelper.WaitForIdle();
			}
		}

		var grid = new Grid { Name = "new" };
		((Page)frame.Content).Content = grid;
		await WindowHelper.WaitForIdle();

		grid.Children.Add(shared);
		await WindowHelper.WaitForIdle();

		AssertChildren(grid, shared);
		Assert.IsTrue(shared.IsLoaded);
		if (oldGrid is not null)
		{
			Assert.AreEqual(0, oldGrid.Children.Count, "The old page's grid still lists the view");
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task<Grid?> ShowAndLeave(Frame frame, UIElement view)
	{
		var grid = new Grid { Name = "old", Children = { view } };
		frame.Content = new Page { Content = grid };
		await WindowHelper.WaitForIdle();
		frame.Content = new Page();
		await WindowHelper.WaitForIdle();
		return grid;
	}
}
