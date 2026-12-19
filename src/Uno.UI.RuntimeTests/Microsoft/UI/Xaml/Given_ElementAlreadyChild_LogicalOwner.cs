using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml;

// A ContentControl, Popup or Viewbox takes an element as its logical child, which fails while another ContentControl still
// holds it (CFrameworkElement::AddLogicalChild). A control that replaces or reloads its own parts must let go of the old
// ones first, as WinUI's do, or its content stops showing.
[TestClass]
[RunsOnUIThread]
public class Given_ElementAlreadyChild_LogicalOwner
{
	private const string Presentation = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

	private static Border B(string name) => new Border { Name = name, Width = 10, Height = 10 };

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

	private static T? FindDescendant<T>(DependencyObject root)
		where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if ((child as T ?? FindDescendant<T>(child)) is { } found)
			{
				return found;
			}
		}

		return null;
	}

	// Runs the body and collects what it throws, or what the app raises as unhandled meanwhile.
	private static async Task<Exception?> Capture(Func<Task> body)
	{
		Exception? unhandled = null;
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			unhandled ??= e.Exception;
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandled;
		try
		{
			await body();
			await WindowHelper.WaitForIdle();
		}
		catch (Exception error)
		{
			return error;
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandled;
		}

		return unhandled;
	}

	// The template is loaded again for each use, so that setting it replaces the old ItemsPresenter. A ListView or GridView
	// binds its own Header and Footer; an ItemsControl or FlipView has none, so its Tag and DataContext stand in.
	private static ControlTemplate ItemsTemplate(string targetType)
	{
		var (header, footer) = targetType is "ListView" or "GridView"
			? ("{TemplateBinding Header}", "{TemplateBinding Footer}")
			: ("{TemplateBinding Tag}", "{Binding}");
		return (ControlTemplate)XamlReader.Load(
			$"<ControlTemplate {Presentation} TargetType='{targetType}'><ScrollViewer x:Name='ScrollingHost'>"
			+ $"<ItemsPresenter Header='{header}' Footer='{footer}' /></ScrollViewer></ControlTemplate>");
	}

	private static void SetTemplate(ItemsControl control, string kind, string how)
	{
		if (how == "Template")
		{
			control.Template = ItemsTemplate(kind);
		}
		else
		{
			control.Style = new Style(control.GetType()) { Setters = { new Setter(Control.TemplateProperty, ItemsTemplate(kind)) } };
		}
	}

	// WinUI's ItemsControl lets go of an element Header and Footer when its template changes (ItemsPresenter::Dispose), so the
	// new template's ItemsPresenter shows them, and the items. A Style that brings the template does the same.
	[TestMethod]
	[DataRow("ListView", "Template")]
	[DataRow("GridView", "Template")]
	[DataRow("ItemsControl", "Template")]
	[DataRow("FlipView", "Template")]
	[DataRow("ListView", "Style")]
	public async Task When_An_ItemsControl_With_An_Element_Header_And_Footer_Is_Templated_Again(string kind, string how)
	{
		var header = B("header");
		var footer = B("footer");
		ItemsControl control = kind switch
		{
			"ListView" => new ListView { Header = header, Footer = footer },
			"GridView" => new GridView { Header = header, Footer = footer },
			"ItemsControl" => new ItemsControl { Tag = header, DataContext = footer },
			_ => new FlipView { Tag = header, DataContext = footer, Height = 100 },
		};
#if !HAS_UNO
		if (kind == "FlipView")
		{
			Assert.Inconclusive("WinUI's FlipView doesn't show this template's ItemsPresenter header and footer at all (measured).");
		}
#endif
		control.ItemsSource = new[] { "a", "b" };
		SetTemplate(control, kind, how);

		WindowHelper.WindowContent = control;
		await WindowHelper.WaitForLoaded(control);
		await WindowHelper.WaitFor(() => header.IsLoaded && footer.IsLoaded, message: "premise: the header and footer are shown");
		var oldPresenter = FindDescendant<ItemsPresenter>(control);

		var error = await Capture(() =>
		{
			SetTemplate(control, kind, how);
			return Task.CompletedTask;
		});

		Assert.IsNull(error, error?.ToString());
		await WindowHelper.WaitFor(
			() => FindDescendant<ItemsPresenter>(control) is { } presenter && presenter != oldPresenter && IsInside(header, presenter) && IsInside(footer, presenter),
			message: "The new ItemsPresenter doesn't show the header and footer");
		await WindowHelper.WaitFor(() => control.ContainerFromIndex(0) is FrameworkElement { IsLoaded: true }, message: "The items aren't shown");
	}

	// Each control is given element content, loaded, then templated again (its default template re-applied) or reloaded.
	// Nothing may throw, and every element must be shown again, once.
	[TestMethod]
	[DataRow("ContentControl", "Template")]
	[DataRow("ContentControl", "Reload")]
	[DataRow("Button", "Template")]
	[DataRow("ListView", "Template")]
	[DataRow("ListView", "Reload")]
	[DataRow("GridView", "Template")]
	[DataRow("ComboBox", "Template")]
	[DataRow("ComboBox", "Reload")]
	[DataRow("NavigationView", "Template")]
	[DataRow("NavigationView", "Reload")]
	[DataRow("TabView", "Reload")]
	[DataRow("Pivot", "Template")]
	[DataRow("Pivot", "Reload")]
	[DataRow("Pivot", "AddItem")]
	[DataRow("SplitView", "Reload")]
	[DataRow("Expander", "Template")]
	[DataRow("Expander", "Reload")]
	[DataRow("InfoBar", "Template")]
	[DataRow("InfoBar", "Reload")]
	[DataRow("CommandBar", "Template")]
	[DataRow("CommandBar", "Reload")]
	[DataRow("Frame", "Template")]
	[DataRow("Frame", "Reload")]
	[DataRow("ScrollViewer", "Template")]
	[DataRow("ScrollViewer", "Reload")]
	[DataRow("AutoSuggestBox", "Template")]
	[DataRow("AutoSuggestBox", "Reload")]
	[DataRow("CalendarDatePicker", "Template")]
	[DataRow("CalendarDatePicker", "Reload")]
	[DataRow("TwoPaneView", "Reload")]
	[DataRow("ItemsRepeater", "Reload")]
	[DataRow("Viewbox", "Reload")]
	public async Task When_A_Control_With_Element_Content_Is_Templated_Again_Or_Reloaded(string kind, string how)
	{
		var (control, elements, host) = await LoadWithElements(kind);

		var error = await Capture(async () =>
		{
			if (how == "AddItem")
			{
				((Pivot)control).Items.Add(new PivotItem { Header = "added" });
				control.UpdateLayout();
			}
			else if (how == "Template")
			{
				var nested = await TemplateAgain((Control)control);
				if (nested is not null)
				{
					throw nested;
				}
			}
			else
			{
				host.Children.Remove(control);
				await WindowHelper.WaitForIdle();
				host.Children.Add(control);
				await WindowHelper.WaitForIdle();
			}
		});

		try
		{
			Assert.IsNull(error, error?.ToString());
			foreach (var element in elements)
			{
				await WindowHelper.WaitFor(() => element.IsLoaded, message: $"{element.Name} is not shown again");
				var parent = VisualTreeHelper.GetParent(element);
				Assert.IsNotNull(parent, $"{element.Name} has no parent");
				Assert.AreEqual(1, Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Count(i => VisualTreeHelper.GetChild(parent, i) == element));
			}
		}
		finally
		{
			foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot))
			{
				popup.IsOpen = false;
			}
		}
	}

	private static async Task<(FrameworkElement Control, FrameworkElement[] Elements, StackPanel Host)> LoadWithElements(string kind)
	{
		var (control, elements) = CreateWithElements(kind);
		// The sized sibling lets the host load when the control itself takes no room (a TeachingTip).
		var host = new StackPanel { Children = { new Border { Width = 10, Height = 10 }, control } };
		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(host);
		if (control is TeachingTip tip)
		{
			// Its content shows in a popup, and the TeachingTip itself never loads.
			tip.IsOpen = true;
		}

		await WindowHelper.WaitFor(() => elements.All(e => e.IsLoaded), message: "premise: every element is shown");
		return (control, elements, host);
	}

	private static async Task<Exception?> TemplateAgain(Control control)
		=> await Capture(async () =>
		{
			var template = control.Template;
			control.Template = null;
			await WindowHelper.WaitForIdle();
			control.Template = template;
			control.UpdateLayout();
		});

	// Uno shows their element content again, with the check on logical owners too. WinUI's result depends on whether the old
	// template is freed by then (measured): TabView leaves the tab header out, SplitView and TeachingTip throw E_INVALIDARG,
	// and TwoPaneView throws or shows its panes. (A TeachingTip reloaded closes, on both, and doesn't open again within 3 s,
	// so it has no reload row.)
	[TestMethod]
	[DataRow("TabView")]
	[DataRow("SplitView")]
	[DataRow("TwoPaneView")]
	[DataRow("TeachingTip")]
	public async Task When_A_Control_Whose_Old_Template_Keeps_Its_Content_Is_Templated_Again(string kind)
	{
		var (control, elements, host) = await LoadWithElements(kind);
		try
		{
			var tipContentParent = control is TeachingTip shownTip ? VisualTreeHelper.GetParent((UIElement)shownTip.Content) : null;
			var error = await TemplateAgain((Control)control);
			var shown = false;
			if (error is not null)
			{
				// WinUI's layout throws again on each pass while the control stays in the tree.
				host.Children.Remove(control);
			}
			else
			{
				try
				{
					await WindowHelper.WaitFor(() => elements.All(e => e.IsLoaded), timeoutMS: 2000);
					shown = true;
				}
				catch (AssertFailedException)
				{
				}
			}

#if HAS_UNO
			// An open TeachingTip keeps showing its old root, as it takes a new one only when it opens.
			(bool? Throws, bool? Shown) expected = kind == "TeachingTip" ? (false, null) : (false, true);
			if (control is TeachingTip templatedTip)
			{
				Assert.AreNotSame(tipContentParent, VisualTreeHelper.GetParent((UIElement)templatedTip.Content), "the content leaves the dropped template");
			}
#else
			(bool? Throws, bool? Shown) expected = kind switch
			{
				"TabView" => (false, false),
				"TwoPaneView" => (null, error is null ? true : null),
				_ => (true, null),
			};
#endif
			if (expected.Throws is { } expectedThrows)
			{
				Assert.AreEqual(expectedThrows, error is not null, error?.ToString());
			}

			if (expected.Shown is { } expectedShown)
			{
				Assert.AreEqual(expectedShown, shown, "shown again");
			}
		}
		finally
		{
			if (control is TeachingTip openTip)
			{
				openTip.IsOpen = false;
			}

			foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot))
			{
				popup.IsOpen = false;
			}
		}
	}

	// A recycled container's item template lets go of the element it showed, so the container that shows the item again
	// takes it. WinUI shows the rows again after one scroll away and back (measured).
	[TestMethod]
	[DataRow("ListView")]
	[DataRow("GridView")]
	public async Task When_An_Item_Template_Shows_An_Element_Of_Its_Item_Then_Scrolling_Back_Shows_It(string kind)
	{
		var views = Enumerable.Range(0, 100).Select(i => new Border { Name = "v" + i, Width = 40, Height = 40 }).ToArray();
		var items = views.Select(v => new ElementAlreadyChildViewItem(v)).ToList();
		var template = (DataTemplate)XamlReader.Load($"<DataTemplate {Presentation}><ContentControl Content='{{Binding View}}' /></DataTemplate>");
		// Uno's default GridView panel doesn't virtualize; an ItemsStackPanel makes its containers recycle.
		ListViewBase list = kind == "GridView"
			? new GridView { Width = 80, ItemsPanel = (ItemsPanelTemplate)XamlReader.Load($"<ItemsPanelTemplate {Presentation}><ItemsStackPanel /></ItemsPanelTemplate>") }
			: new ListView();
		list.Height = 200;
		list.ItemTemplate = template;
		list.ItemsSource = items;
		WindowHelper.WindowContent = list;
		await WindowHelper.WaitForLoaded(list);
		await WindowHelper.WaitFor(() => views[0].IsLoaded);

		list.ScrollIntoView(items[^1]);
		await WindowHelper.WaitFor(() => views[^1].IsLoaded);
		await WindowHelper.WaitForIdle();

		list.ScrollIntoView(items[0]);
		await WindowHelper.WaitFor(() => views.Take(3).All(v => v.IsLoaded), timeoutMS: 3000);
	}

	// The same item template in an items control out of the tree: its containers still hold their items' elements, so another
	// owner gets an error, as on WinUI (measured). (WinUI's ComboBox drop-down didn't open from IsDropDownOpen in the native
	// run, so that row is Uno only.)
	[TestMethod]
	[DataRow("RemovedListView")]
	[DataRow("ClosedFlyoutListView")]
	[DataRow("RemovedItemsControl")]
