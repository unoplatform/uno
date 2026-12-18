using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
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
#if HAS_UNO
using Uno.Foundation.Logging;
#endif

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

	private const string PresentationNamespace = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";

	private const string XamlNamespace = "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

	// A ContentTemplate that shows its templated parent's Content.
	private static DataTemplate ShowsTemplatedParentContent(string panel = "Grid") => (DataTemplate)XamlReader.Load(
		$"<DataTemplate {PresentationNamespace}><{panel}>"
		+ "<ContentPresenter Content='{Binding Content, RelativeSource={RelativeSource TemplatedParent}}' />"
		+ $"</{panel}></DataTemplate>");

	// Runs each step with layout passes (WinUI's WaitForIdle doesn't lay out). After a step, nothing was thrown (also not
	// as an unhandled error), the element it names is shown and the one it lets go of has no parent.
	private static async Task RunContentSteps(FrameworkElement root, params (string Name, Action Act, FrameworkElement? Shown, FrameworkElement? LetGo)[] steps)
	{
		foreach (var (name, act, shown, letGo) in steps)
		{
			Exception? error = null;
			void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
			{
				error ??= e.Exception;
				e.Handled = true;
			}

			Application.Current.UnhandledException += OnUnhandled;
			try
			{
				act();
				for (var i = 0; i < 3; i++)
				{
					await WindowHelper.WaitForIdle();
					root.UpdateLayout();
					await Task.Delay(50);
				}
			}
			catch (Exception e)
			{
				error ??= e;
			}
			finally
			{
				Application.Current.UnhandledException -= OnUnhandled;
			}

			Assert.IsNull(error, $"{name}: {error}");
			if (shown is not null)
			{
				Assert.IsTrue(shown.IsLoaded && IsInside(shown, root), $"{name}: {shown.Name} is shown");
			}

			if (letGo is not null)
			{
				Assert.IsNull(VisualTreeHelper.GetParent(letGo), $"{name}: {letGo.Name} is let go");
			}
		}
	}

	// The template root stays when Content changes and its presenter shows the new element, as on WinUI (measured):
	// CContentPresenter::Content only invalidates the tree when no ContentTemplate or selected template is in use.
	[TestMethod]
	[DataRow("ContentControl", "Nothing")]
	[DataRow("ContentControl", "Text")]
	[DataRow("ContentControl", "Element")]
	[DataRow("ContentPresenter", "Nothing")]
	[DataRow("ContentPresenter", "Element")]
	public async Task When_A_Content_Template_Shows_The_Templated_Parent_Content_Then_Each_Element_Is_Shown(string kind, string first)
	{
		var template = ShowsTemplatedParentContent();
		var cc = new ContentControl { ContentTemplate = template };
		var cp = new ContentPresenter { ContentTemplate = template };
		FrameworkElement host = kind == "ContentPresenter" ? cp : cc;
		void Set(object? value)
		{
			if (host == cp)
			{
				cp.Content = value;
			}
			else
			{
				cc.Content = value;
			}
		}

		var e0 = B("e0");
		Set(first switch { "Text" => "text", "Element" => e0, _ => null });
		var root = new Border { Width = 100, Height = 100, Child = host };
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, first == "Element" ? e0 : null, null));
		DependencyObject TemplateRoot() => host == cp ? VisualTreeHelper.GetChild(cp, 0) : cc.ContentTemplateRoot;
		var templateRoot = TemplateRoot();
		Assert.IsInstanceOfType(templateRoot, typeof(Grid), "premise: the template is shown");

		var e1 = B("e1");
		var e2 = B("e2");
		var e3 = B("e3");
		await RunContentSteps(
			root,
			("e1", () => Set(e1), e1, null),
			("text", () => Set("text"), null, e1),
			("e2", () => Set(e2), e2, null),
			("e3", () => Set(e3), e3, e2),
			("e2 again", () => Set(e2), e2, e3));

		Assert.AreSame(templateRoot, TemplateRoot(), "the template root stays");
	}

	// A template that makes nothing: Uno then shows the element itself, where WinUI shows nothing. New Content lets go of
	// the old element, so it can go elsewhere.
	[TestMethod]
	public async Task When_The_Content_Template_Makes_Nothing_Then_New_Content_Lets_Go_Of_The_Old_One()
	{
		var e0 = B("e0");
		var e1 = B("e1");
		var cc = new ContentControl { ContentTemplate = (DataTemplate)XamlReader.Load($"<DataTemplate {PresentationNamespace} />"), Content = e0 };
		var host = await Host(cc);
		cc.UpdateLayout();

		cc.Content = e1;
		await WindowHelper.WaitForIdle();
		cc.UpdateLayout();

		// WinUI's GetParent only reports a parent in the live tree (VisualTreeHelper::GetParentStaticPrivate).
		var border = new Border { Child = e0 };
		host.Children.Add(border);
		AssertParent(border, e0);
	}

	// The same template: the placeholder for text gives way to an element (WinUI shows nothing for either).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_The_Content_Template_Makes_Nothing_Then_An_Element_Replaces_Text()
	{
		var e0 = B("e0");
		var e1 = B("e1");
		var cc = new ContentControl { ContentTemplate = (DataTemplate)XamlReader.Load($"<DataTemplate {PresentationNamespace} />"), Content = "text" };
		var root = new Border { Width = 100, Height = 100, Child = cc };
		await RunContentSteps(
			root,
			("load", () => WindowHelper.WindowContent = root, null, null),
			("e0", () => cc.Content = e0, e0, null),
			("text", () => cc.Content = "text", null, e0),
			("e1", () => cc.Content = e1, e1, null));
	}

	// The template that is dropped only when the next one is resolved lets go of the element before that one takes it.
	[TestMethod]
	[DataRow("ContentControl", "Selector")]
	[DataRow("ContentControl", "NoSelector")]
	[DataRow("ContentPresenter", "Selector")]
	[DataRow("ContentPresenter", "NoSelector")]
	public async Task When_The_Content_Template_Selector_Changes_Then_The_Element_Is_Shown(string kind, string first)
	{
		var t1 = ShowsTemplatedParentContent();
		var t2 = ShowsTemplatedParentContent("Border");
		var s1 = first == "Selector" ? new ButtonTemplateSelector { Other = t1, ForButton = t1 } : null;
		var s2 = new ButtonTemplateSelector { Other = t2, ForButton = t2 };
		var e0 = B("e0");
		var e1 = B("e1");
		var isPresenter = kind == "ContentPresenter";
		var cc = new ContentControl { ContentTemplateSelector = s1, Content = isPresenter ? null : e0 };
		var cp = new ContentPresenter { ContentTemplateSelector = s1, Content = isPresenter ? e0 : null };
		var root = new Border { Width = 100, Height = 100, Child = isPresenter ? cp : cc };
		await RunContentSteps(
			root,
			("load", () => WindowHelper.WindowContent = root, e0, null),
			("s2", () => root.Child.SetValue(isPresenter ? ContentPresenter.ContentTemplateSelectorProperty : ContentControl.ContentTemplateSelectorProperty, s2), e0, null),
			("e1", () => root.Child.SetValue(isPresenter ? ContentPresenter.ContentProperty : ContentControl.ContentProperty, e1), e1, e0));
	}

	// A collapsed presenter resolves its template when it is shown again, after its Content changed.
	[TestMethod]
	[DataRow("OtherTemplate")]
	[DataRow("NoTemplate")]
	[DataRow("SameTemplate")]
	public async Task When_The_Content_Changes_While_The_Presenter_Is_Collapsed_Then_The_Element_Is_Shown(string forButton)
	{
		var t1 = ShowsTemplatedParentContent();
		var selector = new ButtonTemplateSelector
		{
			Other = t1,
			ForButton = forButton switch { "OtherTemplate" => ShowsTemplatedParentContent("Border"), "SameTemplate" => t1, _ => null },
		};
		var e0 = B("e0");
		var b1 = new Button { Name = "b1", Content = "b1" };
		var cp = new ContentPresenter { ContentTemplateSelector = selector, Content = e0 };
		var root = new Border { Width = 100, Height = 100, Child = cp };
		await RunContentSteps(
			root,
			("load", () => WindowHelper.WindowContent = root, e0, null),
			("collapsed", () => cp.Visibility = Visibility.Collapsed, null, null),
			("b1", () => cp.Content = b1, null, null),
			("visible", () => cp.Visibility = Visibility.Visible, b1, e0));
	}

	// A dropped template root lets go of an element that any content property in it showed through a binding to the
	// templated parent, not only a presenter: a UserControl's Content, an open Popup's Child and a presenter in that child
	// too. A property that isn't a content property keeps its value (Tag). On WinUI the dropped
	// root keeps following the presenter, and a ContentTemplate change while it shows an element ends the app (both measured
	// with a presenter), so the rows are Uno only.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("UserControl", "Template")]
	[DataRow("UserControl", "Selector")]
	[DataRow("Popup", "Template")]
	[DataRow("Popup", "Selector")]
	[DataRow("PopupPresenter", "Template")]
	[DataRow("PopupPresenter", "Selector")]
	public async Task When_A_Dropped_Content_Template_Showed_An_Element_In_Another_Content_Property_Then_It_Is_Free(string holder, string how)
	{
		const string Bound = "{Binding Content, RelativeSource={RelativeSource TemplatedParent}}";
		var part = holder switch
		{
			"Popup" => $"<Popup x:Name='part' Tag='{Bound}' Child='{Bound}' />",
			"PopupPresenter" => $"<Popup x:Name='part' Tag='{Bound}'><ContentPresenter Content='{Bound}' /></Popup>",
			_ => $"<UserControl x:Name='part' Tag='{Bound}' Content='{Bound}' />",
		};
		DataTemplate Template(string panel) => (DataTemplate)XamlReader.Load($"<DataTemplate {PresentationNamespace} {XamlNamespace}><{panel}>{part}</{panel}></DataTemplate>");

		var t1 = Template("Grid");
		var t2 = Template("StackPanel");
		var e0 = B("e0");
		var e1 = B("e1");
		var b1 = new Button { Name = "b1", Content = "b1" };
		var cc = new ContentControl { Content = e0 };
		if (how == "Selector")
		{
			cc.ContentTemplateSelector = new ButtonTemplateSelector { Other = t1, ForButton = t2 };
		}
		else
		{
			cc.ContentTemplate = t1;
		}

		var panel = new StackPanel();
		var root = new StackPanel { Width = 100, Height = 100, Children = { cc, panel } };
		var popups = new List<Popup>();

		// Each template's popup is opened once it is built, and closed at the end.
		async Task OpenPopup()
		{
			if (FindDescendant<Popup>(cc, "part") is { } popup && !popups.Contains(popup))
			{
				popups.Add(popup);
				popup.XamlRoot = cc.XamlRoot;
				popup.IsOpen = true;
				await WindowHelper.WaitForIdle();
			}
		}

		// A popup's child isn't under the control in the visual tree: the element is shown by the current template's popup.
		bool Shows(FrameworkElement element)
		{
			if (!element.IsLoaded)
			{
				return false;
			}

			if (holder == "UserControl")
			{
				return IsInside(element, cc);
			}

			return FindDescendant<Popup>(cc, "part")?.Child is { } popupChild && (popupChild == element || IsInside(element, popupChild));
		}

		try
		{
			await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null));
			await OpenPopup();
			Assert.IsTrue(Shows(e0), "premise: the template shows e0");
			var firstPart = FindDescendant<FrameworkElement>(cc, "part");

			if (how == "Template")
			{
				await RunContentSteps(root, ("t2", () => cc.ContentTemplate = t2, null, null));
				await OpenPopup();
				Assert.IsTrue(Shows(e0), "t2: the new root shows e0");
				await RunContentSteps(root, ("e1", () => cc.Content = e1, null, e0));
				Assert.IsTrue(Shows(e1), "e1 is shown");
			}
			else
			{
				await RunContentSteps(root, ("b1", () => cc.Content = b1, null, e0));
				await OpenPopup();
				Assert.IsTrue(Shows(b1), "b1: the other template shows it");
				await RunContentSteps(root, ("e1", () => cc.Content = e1, null, b1));
				await OpenPopup();
				Assert.IsTrue(Shows(e1), "e1 is shown");
			}

			await RunContentSteps(root, ("moved", () => panel.Children.Add(how == "Template" ? e0 : b1), how == "Template" ? e0 : b1, null));
			Assert.AreSame(e0, firstPart?.Tag, "the dropped part keeps its Tag");
			Assert.IsNull(HeldBy(firstPart), "the dropped part lets go and no longer follows Content");
		}
		finally
		{
			foreach (var popup in popups)
			{
				popup.IsOpen = false;
			}
		}
	}

	// Two presenters in a template show the same Content, one of them collapsed: the visible one shows the element and the
	// collapsed one takes nothing, as on WinUI, where a presenter takes its element only when it is measured (measured too).
	[TestMethod]
	[DataRow("ControlTemplate", "VisibleFirst")]
	[DataRow("ControlTemplate", "CollapsedFirst")]
	[DataRow("DataTemplate", "VisibleFirst")]
	[DataRow("DataTemplate", "CollapsedFirst")]
	public async Task When_Two_Presenters_Show_The_Same_Content_Then_The_Visible_One_Shows_It(string template, string order)
	{
		var (cc, root) = CreateTwoPresenters(template, order);
		var e0 = B("e0");
		var e1 = B("e1");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var (visible, collapsed) = FindTwoPresenters(cc);
		Assert.AreSame(visible, VisualTreeHelper.GetParent(e0), "e0: the visible presenter shows it");
		await RunContentSteps(root, ("e1", () => cc.Content = e1, e1, e0));
		Assert.AreSame(visible, VisualTreeHelper.GetParent(e1), "e1: the visible presenter shows it");
		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(collapsed), "the collapsed presenter takes nothing");
	}

	// When the two presenters swap visibility, the newly visible one takes the element from the collapsed one at once, in
	// whichever order a visual state sets the two. On WinUI the next layout fails with E_INVALIDARG, which ends the app
	// (measured), so the rows are Uno only.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ControlTemplate", "HideFirst")]
	[DataRow("ControlTemplate", "ShowFirst")]
	[DataRow("DataTemplate", "HideFirst")]
	[DataRow("DataTemplate", "ShowFirst")]
	public async Task When_Two_Presenters_Of_The_Same_Content_Swap_Then_The_Element_Is_Shown_At_Once(string template, string how)
	{
		var (cc, root) = CreateTwoPresenters(template, "VisibleFirst");
		var e0 = B("e0");
		var e1 = B("e1");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var (a, b) = FindTwoPresenters(cc);

		void Swap(ContentPresenter show, ContentPresenter hide)
		{
			if (how == "ShowFirst")
			{
				show.Visibility = Visibility.Visible;
				hide.Visibility = Visibility.Collapsed;
			}
			else
			{
				hide.Visibility = Visibility.Collapsed;
				show.Visibility = Visibility.Visible;
			}
		}

		await RunContentSteps(root, ("swap", () => Swap(b, a), e0, null));
		Assert.AreSame(b, VisualTreeHelper.GetParent(e0), "swap: the newly visible presenter shows e0");
		await RunContentSteps(root, ("e1", () => cc.Content = e1, e1, e0));
		Assert.AreSame(b, VisualTreeHelper.GetParent(e1), "e1: the visible presenter shows it");
		await RunContentSteps(root, ("swap back", () => Swap(a, b), e1, null));
		Assert.AreSame(a, VisualTreeHelper.GetParent(e1), "swap back: the first presenter shows e1 again");
		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(b), "swap back: the collapsed presenter let go");
	}

	// The new presenter is shown, and laid out, before the old one is collapsed (as a storyboard that collapses it later does): it
	// shows the element once the old one is collapsed. WinUI's layout fails with E_INVALIDARG while both are visible (from source).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ControlTemplate")]
	[DataRow("DataTemplate")]
	public async Task When_The_Old_Presenter_Is_Collapsed_After_A_Layout_Then_The_New_One_Shows_The_Element(string template)
	{
		var (cc, root) = CreateTwoPresenters(template, "VisibleFirst");
		var e0 = B("e0");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var (a, b) = FindTwoPresenters(cc);
		await RunContentSteps(
			root,
			("b shown", () => b.Visibility = Visibility.Visible, e0, null),
			("a collapsed", () => a.Visibility = Visibility.Collapsed, e0, null));
		Assert.AreSame(b, VisualTreeHelper.GetParent(e0), "a collapsed: b shows e0");
	}

	// A hidden ContentControl still names the element that a Border took and gave up, so it shows it once it is visible, as on
	// WinUI (measured).
	[TestMethod]
	[DataRow("Self", false)]
	[DataRow("Self", true)]
	[DataRow("Panel", false)]
	[DataRow("Panel", true)]
	public async Task When_A_Hidden_Holder_Lends_Its_Element_Then_It_Shows_It_When_Visible(string hidden, bool layoutBetween)
	{
		var x = B("x");
		var holder = new ContentControl();
		var panel = new StackPanel { Children = { holder } };
		var border = new Border();
		await Host(panel, border);
		FrameworkElement hiddenElement = hidden == "Self" ? holder : panel;
		hiddenElement.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();

		holder.Content = x;
		if (layoutBetween)
		{
			await WindowHelper.WaitForIdle();
		}

		border.Child = x;
		if (layoutBetween)
		{
			await WindowHelper.WaitForIdle();
		}

		border.Child = null;
		hiddenElement.Visibility = Visibility.Visible;
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "the visible holder doesn't show its element");
		Assert.AreSame(x, holder.Content);
	}

	// The same for a holder that isn't a direct child of what is collapsed: one that lent its element (Lent), also when its
	// ContentTemplate is set and cleared meanwhile (LentWithTemplate), and one that was given the element while another presenter
	// had it, which then let go of it (Refused) or was removed with it (HolderRemoved). As on WinUI (measured).
	[TestMethod]
	[DataRow("ContentPresenter", "Lent")]
	[DataRow("ContentControl", "Lent")]
	[DataRow("ListViewItem", "Lent")]
	[DataRow("ScrollViewer", "Lent")]
	[DataRow("ContentControl", "LentWithTemplate")]
	[DataRow("ContentPresenter", "Refused")]
	[DataRow("ContentControl", "Refused")]
	[DataRow("ContentPresenter", "HolderRemoved")]
	public async Task When_A_Holder_Deep_In_A_Collapsed_Panel_Is_Shown_Then_It_Shows_Its_Free_Element(string kind, string how)
	{
		var x = B("x");
		FrameworkElement holder = kind switch
		{
			"ContentPresenter" => new ContentPresenter(),
			"ListViewItem" => new ListViewItem(),
			"ScrollViewer" => new ScrollViewer(),
			_ => new ContentControl(),
		};
		var panel = new Border { Child = new Grid { Children = { holder } } };
		var border = new Border();
		var presenter = new ContentPresenter();
		var root = await Host(panel, border, presenter);
		panel.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();

		var isRefused = how is "Refused" or "HolderRemoved";
		if (isRefused)
		{
			presenter.Content = x;
		}

		if (holder is ContentPresenter holderPresenter)
		{
			holderPresenter.Content = x;
		}
		else
		{
			((ContentControl)holder).Content = x;
		}

		if (how == "HolderRemoved")
		{
			root.Children.Remove(presenter);
			panel.Visibility = Visibility.Visible;
			await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "the visible holder doesn't show the element of a removed one");
			return;
		}

		if (!isRefused)
		{
			border.Child = x;
		}

		await WindowHelper.WaitForIdle();
		if (how == "LentWithTemplate")
		{
			((ContentControl)holder).ContentTemplate = (DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid /></DataTemplate>");
			await WindowHelper.WaitForIdle();
			((ContentControl)holder).ContentTemplate = null;
			await WindowHelper.WaitForIdle();
		}

		border.Child = null;
		presenter.Content = null;
		await WindowHelper.WaitForIdle();
		panel.Visibility = Visibility.Visible;
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "the visible holder doesn't show its element");
	}

	// Whether layout has run since the first parent took the element makes no difference, except for a ContentPresenter, which only
	// has the element once it is measured. As on WinUI (measured).
	[TestMethod]
	[DataRow("Border", false)]
	[DataRow("Border", true)]
	[DataRow("StackPanel", false)]
	[DataRow("UserControl", false)]
	[DataRow("ContentPresenter", true)]
	public async Task When_A_Hidden_ContentControl_Is_Given_An_Element_Another_Parent_Took(string first, bool layoutBetween)
	{
		var x = B("x");
		var hidden = new ContentControl { Visibility = Visibility.Collapsed };
		FrameworkElement parent = first switch
		{
			"Border" => new Border(),
			"UserControl" => new UserControl(),
			"ContentPresenter" => new ContentPresenter(),
			_ => new StackPanel(),
		};
		await Host(parent, hidden);
		switch (parent)
		{
			case Border border: border.Child = x; break;
			case UserControl userControl: userControl.Content = x; break;
			case ContentPresenter presenter: presenter.Content = x; break;
			case Panel panel: panel.Children.Add(x); break;
		}

		if (layoutBetween)
		{
			// Not just idle: WinUI can be idle before the presenter is measured.
			await WindowHelper.WaitFor(() => x.ActualWidth > 0, message: "premise: the first parent shows it");
		}

		var error = Assert.ThrowsExactly<ArgumentException>(() => hidden.Content = x);
		Assert.AreEqual(unchecked((int)0x80070057), error.HResult);
		Assert.IsNull(hidden.Content);
		AssertParent(parent, x);
	}

	// A hidden holder that showed the element keeps it, also when something unrelated has invalidated the holder since, as on
	// WinUI (measured).
	[TestMethod]
	[DataRow("ContentPresenter", "Self", false)]
	[DataRow("ContentPresenter", "Panel", true)]
	[DataRow("ContentControl", "Self", true)]
	[DataRow("ContentControl", "Panel", true)]
	public async Task When_A_Hidden_Holder_That_Showed_Its_Element_Is_Invalidated_Then_It_Keeps_It(string kind, string hidden, bool layoutBetween)
	{
		var x = B("x");
		var border = new Border();
		FrameworkElement holder = kind == "ContentPresenter" ? new ContentPresenter { Content = x } : new ContentControl { Content = x };
		var panel = new StackPanel { Children = { holder } };
		await Host(panel, border);
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "premise: the holder shows it");
		(hidden == "Self" ? holder : panel).Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();

		if (holder is ContentPresenter presenter)
		{
			presenter.Padding = new Thickness(3);
		}
		else
		{
			((Control)holder).Padding = new Thickness(3);
		}

		if (layoutBetween)
		{
			await WindowHelper.WaitForIdle();
		}

		Assert.ThrowsExactly<ArgumentException>(() => border.Child = x);
		Assert.IsNull(border.Child);
	}

	// A panel takes the element of a hidden ContentControl only if layout never reached the ContentControl with that element, as on
	// WinUI (measured).
	[TestMethod]
	[DataRow("SetWhileHidden", true)]
	[DataRow("SetAndHidden", true)]
	[DataRow("SetAndShown", false)]
	public async Task When_A_Panel_Takes_The_Element_Of_A_Hidden_Holder(string how, bool isAccepted)
	{
		var x = B("x");
		var holder = new ContentControl();
		var panel = new StackPanel();
		await Host(holder, panel);
		if (how == "SetWhileHidden")
		{
			holder.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			holder.Content = x;
		}
		else
		{
			holder.Content = x;
			if (how == "SetAndShown")
			{
				await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "premise: the holder shows it");
			}

			holder.Visibility = Visibility.Collapsed;
		}

		await WindowHelper.WaitForIdle();
		if (!isAccepted)
		{
			AssertCollectionRejects(() => panel.Children.Add(x));
			Assert.AreEqual(0, panel.Children.Count);
			return;
		}

		panel.Children.Add(x);
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "the panel doesn't show the element");
		AssertParent(panel, x);
		Assert.AreSame(x, holder.Content);

		panel.Children.Clear();
		holder.Visibility = Visibility.Visible;
		await WindowHelper.WaitFor(() => x.IsLoaded && x.ActualWidth > 0, message: "the visible holder doesn't show its element");
	}

	// A collapsed presenter given an element that another presenter shows holds it as its Content, takes nothing from the
	// visible holder when shown, and shows it once it is free and the presenter is shown again. WinUI rejects the set (measured),
	// so the row is Uno only; the static shape above needs it, as each binding hands the element to both presenters.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_A_Collapsed_Presenter_Is_Given_A_Shown_Element_Then_It_Shows_It_Once_Free()
	{
		var e0 = B("e0");
		var holder = new ContentPresenter { Content = e0 };
		var other = new ContentPresenter { Visibility = Visibility.Collapsed };
		var root = new StackPanel { Width = 100, Height = 100, Children = { holder, other } };
		await RunContentSteps(
			root,
			("load", () => WindowHelper.WindowContent = root, e0, null),
			("other", () => other.Content = e0, e0, null));
		Assert.AreSame(holder, VisualTreeHelper.GetParent(e0), "other: the holder still shows e0");
		Assert.AreSame(e0, other.Content);

		// A presenter takes the element only from a collapsed one.
		await RunContentSteps(root, ("other shown", () => other.Visibility = Visibility.Visible, e0, null));
		Assert.AreSame(holder, VisualTreeHelper.GetParent(e0), "other shown: the visible holder keeps e0");
		await RunContentSteps(
			root,
			("other collapsed", () => other.Visibility = Visibility.Collapsed, e0, null),
			("holder cleared", () => holder.Content = null, null, e0),
			("other shown again", () => other.Visibility = Visibility.Visible, e0, null));
		Assert.AreSame(other, VisualTreeHelper.GetParent(e0), "other shown again: it shows e0");
	}

	// As above, but what hides the second holder is the panel around it, and it can be a ContentControl: a hidden holder never
	// gets measured, so on WinUI it never takes the element either (measured).
	[TestMethod]
	[DataRow("ControlTemplate", "VisibleFirst", "ContentPresenter")]
	[DataRow("ControlTemplate", "HiddenFirst", "ContentPresenter")]
	[DataRow("DataTemplate", "VisibleFirst", "ContentPresenter")]
	[DataRow("DataTemplate", "HiddenFirst", "ContentPresenter")]
	[DataRow("ControlTemplate", "VisibleFirst", "ContentControl")]
	[DataRow("ControlTemplate", "HiddenFirst", "ContentControl")]
	public async Task When_The_Second_Holder_Of_The_Same_Content_Is_In_A_Collapsed_Panel_Then_The_Visible_One_Shows_It(string template, string order, string second)
	{
		var (cc, root) = CreateTwoPanels(template, order, second);
		var e0 = B("e0");
		var e1 = B("e1");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var a = FindDescendant<ContentPresenter>(cc, "a");
		Assert.AreSame(a, VisualTreeHelper.GetParent(e0), "e0: the visible presenter shows it");
		await RunContentSteps(root, ("e1", () => cc.Content = e1, e1, e0));
		Assert.AreSame(a, VisualTreeHelper.GetParent(e1), "e1: the visible presenter shows it");
	}

	// When the two panels swap visibility, the presenter being shown takes the element, each time. WinUI's layout fails there
	// with E_INVALIDARG (measured), so the rows are Uno only.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ControlTemplate", "VisibleFirst", "HideFirst")]
	[DataRow("ControlTemplate", "HiddenFirst", "ShowFirst")]
	[DataRow("DataTemplate", "VisibleFirst", "ShowFirst")]
	[DataRow("DataTemplate", "HiddenFirst", "HideFirst")]
	public async Task When_Panels_With_Presenters_Of_The_Same_Content_Swap_Then_The_Element_Is_Shown_At_Once(string template, string order, string how)
	{
		var (cc, root) = CreateTwoPanels(template, order, "ContentPresenter");
		var e0 = B("e0");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var a = FindDescendant<ContentPresenter>(cc, "a") ?? throw new InvalidOperationException("no part a");
		var panelA = FindDescendant<Grid>(cc, "panelA") ?? throw new InvalidOperationException("no part panelA");
		var panelB = FindDescendant<Grid>(cc, "panelB") ?? throw new InvalidOperationException("no part panelB");

		for (var i = 0; i < 5; i++)
		{
			var (show, hide) = i % 2 == 0 ? (panelB, panelA) : (panelA, panelB);
			await RunContentSteps(root, ($"swap {i}", () =>
			{
				if (how == "ShowFirst")
				{
					show.Visibility = Visibility.Visible;
					hide.Visibility = Visibility.Collapsed;
				}
				else
				{
					hide.Visibility = Visibility.Collapsed;
					show.Visibility = Visibility.Visible;
				}
			}, e0, null));
			Assert.IsTrue(IsInside(e0, show), $"swap {i}: the presenter in the shown panel shows e0");
		}

		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(a), "the presenter in the collapsed panel let go");
	}

	// Two presenters of the same Content, the second one hidden: that is how two parts of a template take turns, so the hidden
	// one doesn't log that it can't show the element.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ControlTemplate", "VisibleFirst")]
	[DataRow("ControlTemplate", "HiddenFirst")]
	[DataRow("DataTemplate", "VisibleFirst")]
	[DataRow("DataTemplate", "HiddenFirst")]
	public async Task When_A_Hidden_Presenter_Cant_Show_The_Content_Then_It_Logs_Nothing(string template, string order)
	{
#if HAS_UNO
		using var log = new PresenterLog();
		var (cc, root) = CreateTwoPanels(template, order, "ContentPresenter");
		var e0 = B("e0");
		var e1 = B("e1");
		cc.Content = e0;
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, e0, null), ("e1", () => cc.Content = e1, e1, e0));

		Assert.AreEqual(0, log.Errors.Count, string.Join(Environment.NewLine, log.Errors));
