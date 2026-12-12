using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// An element has one parent. Giving it a second one throws before anything changes, as on WinUI (measured natively):
// a children collection reports COMException 0x800F1000, a content property ArgumentException (E_INVALIDARG).
[TestClass]
[RunsOnUIThread]
public class Given_ElementAlreadyChild
{
	private const int E_ALREADY_CHILD = unchecked((int)0x800F1000);

	private static Border B(string name) => new Border { Name = name, Width = 10, Height = 10 };

	// An old parent outside the live tree: WinUI rejects the element (unless a garbage collection took that parent);
	// Uno's old parent lets go of it either way (RULES.md, "deterministic").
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
		var e = Assert.ThrowsExactly<COMException>(add);
		Assert.AreEqual(E_ALREADY_CHILD, e.HResult);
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
	public async Task When_Panel_Moves_Its_Own_Child()
	{
		var a = B("a");
		var x = B("x");
		var p = new StackPanel { Name = "p", Children = { a, x } };
		await Host(p);

		p.Children.Move(1, 0);

		AssertChildren(p, x, a);
	}

	[TestMethod]
	[DataRow("Grid")]
	[DataRow("Canvas")]
	[DataRow("RelativePanel")]
	public async Task When_Other_Panel_Kinds_Get_A_Child_Of_Another_Panel(string kind)
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		Panel p = kind switch { "Grid" => new Grid(), "Canvas" => new Canvas(), _ => new RelativePanel() };
		p.Name = "p";
		await Host(q, p);

		AssertCollectionRejects(() => p.Children.Add(x));