#if HAS_UNO
	[DataRow("ClosedComboBox")]
#endif
	public async Task When_An_Items_Control_Out_Of_The_Tree_Shows_An_Element_Of_Its_Item_Then_Another_Owner_Gets_An_Error(string kind)
	{
		var views = Enumerable.Range(0, 10).Select(i => new Border { Name = "v" + i, Width = 40, Height = 40 }).ToArray();
		var items = views.Select(v => new ElementAlreadyChildViewItem(v)).ToList();
		var template = (DataTemplate)XamlReader.Load($"<DataTemplate {Presentation}><ContentControl Content='{{Binding View}}' /></DataTemplate>");
		var anchor = new Button { Content = "anchor" };
		var root = new StackPanel { Children = { anchor } };
		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root);

		// Kept, so that the items control isn't collected (a collected one no longer holds anything).
		object holder;
		switch (kind)
		{
			case "RemovedListView":
			case "RemovedItemsControl":
				{
					ItemsControl list = kind == "RemovedListView" ? new ListView { Height = 200 } : new ItemsControl();
					list.ItemTemplate = template;
					list.ItemsSource = items;
					root.Children.Add(list);
					await WindowHelper.WaitFor(() => views[0].IsLoaded);
					root.Children.Remove(list);
					holder = list;
					break;
				}
			case "ClosedComboBox":
				{
					var combo = new ComboBox { ItemTemplate = template, ItemsSource = items };
					root.Children.Add(combo);
					await WindowHelper.WaitForLoaded(combo);
					combo.IsDropDownOpen = true;
					await WindowHelper.WaitFor(() => views[0].IsLoaded);
					await WindowHelper.WaitForIdle();
					combo.IsDropDownOpen = false;
					holder = combo;
					break;
				}
			default:
				{
					var flyout = new Flyout { Content = new ListView { Height = 200, Width = 200, ItemTemplate = template, ItemsSource = items } };
					flyout.ShowAt(anchor);
					await WindowHelper.WaitFor(() => views[0].IsLoaded);
					await WindowHelper.WaitForIdle();
					flyout.Hide();
					holder = flyout;
					break;
				}
		}

		await WindowHelper.WaitFor(() => !views[0].IsLoaded, message: "premise: the items control is out of the tree");
		var target = new ContentControl { Width = 50, Height = 50 };
		root.Children.Add(target);
		await WindowHelper.WaitForLoaded(target);

		var error = await Capture(() =>
		{
			target.Content = views[0];
			return Task.CompletedTask;
		});

		Assert.IsNotNull(error, "another owner took the element");
		Assert.AreEqual(unchecked((int)0x800F1000), error.HResult, error.ToString());
		GC.KeepAlive(holder);
	}