#else
		await Task.CompletedTask;
#endif
	}

	// A visible one does: nothing else tells the app why it stays empty.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ControlTemplate")]
	[DataRow("DataTemplate")]
	public async Task When_A_Visible_Presenter_Cant_Show_The_Content_Then_It_Logs_It(string template)
	{
#if HAS_UNO
		using var log = new PresenterLog();
		var (cc, root) = CreateTwoPresenters(template, "VisibleFirst");
		var e0 = B("e0");
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null), ("e0", () => cc.Content = e0, e0, null));
		var (_, other) = FindTwoPresenters(cc);
		Assert.AreEqual(0, log.Errors.Count, string.Join(Environment.NewLine, log.Errors));

		await RunContentSteps(root, ("other shown", () => other.Visibility = Visibility.Visible, e0, null));

		Assert.AreNotEqual(0, log.Errors.Count);
		StringAssert.Contains(log.Errors[0], "can't present its Content");
#else
		await Task.CompletedTask;
#endif
	}

	// The same for one that was hidden through a panel around it when it was refused: it logs once it is shown.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("Border")]
	[DataRow("ContentPresenter")]
	public async Task When_A_Presenter_Is_Shown_By_Its_Panel_And_Cant_Show_The_Content_Then_It_Logs_It(string otherKind)
	{
#if HAS_UNO
		using var log = new PresenterLog();
		var x = B("x");
		var presenter = new ContentPresenter();
		var panel = new Border { Child = new Grid { Children = { presenter } } };
		var border = new Border();
		var other = new ContentPresenter();
		await Host(panel, border, other);
		panel.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();
		if (otherKind == "Border")
		{
			presenter.Content = x;
			border.Child = x;
		}
		else
		{
			other.Content = x;
			presenter.Content = x;
		}

		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, log.Errors.Count, string.Join(Environment.NewLine, log.Errors));

		panel.Visibility = Visibility.Visible;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, log.Errors.Count);
		StringAssert.Contains(log.Errors[0], "can't present its Content");