		AssertChildren(p);
		AssertChildren(q, x);
		AssertParent(q, x);
	}

	[TestMethod]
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
	public async Task When_Panel_Gets_The_Child_Of_A_Border_Not_In_The_Tree()
	{
		var x = B("x");
		var border = new Border { Child = x };
		var p = new StackPanel { Name = "p" };
		await Host(p);

		if (_parentOutsideTheTreeLetsGo)
		{
			p.Children.Add(x);
			AssertChildren(p, x);
			Assert.AreSame(p, VisualTreeHelper.GetParent(x));
			return;
		}

		AssertCollectionRejects(() => p.Children.Add(x));

		AssertChildren(p);
		Assert.AreSame(x, border.Child);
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
			// A closed popup's child is outside the live tree.
			set();
			Assert.AreSame(x, second());
			return;
		}

		AssertPropertyRejects(set);

		Assert.AreSame(x, first());
		Assert.IsNull(second());
		Assert.AreSame(parent, VisualTreeHelper.GetParent(x));
	}

	[TestMethod]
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

	[TestMethod]
	public async Task When_ItemsControl_Item_Is_Set_To_Itself()
	{
		var i0 = B("i0");
		var items = new ItemsControl { Items = { i0 } };
		await Host(items);

		AssertCollectionRejects(() => items.Items[0] = items.Items[0]);

		Assert.AreSame(i0, items.Items[0]);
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

	// The content properties check the element with a coercion, which compares the old and new values as the property
	// system does: by reference, so an app's Equals override isn't called (here it fails on a foreign type).
	[TestMethod]
	public async Task When_Content_Switches_Between_Objects_Whose_Equals_Rejects_Other_Types()
	{
		var first = new StrictEquals();
		var second = new OtherContent();
		var cc = new ContentControl { Content = first };
		await Host(cc);

		cc.Content = second;
		await WindowHelper.WaitForIdle();

		Assert.AreSame(second, cc.Content);
		Assert.AreEqual(0, first.EqualsCalls);
	}

	private sealed class StrictEquals
	{
		public int EqualsCalls;

		public override bool Equals(object? obj)
		{
			EqualsCalls++;
			return ReferenceEquals(this, (StrictEquals)obj!);
		}

		public override int GetHashCode() => 0;
	}

	private sealed class OtherContent
	{
	}

	[TestMethod]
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

		Assert.IsInstanceOfType<COMException>(error);
		Assert.AreEqual(E_ALREADY_CHILD, error!.HResult);
		AssertChildren(p);
		AssertChildren(q, x);
	}

	[TestMethod]
	public async Task When_Two_ContentControls_Bind_To_The_Same_Element()
	{
		// The second binding fails like a direct set; the binding reports it rather than throwing.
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
		Assert.IsNull(second.Content);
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

	// ---- What "has a parent" means: a live parent that still lists the element ----

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference PutInThrowawayPanel(UIElement x) => new WeakReference(new StackPanel { Children = { x } });

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference PutInThrowawayBorder(UIElement x) => new WeakReference(new Border { Child = x });

	private static async Task CollectOrSkip(WeakReference oldParent)
	{
		for (var i = 0; i < 10 && oldParent.IsAlive; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			await Task.Delay(50);
		}

		if (oldParent.IsAlive)
		{
			Assert.Inconclusive("The old parent could not be collected.");
		}
	}

	[TestMethod]
	public async Task When_The_Old_Panel_Was_Collected_Then_The_Element_Can_Be_Added()
	{
		var x = B("x");
		var p = new StackPanel { Name = "p" };
		await Host(p);
		var oldParent = PutInThrowawayPanel(x);
		await CollectOrSkip(oldParent);

		p.Children.Add(x);

		AssertChildren(p, x);
		AssertParent(p, x);
	}

	[TestMethod]
	public async Task When_The_Old_Border_Was_Collected_Then_The_Element_Can_Be_Content()
	{
		var x = B("x");
		var cc = new ContentControl();
		await Host(cc);
		var oldParent = PutInThrowawayBorder(x);
		await CollectOrSkip(oldParent);

		cc.Content = x;
		await WindowHelper.WaitForIdle();

		Assert.AreSame(x, cc.Content);
		await WindowHelper.WaitFor(() => x.IsLoaded);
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

	// A ContentPresenter that has not been in the tree has not presented its content on WinUI, so another parent can
	// take it (measured). Uno's presenter shows its content as soon as it is set, and gives it up (as WinUI's
	// PerformEmergencyInvalidation does for a presenter outside the live tree).
	[TestMethod]
	public async Task When_Panel_Gets_The_Content_Of_A_Presenter_Never_In_The_Tree()
	{
		var x = B("x");
		var presenter = new ContentPresenter { Content = x };
		var p = new StackPanel { Name = "p" };
		await Host(p);

		p.Children.Add(x);

		AssertChildren(p, x);
		AssertParent(p, x);
		Assert.AreSame(x, presenter.Content);
	}

	// ---- Uno's own controls: the old holder lets go first ----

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
		AssertParent(grid, dialog);
	}

	// A host that lets go of the dialog while it is shown doesn't get it back when it hides (WinUI keeps the dialog in place,
	// so the host's change removes it for good).
	[TestMethod]
	[DataRow("PanelCleared")]
	[DataRow("BorderChildReplaced")]
	[DataRow("ContentControlContentReplaced")]
	public async Task When_A_ContentDialog_Host_Lets_Go_Of_It_While_It_Is_Shown(string change)
	{
		var dialog = new ContentDialog { Title = "t", Content = "c", CloseButtonText = "x" };
		var other = B("other");
		var grid = new Grid { Name = "g" };
		var border = new Border { Name = "b" };
		var cc = new ContentControl { Name = "cc" };
		switch (change)
		{
			case "PanelCleared":
				grid.Children.Add(B("a"));
				grid.Children.Add(dialog);
				break;
			case "BorderChildReplaced":
				border.Child = dialog;
				break;
			default:
				cc.Content = dialog;
				break;
		}

		await Host(grid, border, cc);

		var showing = dialog.ShowAsync();
		await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(grid.XamlRoot).Count > 0);
		switch (change)
		{
			case "PanelCleared":
				grid.Children.Clear();
				break;
			case "BorderChildReplaced":
				border.Child = other;
				break;
			default:
				cc.Content = other;
				break;
		}

		dialog.Hide();
		await showing;
		await WindowHelper.WaitForIdle();

		Assert.IsNull(VisualTreeHelper.GetParent(dialog), "The dialog went back into a host that let go of it");
		Assert.AreEqual(0, grid.Children.Count);
		if (change != "PanelCleared")
		{
			await WindowHelper.WaitFor(() => other.IsLoaded, timeoutMS: 3000, message: "The host's new content is not shown");
			Assert.IsTrue(IsInside(other, change == "BorderChildReplaced" ? border : cc), "The host's new content is not in the host");
		}
	}

	// Siblings added to or removed from the host while the dialog is shown don't concern it: it goes back to its place,
	// where WinUI keeps it.
	[TestMethod]
	[DataRow("Appended")]
	[DataRow("InsertedFirst")]
	[DataRow("RemovedBefore")]
	public async Task When_A_Sibling_Changes_In_The_Host_Of_A_Shown_ContentDialog(string change)
	{
		var dialog = new ContentDialog { Title = "t", Content = "c", CloseButtonText = "x" };
		var a = B("a");
		var c = B("c");
		var s = B("s");
		var grid = new Grid { Name = "g", Children = { a, dialog, c } };
		await Host(grid);

		var showing = dialog.ShowAsync();
		await WindowHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(grid.XamlRoot).Count > 0);
		switch (change)
		{
			case "Appended":
				grid.Children.Add(s);
				break;
			case "InsertedFirst":
				grid.Children.Insert(0, s);
				break;
			default:
				grid.Children.Remove(a);
				break;
		}

		dialog.Hide();
		await showing;
		await WindowHelper.WaitForIdle();

		UIElement[] expected = change switch
		{
			"Appended" => new UIElement[] { a, dialog, c, s },
			"InsertedFirst" => new UIElement[] { s, a, dialog, c },
			_ => new UIElement[] { dialog, c },
		};
		AssertChildren(grid, expected);
		AssertParent(grid, dialog);
	}

	// A ComboBox's selection box shows the selected element while the dropdown is closed: every item is shown again when
	// the dropdown opens after the selection changed, as on WinUI (measured).
	[TestMethod]
	public async Task When_A_ComboBox_With_Element_Items_Changes_Its_Selection()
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
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
			comboBox.SelectedIndex = 2;
			await WindowHelper.WaitForIdle();
			comboBox.IsDropDownOpen = true;

			await WindowHelper.WaitFor(
				() => items.All(item => item.IsLoaded),
				timeoutMS: 3000,
				message: "An item is not shown in the dropdown after the selection changed");
			Assert.AreSame(items[2], comboBox.SelectedItem);
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_A_Pivot_With_Element_Headers_Gets_An_Item()
	{
		var h1 = B("h1");
		var h2 = B("h2");
		var pivot = new Pivot { Items = { new PivotItem { Header = h1, Content = "one" } } };
		await Host(pivot);

		pivot.Items.Add(new PivotItem { Header = h2, Content = "two" });
		await WindowHelper.WaitForIdle();

		await WindowHelper.WaitFor(() => h1.IsLoaded && h2.IsLoaded);
	}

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
		await WindowHelper.WaitForIdle();

		Assert.AreSame(a, flip.ContainerFromIndex(1) is ContentControl container ? container.Content : null);
		Assert.IsNotNull(VisualTreeHelper.GetParent(a));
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

	// ---- Bindings ----

	[TestMethod]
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

	// The property takes the element; the template's presenter, which the property is template-bound to, rejects it.
	[TestMethod]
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

		AssertChildren(q, x);
		AssertParent(q, x);
	}

	// ---- Flyout ----

	[TestMethod]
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