#if HAS_UNO
	// A BreadcrumbBar's repeater drops an item and makes a new one for the same element item (the last item shows Content in
	// another part), so the dropped one must let go of it, also when the app's item template makes the items. WinUI raises
	// 0x800F1000 as an unhandled error there (measured), so the row is Uno only.
	[TestMethod]
	[DataRow("Elements", "FirstLoad")]
	[DataRow("Elements", "ItemAdded")]
	[DataRow("Elements", "LastRemoved")]
	[DataRow("TemplateItems", "FirstLoad")]
	[DataRow("TemplateItems", "ItemAdded")]
	[DataRow("TemplateItems", "LastRemoved")]
	public async Task When_A_BreadcrumbBar_Drops_An_Item_Then_The_Next_Item_Shows_Its_Element(string items, string change)
	{
		var source = new ObservableCollection<object> { B("a"), B("b"), B("c") };
		var bar = new BreadcrumbBar { ItemsSource = source };
		if (items == "TemplateItems")
		{
			bar.ItemTemplate = new BreadcrumbItemTemplate();
		}

		var error = await Capture(async () =>
		{
			WindowHelper.WindowContent = new Grid { Width = 400, Height = 80, Children = { bar } };
			await WindowHelper.WaitFor(() => source.All(i => ((FrameworkElement)i).IsLoaded), message: "every item is shown on the first load");
			if (change == "ItemAdded")
			{
				source.Add(B("d"));
			}
			else if (change == "LastRemoved")
			{
				source.RemoveAt(2);
			}

			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => source.All(i => ((FrameworkElement)i).IsLoaded), message: $"every item is shown after {change}");
		});

		Assert.IsNull(error, error?.ToString());
	}

	// The rows of the ellipsis flyout show the same items as the hidden items of the bar.
	[TestMethod]
	[DataRow("Elements")]
	[DataRow("TemplateItems")]
	[DataRow("PropertyTemplate")]
	public async Task When_A_BreadcrumbBar_Lists_Hidden_Elements_Then_Its_Flyout_Opens(string items)
	{
		var source = new ObservableCollection<object>(new[] { "a", "b", "c" }.Select(n => new Border { Name = n, Width = 60, Height = 10 }));
		var bar = new BreadcrumbBar { ItemsSource = source };
		if (items != "Elements")
		{
			bar.ItemTemplate = items == "TemplateItems"
				? new BreadcrumbItemTemplate()
				: XamlReader.Load($"<DataTemplate {Presentation}><TextBlock Text='{{Binding Name}}' Width='60' /></DataTemplate>");
		}

		var clicks = new List<(object?, int)>();
		bar.ItemClicked += (_, args) => clicks.Add((args.Item, args.Index));
		var host = new Grid { Width = 90, Height = 80, Children = { bar } };
		var error = await Capture(async () =>
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(bar);
			await WindowHelper.WaitForIdle();

			for (var i = 0; i < 3; i++)
			{
				var ellipsis = (BreadcrumbBarItem)FindDescendant<ItemsRepeater>(bar)!.TryGetElement(0)!;
				((IInvokeProvider)new BreadcrumbBarItemAutomationPeer(ellipsis)).Invoke();
				ItemsRepeater? rows = null;
				await WindowHelper.WaitFor(
					() => (rows = VisualTreeHelper.GetOpenPopupsForXamlRoot(bar.XamlRoot!).Select(p => FindDescendant<ItemsRepeater>(p.Child)).FirstOrDefault())
						?.ItemsSourceView is { Count: > 0 } view && Enumerable.Range(0, view.Count).All(n => rows.TryGetElement(n) is BreadcrumbBarItem { IsLoaded: true }),
					message: $"the flyout shows its rows, opening {i}");

				// The first row is the last hidden item. A click closes the flyout.
				var index = rows!.ItemsSourceView.Count - 1;
				((IInvokeProvider)new BreadcrumbBarItemAutomationPeer((BreadcrumbBarItem)rows.TryGetElement(0)!)).Invoke();
				await WindowHelper.WaitForIdle();
				CollectionAssert.AreEqual(new[] { ((object?)source[index], index) }, clicks, $"the click on a row, opening {i}");
				clicks.Clear();

				// The bar makes its items again.
				source.Add(B("d"));
				await WindowHelper.WaitForIdle();
				source.RemoveAt(3);
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(items == "PropertyTemplate" || source.All(e => IsInside((FrameworkElement)e, bar)), $"the bar holds every item after opening {i}");
			}
		});

		VisualTreeHelper.CloseAllPopups(host.XamlRoot!);
		Assert.IsNull(error, error?.ToString());
	}

	// An element that is the content of another bar's item is shown once, without an error; one that sits deeper in such an item
	// belongs to the app, so it stays where it is and the error says so.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_A_BreadcrumbBar_Is_Given_The_Element_Of_Another(bool isNested)
	{
		var element = B("a");
		var panel = new StackPanel();
		if (isNested)
		{
			panel.Children.Add(element);
		}

		var first = new BreadcrumbBar { ItemsSource = new object[] { isNested ? panel : element, "b" } };
		var second = new BreadcrumbBar { ItemsSource = new object[] { element, "b" } };
		var host = new StackPanel { Width = 400, Children = { first } };
		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(element);

		var error = await Capture(async () =>
		{
			host.Children.Add(second);
			await WindowHelper.WaitForIdle();
			if (isNested)
			{
				host.Children.Remove(second);
			}
		});

		if (isNested)
		{
			Assert.IsInstanceOfType<ArgumentException>(error, error?.ToString());
			Assert.AreSame(panel, VisualTreeHelper.GetParent(element));
		}
		else
		{
			Assert.IsNull(error, error?.ToString());
			Assert.IsTrue(IsInside(element, first) ^ IsInside(element, second));
			Assert.IsTrue(second.IsLoaded);
		}
	}

	private sealed partial class BreadcrumbItemTemplate : IElementFactory
	{
		public UIElement GetElement(global::Microsoft.UI.Xaml.ElementFactoryGetArgs args) => new BreadcrumbBarItem();

		public void RecycleElement(global::Microsoft.UI.Xaml.ElementFactoryRecycleArgs args)
		{
		}
	}