#else
		await Task.CompletedTask;
#endif
	}

#if HAS_UNO
	// Records what ContentPresenter logs, by standing in for its logger.
	private sealed class PresenterLog : IExternalLogger, IDisposable
	{
		private static readonly ConditionalWeakTable<Type, Logger> _loggers =
			(ConditionalWeakTable<Type, Logger>)typeof(LogExtensionPoint).GetField("_loggers", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

		private readonly Logger _previous = typeof(ContentPresenter).Log<Type>();

		public PresenterLog() => _loggers.AddOrUpdate(typeof(ContentPresenter), new Logger(this));

		public List<string> Errors { get; } = new();

		public LogLevel LogLevel => LogLevel.Error;

		public void Log(LogLevel logLevel, string? message, Exception? exception = null) => Errors.Add(message ?? "");

		public void Dispose() => _loggers.AddOrUpdate(typeof(ContentPresenter), _previous);
	}
#endif

	private static (ContentControl Control, FrameworkElement Root) CreateTwoPanels(string template, string order, string second)
	{
		var binding = template == "ControlTemplate" ? "{TemplateBinding Content}" : "{Binding Content, RelativeSource={RelativeSource TemplatedParent}}";
		var visible = $"<Grid x:Name='panelA'><ContentPresenter x:Name='a' Content='{binding}' /></Grid>";
		var hidden = $"<Grid x:Name='panelB' Visibility='Collapsed'><{second} x:Name='b' Content='{binding}' /></Grid>";
		var parts = $"<StackPanel>{(order == "VisibleFirst" ? visible + hidden : hidden + visible)}</StackPanel>";

		var cc = new ContentControl();
		if (template == "ControlTemplate")
		{
			cc.Template = (ControlTemplate)XamlReader.Load($"<ControlTemplate {PresentationNamespace} {XamlNamespace} TargetType='ContentControl'>{parts}</ControlTemplate>");
		}
		else
		{
			cc.ContentTemplate = (DataTemplate)XamlReader.Load($"<DataTemplate {PresentationNamespace} {XamlNamespace}>{parts}</DataTemplate>");
		}

		return (cc, new StackPanel { Width = 100, Height = 100, Children = { cc } });
	}

	private static (ContentControl Control, FrameworkElement Root) CreateTwoPresenters(string template, string order)
	{
		string Parts(string binding) => order == "VisibleFirst"
			? $"<ContentPresenter x:Name='a' {binding} /><ContentPresenter x:Name='b' Visibility='Collapsed' {binding} />"
			: $"<ContentPresenter x:Name='b' Visibility='Collapsed' {binding} /><ContentPresenter x:Name='a' {binding} />";

		var cc = new ContentControl();
		if (template == "ControlTemplate")
		{
			cc.Template = (ControlTemplate)XamlReader.Load(
				$"<ControlTemplate {PresentationNamespace} {XamlNamespace} TargetType='ContentControl'><StackPanel>{Parts("Content='{TemplateBinding Content}'")}</StackPanel></ControlTemplate>");
		}
		else
		{
			cc.ContentTemplate = (DataTemplate)XamlReader.Load(
				$"<DataTemplate {PresentationNamespace} {XamlNamespace}><StackPanel>{Parts("Content='{Binding Content, RelativeSource={RelativeSource TemplatedParent}}'")}</StackPanel></DataTemplate>");
		}

		return (cc, new StackPanel { Width = 100, Height = 100, Children = { cc } });
	}

	private static (ContentPresenter Visible, ContentPresenter Collapsed) FindTwoPresenters(ContentControl cc)
		=> (FindDescendant<ContentPresenter>(cc, "a") ?? throw new InvalidOperationException("no part a"),
			FindDescendant<ContentPresenter>(cc, "b") ?? throw new InvalidOperationException("no part b"));

	// A control templated again whose template shows its Content in a UserControl or a Popup: the new template shows the
	// element, and the dropped template's part keeps naming it but no longer follows Content, as WinUI's
	// CControl::ClearPropertySubscriptions leaves values (a dropped content template lets go instead). WinUI's result for
	// the element depends on whether the dropped template is freed by then.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("UserControl")]
	[DataRow("Popup")]
	[DataRow("PopupPresenter")]
	public async Task When_A_Control_Whose_Template_Shows_Its_Content_In_Another_Content_Property_Is_Templated_Again_Then_The_New_Template_Shows_It(string holder)
	{
		var part = holder switch
		{
			"Popup" => "<Popup x:Name='part' Child='{TemplateBinding Content}' />",
			"PopupPresenter" => "<Popup x:Name='part'><ContentPresenter Content='{TemplateBinding Content}' /></Popup>",
			_ => "<UserControl x:Name='part' Content='{TemplateBinding Content}' />",
		};
		ControlTemplate Template() => (ControlTemplate)XamlReader.Load($"<ControlTemplate TargetType='ContentControl' {PresentationNamespace} {XamlNamespace}><Grid>{part}</Grid></ControlTemplate>");

		var e0 = B("e0");
		var e1 = B("e1");
		var cc = new ContentControl { Template = Template(), Content = e0 };
		var root = new StackPanel { Width = 100, Height = 100, Children = { cc } };
		var popups = new List<Popup>();

		async Task<FrameworkElement> CurrentPart()
		{
			var current = FindDescendant<FrameworkElement>(cc, "part");
			Assert.IsNotNull(current, "the template has its part");
			if (current is Popup popup && !popups.Contains(popup))
			{
				popups.Add(popup);
				popup.XamlRoot = cc.XamlRoot;
				popup.IsOpen = true;
				await WindowHelper.WaitForIdle();
			}

			return current;
		}

		bool Shows(FrameworkElement current, FrameworkElement element)
			=> element.IsLoaded
				&& ReferenceEquals(HeldBy(current), element)
				&& (current is Popup { Child: { } child } ? child == element || IsInside(element, child) : IsInside(element, current));

		try
		{
			await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, null, null));
			var firstPart = await CurrentPart();
			Assert.IsTrue(Shows(firstPart, e0), "premise: the template shows e0");

			await RunContentSteps(root, ("templated again", () => cc.Template = Template(), null, null));
			var secondPart = await CurrentPart();
			Assert.AreNotSame(firstPart, secondPart);
			Assert.IsTrue(Shows(secondPart, e0), "the new template shows e0");

			await RunContentSteps(root, ("e1", () => cc.Content = e1, null, null));
			Assert.IsTrue(Shows(secondPart, e1), "the new template shows e1");
			Assert.AreSame(e0, HeldBy(firstPart), "the dropped part keeps its value and no longer follows Content");
		}
		finally
		{
			foreach (var popup in popups)
			{
				popup.IsOpen = false;
			}
		}
	}

	// What a part of these rows shows: a UserControl's Content, a Popup's Child, or the Content of the presenter in a Popup.
	private static object? HeldBy(FrameworkElement? part) => part switch
	{
		UserControl userControl => userControl.Content,
		Popup { Child: ContentPresenter presenter } => presenter.Content,
		Popup popup => popup.Child,
		_ => null,
	};

	private sealed partial class ButtonTemplateSelector : DataTemplateSelector
	{
		public DataTemplate? Other { get; set; }

		public DataTemplate? ForButton { get; set; }

		protected override DataTemplate? SelectTemplateCore(object item) => item is Button ? ForButton : Other;

		protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
	}

	// A template that shows the templated parent's Content gives way to another one, which shows it. WinUI ends the app
	// when ContentTemplate changes while it shows an element (measured: an unhandled 0x800F1000 or E_INVALIDARG), so those
	// rows are Uno only.
	[TestMethod]
	[DataRow("Selector")]
	[DataRow("SelectorSame")]
	[DataRow("TemplateSwitch")]
	[DataRow("PresenterTemplateSwitch")]
	[DataRow("Retemplate")]
	public async Task When_The_Content_Template_Changes_Then_Each_Element_Is_Shown(string kind)
	{
#if !HAS_UNO
		if (kind.EndsWith("TemplateSwitch", StringComparison.Ordinal))
		{
			Assert.Inconclusive("WinUI ends the app (measured).");
		}
#endif
		var t1 = ShowsTemplatedParentContent();
		var t2 = ShowsTemplatedParentContent("Border");
		var cc = new ContentControl();
		var cp = new ContentPresenter();
		FrameworkElement host = kind == "PresenterTemplateSwitch" ? cp : cc;
		void Set(object value)
		{
			if (host == cp)
			{
				cp.Content = value;
			}
			else
			{
				cc.Content = value;
			}
		}

		void SetTemplate(DataTemplate? template)
		{
			if (host == cp)
			{
				cp.ContentTemplate = template;
			}
			else
			{
				cc.ContentTemplate = template;
			}
		}

		switch (kind)
		{
			case "Selector":
				cc.ContentTemplateSelector = new ButtonTemplateSelector { Other = t1, ForButton = t2 };
				break;
			case "SelectorSame":
				cc.ContentTemplateSelector = new ButtonTemplateSelector { Other = t1, ForButton = t1 };
				break;
			case "TemplateSwitch":
			case "PresenterTemplateSwitch":
				SetTemplate(t1);
				break;
		}

		var e0 = B("e0");
		Set(e0);
		var root = new Border { Width = 100, Height = 100, Child = host };
		await RunContentSteps(root, ("load", () => WindowHelper.WindowContent = root, e0, null));

		var e1 = B("e1");
		var e2 = B("e2");
		var e3 = B("e3");
		switch (kind)
		{
			case "Selector":
			case "SelectorSame":
				var b1 = new Button { Name = "b1", Content = "b1" };
				var b2 = new Button { Name = "b2", Content = "b2" };
				await RunContentSteps(
					root,
					("b1", () => Set(b1), b1, e0),
					("e1", () => Set(e1), e1, b1),
					("b2", () => Set(b2), b2, e1),
					("text", () => Set("text"), null, b2),
					("b1 again", () => Set(b1), b1, null));
				break;
			case "TemplateSwitch":
			case "PresenterTemplateSwitch":
				await RunContentSteps(
					root,
					("t2", () => SetTemplate(t2), e0, null),
					("e1", () => Set(e1), e1, e0),
					("no template", () => SetTemplate(null), e1, null),
					("e2", () => Set(e2), e2, e1),
					("t1", () => SetTemplate(t1), e2, null),
					("e3", () => Set(e3), e3, e2));
				break;
			case "Retemplate":
				var plain = (ControlTemplate)XamlReader.Load(
					$"<ControlTemplate {PresentationNamespace} TargetType='ContentControl'><Border><ContentPresenter /></Border></ControlTemplate>");
				var bound = (ControlTemplate)XamlReader.Load(
					$"<ControlTemplate {PresentationNamespace} TargetType='ContentControl'><Grid><ContentPresenter Content='{{TemplateBinding Content}}' /></Grid></ControlTemplate>");
				var e4 = B("e4");
				void ShowWithTemplate(UIElement element)
				{
					cc.ContentTemplate = t1;
					Set(element);
				}

				await RunContentSteps(
					root,
					("plain", () => cc.Template = plain, e0, null),
					("e1", () => Set(e1), e1, e0),
					("bound", () => cc.Template = bound, e1, null),
					("e2", () => Set(e2), e2, e1),
					("t1 and e3", () => ShowWithTemplate(e3), e3, e2),
					("plain again", () => cc.Template = plain, e3, null),
					("e4", () => Set(e4), e4, e3));
				break;
		}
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
#if HAS_UNO
		if (!Uno.UI.Xaml.Controls.NativeWindowFactory.SupportsMultipleWindows)
		{
			Assert.Inconclusive("This test can only run in an environment with multiwindow support");
		}
#endif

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
		var tipContentParent = control is TeachingTip shownTip ? VisualTreeHelper.GetParent((UIElement)shownTip.Content) : null;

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
			if (control is TeachingTip templatedTip)
			{
				// An open TeachingTip keeps showing its old root, as it takes a new one only when it opens.
				Assert.AreNotSame(tipContentParent, VisualTreeHelper.GetParent((UIElement)templatedTip.Content), "the content leaves the dropped template");
				return;
			}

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

	// The old holder of the element still has it, so another holder gets an error, as on WinUI (measured): a collapsed
	// ContentControl or ContentPresenter is still in the tree (only another presenter about to show the element takes it from
	// a collapsed presenter), a UserControl holds its Content directly rather than through a presenter, and a control built
	// while a Frame still shows the element (as the next page's constructor runs) can't take it.
	[TestMethod]
	[DataRow("CollapsedContentControl")]
	[DataRow("CollapsedPresenter")]
	[DataRow("CollapsedPresenterToPresenter")]
	[DataRow("RemovedUserControl")]
	[DataRow("NextPage")]
	public async Task When_The_Old_Holder_Still_Has_The_Element_Then_Another_Gets_An_Error(string kind)
	{
		var x = B("x");
		switch (kind)
		{
			case "CollapsedContentControl":
				{
					var old = new ContentControl { Content = x };
					await Host(old);
					old.Visibility = Visibility.Collapsed;
					await WindowHelper.WaitForIdle();
					var next = new ContentControl();
					AssertPropertyRejects(() => next.Content = x);
					Assert.IsNull(next.Content);
					Assert.AreSame(x, old.Content);
					break;
				}
			case "CollapsedPresenter":
			case "CollapsedPresenterToPresenter":
				{
					var old = new ContentPresenter { Content = x };
					var root = await Host(old);
					old.Visibility = Visibility.Collapsed;
					await WindowHelper.WaitForIdle();
					FrameworkElement next = kind == "CollapsedPresenter" ? new ContentControl() : new ContentPresenter();
					root.Children.Add(next);
					AssertPropertyRejects(() => next.SetValue(next is ContentControl ? ContentControl.ContentProperty : ContentPresenter.ContentProperty, x));
					Assert.IsNull(next.GetValue(next is ContentControl ? ContentControl.ContentProperty : ContentPresenter.ContentProperty));
					Assert.AreSame(old, VisualTreeHelper.GetParent(x));

					// WinUI also fails the next layout of a target in the tree that rejected the element, so it leaves first.
					root.Children.Remove(next);
					Exception? error = null;
					void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
					{
						error ??= e.Exception;
						e.Handled = true;
					}

					Application.Current.UnhandledException += OnUnhandled;
					try
					{
						await WindowHelper.WaitForIdle();
					}
					finally
					{
						Application.Current.UnhandledException -= OnUnhandled;
					}

					Assert.IsNull(error, error?.ToString());
					break;
				}
			case "RemovedUserControl":
				{
					var old = new UserControl { Content = x };
					var root = await Host(old);
					root.Children.Remove(old);
					await WindowHelper.WaitForIdle();
					var next = new UserControl();
					AssertPropertyRejects(() => next.Content = x);
					Assert.IsNull(next.Content);
					Assert.AreSame(x, old.Content);
					break;
				}
			default:
				{
					var frame = new Frame();
					await Host(frame);
					frame.Content = new Page { Content = new ContentControl { Content = x } };
					await WindowHelper.WaitFor(() => x.IsLoaded, message: "premise: the first page shows x");
					var next = new ContentControl();
					AssertPropertyRejects(() => next.Content = x);
					Assert.IsNull(next.Content);
					break;
				}
		}
	}

	// A ComboBox whose item template shows an element of its item: the selection box can't show that element while the
	// item's own template still holds it, so it stays empty after a selection, as on WinUI (measured).
	[TestMethod]
	public async Task When_A_ComboBox_Item_Template_Shows_An_Element_Of_Its_Item_Then_The_Selection_Box_Stays_Empty()
	{
		var views = Enumerable.Range(0, 3).Select(i => B("v" + i)).ToArray();
		var template = (DataTemplate)XamlReader.Load(
			"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ContentControl Content='{Binding View}' /></DataTemplate>");
		var comboBox = new ComboBox { ItemsSource = views.Select(v => new ElementAlreadyChildViewItem(v)).ToArray(), ItemTemplate = template, SelectedIndex = 0 };
		await Host(B("sized"), comboBox);
		await WindowHelper.WaitFor(() => views[0].IsLoaded, message: "premise: the selection box shows the first element");

		comboBox.IsDropDownOpen = true;
		await WindowHelper.WaitForIdle();
		await Task.Delay(300);
		comboBox.SelectedIndex = 2;
		comboBox.IsDropDownOpen = false;
		await WindowHelper.WaitForIdle();
		await Task.Delay(300);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(2, comboBox.SelectedIndex);
		Assert.IsFalse(views[2].IsLoaded, "the selection box shows the element its item holds");
	}

	// Element items of a BreadcrumbBar: every item shows its element, also once another item becomes the last one (its template
	// shows Content in a different presenter). WinUI raises 0x800F1000 as an unhandled error there (measured), so the row is
	// Uno only.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("FirstLoad")]
	[DataRow("ItemAdded")]
	[DataRow("LastRemoved")]
	public async Task When_A_BreadcrumbBar_Has_Element_Items_Then_Each_Is_Shown(string change)
	{
		var items = new ObservableCollection<object> { B("a"), B("b"), B("c") };
		var bar = new BreadcrumbBar { ItemsSource = items };
		await Host(bar);
		await WindowHelper.WaitFor(() => items.All(i => ((FrameworkElement)i).IsLoaded), message: "every item is shown on the first load");

		if (change == "ItemAdded")
		{
			items.Add(B("d"));
		}
		else if (change == "LastRemoved")
		{
			items.RemoveAt(2);
		}

		await WindowHelper.WaitForIdle();
		await WindowHelper.WaitFor(() => items.All(i => ((FrameworkElement)i).IsLoaded), message: $"every item is shown after {change}");
	}
}

// An item that holds a view, as a view model does.
[Microsoft.UI.Xaml.Data.Bindable]
public class ElementAlreadyChildViewItem
{
	public ElementAlreadyChildViewItem(UIElement view) => View = view;

	public UIElement View { get; }
}