#if HAS_UNO
	// FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent off: every path moves the element, as before Uno threw.
	[TestMethod]
	[DataRow("Panel.Children.Add")]
	[DataRow("Panel.Children[0]")]
	[DataRow("ItemsControl.Items.Add")]
	[DataRow("Border.Child")]
	[DataRow("ContentControl.Content")]
	[DataRow("Binding")]
	[DataRow("SplitView.Content")]
	public async Task When_Throwing_Is_Turned_Off_Then_The_Element_Moves(string path)
	{
		var x = B("x");
		var q = new StackPanel { Name = "q", Children = { x } };
		var p0 = B("p0");
		var p = new StackPanel { Name = "p", Children = { p0 } };
		var ic = new ItemsControl();
		var border = new Border();
		var cc = new ContentControl();
		var splitView = new SplitView { Width = 200, Height = 100 };
		FrameworkElement target = path switch
		{
			"ItemsControl.Items.Add" => ic,
			"Border.Child" => border,
			"ContentControl.Content" or "Binding" => cc,
			"SplitView.Content" => splitView,
			_ => p,
		};
		await Host(q, target);

		FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent = false;
		try
		{
			switch (path)
			{
				case "Panel.Children.Add": p.Children.Add(x); break;
				case "Panel.Children[0]": p.Children[0] = x; break;
				case "ItemsControl.Items.Add": ic.Items.Add(x); break;
				case "Border.Child": border.Child = x; break;
				case "ContentControl.Content": cc.Content = x; break;
				case "Binding": cc.SetBinding(ContentControl.ContentProperty, new Binding { Source = x }); break;
				default: splitView.Content = x; break;
			}

			await WindowHelper.WaitForIdle();
		}
		finally
		{
			FeatureConfiguration.UIElement.ThrowWhenElementAlreadyHasParent = true;
		}

		Assert.AreEqual(0, q.Children.Count, "The old parent still lists the element");
		Assert.IsTrue(x.IsLoaded, "The element is not shown in its new place");
		Assert.IsTrue(IsInside(x, target), "The element is not in its new place");
		if (path.StartsWith("Panel", StringComparison.Ordinal))
		{
			AssertChildren(p, path == "Panel.Children.Add" ? new UIElement[] { p0, x } : new UIElement[] { x });
		}
	}

#endif
}