#endif

	private sealed partial class ButtonTemplateSelector : DataTemplateSelector
	{
		public DataTemplate? Other { get; set; }

		public DataTemplate? ForButton { get; set; }

		protected override DataTemplate? SelectTemplateCore(object item) => item is Button ? ForButton : Other;

		protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
	}

	// A ContentControl in a dropped template root doesn't hold the element it showed any more. (Uno only: on WinUI, a
	// ContentControl in a template can't show the templated parent's element at all, measured: 0x800F1000.)
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("ContentControl")]
	[DataRow("Panel")]
	public async Task When_A_Dropped_Content_Template_Showed_An_Element_In_A_ContentControl_Then_It_Is_Free(string newOwner)
	{
		DataTemplate Template(string panel) => (DataTemplate)XamlReader.Load(
			$"<DataTemplate {Presentation}><{panel}><ContentControl Content='{{Binding Content, RelativeSource={{RelativeSource TemplatedParent}}}}' /></{panel}></DataTemplate>");

		var e0 = B("e0");
		var b1 = new Button { Name = "b1", Content = "b1" };
		var cc = new ContentControl { ContentTemplateSelector = new ButtonTemplateSelector { Other = Template("Grid"), ForButton = Template("Border") }, Content = e0 };
		var host = new StackPanel { Children = { cc } };
		var error = await Capture(async () =>
		{
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(host);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(IsInside(e0, cc), "premise: the template shows the element");

			cc.Content = b1;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(IsInside(b1, cc), "the other template shows b1");

			host.Children.Add(newOwner == "Panel" ? e0 : new ContentControl { Content = e0 });
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(e0.IsLoaded && IsInside(e0, host) && !IsInside(e0, cc), "e0 is shown in its new place");

			cc.Content = B("e1");
			await WindowHelper.WaitForIdle();
			cc.Content = b1;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(b1.IsLoaded && IsInside(b1, cc), "b1 is shown again");
		});

		Assert.IsNull(error, $"{error}");
	}

	private static (FrameworkElement Control, FrameworkElement[] Elements) CreateWithElements(string kind)
	{
		var elements = new List<FrameworkElement>();
		Border E(string name)
		{
			var element = B(name);
			elements.Add(element);
			return element;
		}

		T Add<T>(T element)
			where T : FrameworkElement
		{
			elements.Add(element);
			return element;
		}

		FrameworkElement control = kind switch
		{
			"ContentControl" => new ContentControl { Content = E("content") },
			"Button" => new Button { Content = E("content") },
			"ListView" => new ListView { Header = E("header"), Footer = E("footer"), ItemsSource = new[] { "a" } },
			"GridView" => new GridView { Header = E("header"), Footer = E("footer"), ItemsSource = new[] { "a" } },
			"ComboBox" => new ComboBox { Header = E("header"), ItemsSource = new[] { "a" }, SelectedIndex = 0 },
			"NavigationView" => new NavigationView { Header = E("header"), PaneHeader = E("paneHeader"), PaneFooter = E("paneFooter"), Content = E("content"), IsPaneOpen = true, PaneDisplayMode = NavigationViewPaneDisplayMode.Left },
			"TabView" => new TabView { TabStripHeader = E("stripHeader"), TabStripFooter = E("stripFooter"), TabItems = { new TabViewItem { Header = E("tabHeader"), Content = E("tabContent") } } },
			"Pivot" => new Pivot { Title = E("title"), LeftHeader = E("left"), RightHeader = E("right"), Items = { new PivotItem { Header = E("pivotHeader"), Content = E("pivotContent") } } },
			"SplitView" => new SplitView { Pane = E("pane"), Content = E("content"), IsPaneOpen = true, DisplayMode = SplitViewDisplayMode.Inline },
			"Expander" => new Expander { Header = E("header"), Content = E("content"), IsExpanded = true },
			"InfoBar" => new InfoBar { Content = E("content"), IsOpen = true },
			"CommandBar" => new CommandBar { Content = E("content") },
			"Frame" => new Frame { Content = new Page { Content = E("pageContent") } },
			"ScrollViewer" => new ScrollViewer { Content = E("content") },
			"AutoSuggestBox" => new AutoSuggestBox { Header = E("header"), QueryIcon = Add(new SymbolIcon(Symbol.Find) { Name = "queryIcon" }) },
			"CalendarDatePicker" => new CalendarDatePicker { Header = E("header") },
			"TwoPaneView" => new TwoPaneView { Pane1 = E("pane1"), Pane2 = E("pane2"), Width = 400, Height = 200 },
			"ItemsRepeater" => new ItemsRepeater { ItemsSource = new[] { E("item0"), E("item1") } },
			"Viewbox" => new Viewbox { Child = E("child"), Width = 50, Height = 50 },
			"TeachingTip" => new TeachingTip { Content = E("content"), HeroContent = E("hero") },
			_ => throw new ArgumentOutOfRangeException(nameof(kind)),
		};

		return (control, elements.ToArray());
	}
}
