using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_BreadcrumbBar
{
	[TestCleanup]
	public void Cleanup()
	{
		TestServices.WindowHelper.WindowContent = null;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25019")]
	public async Task When_Ellipsis_Flyout_Opened_Then_Background_Is_Acrylic()
	{
		var SUT = new BreadcrumbBar { ItemsSource = new List<string> { "Node 1", "Node 2", "Node 3" } };
		var host = new StackPanel { Width = 60 };
		host.Children.Add(SUT);

		TestServices.WindowHelper.WindowContent = host;
		await TestServices.WindowHelper.WaitForLoaded(SUT);
		await TestServices.WindowHelper.WaitForIdle();

		try
		{
			var repeater = SUT.FindFirstDescendant<ItemsRepeater>("PART_ItemsRepeater");
			var ellipsisItem = (BreadcrumbBarItem)repeater!.TryGetElement(0);
			var ellipsisButton = ellipsisItem.FindFirstDescendant<Button>("PART_ItemButton");
			((IInvokeProvider)new ButtonAutomationPeer(ellipsisButton).GetPattern(PatternInterface.Invoke)).Invoke();

			FlyoutPresenter presenter = null;
			await TestServices.WindowHelper.WaitFor(
				() => (presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(SUT.XamlRoot)
					.Select(p => p.Child as FlyoutPresenter ?? p.Child.FindFirstDescendant<FlyoutPresenter>())
					.FirstOrDefault(p => p is not null)) is not null,
				timeoutMS: 5000,
				message: "The ellipsis flyout did not open.");
			// BreadcrumbBarEllipsisFlyoutPresenterBackground aliases AcrylicBackgroundFillColorDefaultBrush,
			// which only XamlControlsResources defines.
			Assert.IsInstanceOfType(presenter.Background, typeof(AcrylicBrush));
		}
		finally
		{
#if HAS_UNO
			VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
#endif
		}
	}

	[TestMethod]
	public async Task When_Items_Arranged_SizeOfSet_Is_Readable()
	{
		var bar = new BreadcrumbBar { ItemsSource = new[] { "Home", "Library", "Buttons" } };

		await UITestHelper.Load(bar);

		var items = Descendants(bar).OfType<BreadcrumbBarItem>().Where(i => AutomationProperties.GetPositionInSet(i) > 0).ToArray();
		Assert.AreEqual(3, items.Length);
		Assert.IsTrue(items.All(i => AutomationProperties.GetSizeOfSet(i) == 3));
	}

	[TestMethod]
	public async Task When_ItemTemplate_Is_Custom_ElementFactory_Then_It_Creates_The_Items()
	{
		var factory = new BreadcrumbItemFactory();
		var bar = new BreadcrumbBar { ItemsSource = new[] { "Home", "Library" }, ItemTemplate = factory };

		await UITestHelper.Load(bar);

		CollectionAssert.IsSubsetOf(new[] { "Home", "Library" }, factory.RequestedData.ToArray(), $"GetElement Data: [{string.Join(", ", factory.RequestedData)}]");
		var items = Descendants(bar).OfType<BreadcrumbBarItem>().Where(i => i.Content is "Home" or "Library").ToArray();
		Assert.AreEqual(2, items.Length);
		Assert.IsTrue(items.All(i => i.Tag is "factory"), "The items should be the ones the factory created.");
	}

	// Every test below that supplies BreadcrumbBarItems is Uno only: WinUI makes such an item its own content and then spins
	// without ever showing the bar.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27750")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Items_Are_BreadcrumbBarItems_Then_Each_Shows_Its_Content(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1", "item 2");
		var contents = items.Select(i => i.Content).ToArray();
		var bar = new BreadcrumbBar { ItemsSource = items };

		await UITestHelper.Load(bar);

		CollectionAssert.AreEqual(items, ShownItems(bar), "The bar should show the supplied items themselves.");
		CollectionAssert.AreEqual(contents, items.Select(i => i.Content).ToArray(), "The items should keep their content.");
		CollectionAssert.AreEqual(new[] { "item 0", "item 1", "item 2" }, ShownItems(bar).Select(ShownText).ToArray());
		CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray());
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_BreadcrumbBarItem_Clicked_Then_Item_Is_The_Supplied_One(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1", "item 2");
		var bar = new BreadcrumbBar { ItemsSource = items };
		var clicks = RecordClicks(bar);

		await UITestHelper.Load(bar);

		foreach (var item in items)
		{
			Invoke(item);
		}

		CollectionAssert.AreEqual(new (object, int)[] { (items[0], 0), (items[1], 1), (items[2], 2) }, clicks);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_BreadcrumbBarItems_Are_Hidden_Then_Flyout_Lists_Them(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1", "item 2");
		items[0].IsEnabled = false;
		AutomationProperties.SetName(items[1], "name 1");
		if (elementContent)
		{
			items[0].Content = new StackPanel { Children = { new TextBlock { Text = "item 0" } } };
		}

		var bar = new BreadcrumbBar { ItemsSource = items };
		var clicks = RecordClicks(bar);
		var host = new Border { Width = 60, Child = bar };

		try
		{
			await UITestHelper.Load(host);

			var rows = await OpenEllipsisFlyout(bar);

			// An element has no second place in the tree, so its row shows the item's accessible name, or else the text in the element.
			CollectionAssert.AreEqual(new[] { elementContent ? "name 1" : "item 1", "item 0" }, rows.Select(ShownText).ToArray());
			CollectionAssert.AreEqual(new[] { true, false }, rows.Select(r => r.IsEnabled).ToArray());
			Assert.AreEqual("name 1", AutomationProperties.GetName(rows[0]));

			Invoke(rows[0]);
			CollectionAssert.AreEqual(new (object, int)[] { (items[1], 1) }, clicks);

			host.Width = 400;
			await TestServices.WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(items, ShownItems(bar), "The hidden items should still be in the bar.");
			CollectionAssert.AreEqual(new[] { "item 0", "item 1", "item 2" }, ShownItems(bar).Select(ShownText).ToArray());
		}
		finally
		{
			CloseFlyouts();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_BreadcrumbBarItems_Are_Mixed_With_Data_And_ItemTemplate()
	{
		var supplied = CreateItems(false, "item 0", "item 2");
		var bar = new BreadcrumbBar
		{
			ItemsSource = new List<object> { supplied[0], "data 1", supplied[1], "data 3", "data 4" },
			ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<TextBlock Text="{Binding}" Tag="template" />
				</DataTemplate>
				"""),
		};
		var clicks = RecordClicks(bar);
		var host = new Border { Width = 600, Child = bar };

		try
		{
			await UITestHelper.Load(host);

			CollectionAssert.AreEqual(new[] { "item 0", "data 1", "item 2", "data 3", "data 4" }, ShownItems(bar).Select(ShownText).ToArray());
			CollectionAssert.AreEqual(new[] { false, true, false, true, true }, ShownItems(bar).Select(UsesTemplate).ToArray());

			host.Width = 60;
			await TestServices.WindowHelper.WaitForIdle();

			// The rows of the first opening are recycled for the next one.
			for (var i = 0; i < 3; i++)
			{
				var rows = await OpenEllipsisFlyout(bar);
				CollectionAssert.AreEqual(new[] { "data 3", "item 2", "data 1", "item 0" }, rows.Select(ShownText).ToArray(), $"opening {i}");
				CollectionAssert.AreEqual(new[] { true, false, true, false }, rows.Select(UsesTemplate).ToArray(), $"opening {i}");

				clicks.Clear();
				Invoke(rows[1]);
				Invoke(rows[2]);
				CollectionAssert.AreEqual(new (object, int)[] { (supplied[1], 2), ("data 1", 1) }, clicks, $"opening {i}");

				CloseFlyouts();
				await TestServices.WindowHelper.WaitForIdle();
			}
		}
		finally
		{
			CloseFlyouts();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemsSource_Of_Supplied_BreadcrumbBarItems_Replaced(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1", "item 2", "item 3");
		var bar = new BreadcrumbBar { ItemsSource = new List<object> { items[0], items[1], items[2] } };
		var host = new StackPanel { Children = { bar } };

		await UITestHelper.Load(host);

		bar.ItemsSource = new List<object> { items[2], items[3], items[0] };
		await TestServices.WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { items[2], items[3], items[0] }, ShownItems(bar));
		CollectionAssert.AreEqual(new[] { "item 2", "item 3", "item 0" }, ShownItems(bar).Select(ShownText).ToArray());
		CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray());

		// The dropped item is free to go elsewhere, with its content.
		Assert.IsNull(VisualTreeHelper.GetParent(items[1]));
		host.Children.Add(items[1]);
		await TestServices.WindowHelper.WaitForLoaded(items[1]);
		Assert.AreEqual("item 1", ShownText(items[1]));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_BreadcrumbBarItem_Removed_And_Added_Again(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1", "item 2");
		var source = new ObservableCollection<object>(items);
		var bar = new BreadcrumbBar { ItemsSource = source };
		var clicks = RecordClicks(bar);

		await UITestHelper.Load(bar);

		source.RemoveAt(2);
		await TestServices.WindowHelper.WaitForIdle();
		CollectionAssert.AreEqual(new[] { "item 0", "item 1" }, ShownItems(bar).Select(ShownText).ToArray());
		CollectionAssert.AreEqual(new[] { "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray());

		source.Add(items[2]);
		await TestServices.WindowHelper.WaitForIdle();
		CollectionAssert.AreEqual(items, ShownItems(bar));
		CollectionAssert.AreEqual(new[] { "item 0", "item 1", "item 2" }, ShownItems(bar).Select(ShownText).ToArray());
		CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray());

		Invoke(items[1]);
		Invoke(items[2]);
		CollectionAssert.AreEqual(new (object, int)[] { (items[1], 1), (items[2], 2) }, clicks);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Same_BreadcrumbBarItem_Supplied_Twice_Then_Shown_Twice(bool elementContent)
	{
		var items = CreateItems(elementContent, "item 0", "item 1");
		var bar = new BreadcrumbBar { ItemsSource = new List<object> { items[0], items[1], items[0] } };
		var clicks = RecordClicks(bar);

		await UITestHelper.Load(bar);

		var shown = ShownItems(bar);
		CollectionAssert.AreEqual(new[] { "item 0", "item 1", "item 0" }, shown.Select(ShownText).ToArray());
		CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, shown.Select(InlineState).ToArray());

		Invoke(shown[0]);
		Invoke(shown[2]);
		CollectionAssert.AreEqual(new (object, int)[] { (items[0], 0), (items[0], 2) }, clicks);
	}

	// The hidden items keep their elements, and the flyout rows show text for them. Uno only: WinUI ends the app with an unhandled
	// 0x800F1000 as soon as a bar with element items loads.
	[TestMethod]
	[DataRow(null)]
	[DataRow("<ContentPresenter Content='{Binding}' />")]
	[DataRow("<BreadcrumbBarItem />")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27750")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Element_Items_Are_Hidden_Then_They_Stay_In_The_Bar(string template)
	{
		var icon = new FontIcon { Glyph = "\uE8B7" };
		AutomationProperties.SetName(icon, "item 2");
		var elements = new FrameworkElement[]
		{
			new TextBlock { Text = "item 0" },
			new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Children =
				{
					new FontIcon { Glyph = "\uE8B7" },
					new Border { Child = new TextBlock { Text = "item 1" } },
					new Border { Visibility = Visibility.Collapsed, Child = new TextBlock { Text = "hidden" } },
				},
			},
			icon,
			new TextBlock { Text = "item 3" },
		};
		var bar = new BreadcrumbBar { ItemsSource = elements };
		if (template is not null)
		{
			bar.ItemTemplate = LoadTemplate(template);
		}

		var clicks = RecordClicks(bar);
		var host = new Border { Width = 600, Child = bar };

		try
		{
			await UITestHelper.Load(host);
			AssertShown("on load");

			for (var i = 0; i < 3; i++)
			{
				host.Width = 60;
				await TestServices.WindowHelper.WaitForIdle();

				var rows = await OpenEllipsisFlyout(bar);
				CollectionAssert.IsSubsetOf(elements, Descendants(bar).ToArray(), $"The elements should stay in the bar, opening {i}.");
				CollectionAssert.AreEqual(new[] { "item 2", "item 1", "item 0" }, rows.Select(ShownText).ToArray());
				CollectionAssert.AreEqual(new[] { "item 2", "item 1", "item 0" }, rows.Select(r => new BreadcrumbBarItemAutomationPeer(r).GetName()).ToArray());

				clicks.Clear();
				Invoke(rows[0]);
				Invoke(rows[2]);
				CollectionAssert.AreEqual(new (object, int)[] { (elements[2], 2), (elements[0], 0) }, clicks);

				CloseFlyouts();
				host.Width = 600;
				await TestServices.WindowHelper.WaitForIdle();
				AssertShown($"after opening {i}");
			}
		}
		finally
		{
			CloseFlyouts();
		}

		void AssertShown(string when)
		{
			var items = ShownItems(bar);
			for (var i = 0; i < elements.Length; i++)
			{
				CollectionAssert.Contains(VisibleDescendants(items[i]).ToArray(), elements[i], $"element {i} {when}");
				Assert.IsTrue(elements[i].IsLoaded && elements[i].ActualWidth > 0, $"element {i} {when}");
			}
		}
	}

	[TestMethod]
	[DataRow("Data")]
	[DataRow("Elements")]
	[DataRow("Items")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Items_Change_While_Flyout_Is_Open(string kind)
	{
		object Create(string text) => kind switch
		{
			"Elements" => new TextBlock { Text = text },
			"Items" => new BreadcrumbBarItem { Content = new TextBlock { Text = text } },
			_ => text,
		};

		var source = new ObservableCollection<object> { Create("item 0"), Create("item 1"), Create("item 2") };
		var bar = new BreadcrumbBar { ItemsSource = source };
		var clicks = RecordClicks(bar);
		var host = new Border { Width = 60, Child = bar };

		try
		{
			await UITestHelper.Load(host);

			var rows = await OpenEllipsisFlyout(bar);
			var first = source[0];
			source.Add(Create("item 3"));
			await TestServices.WindowHelper.WaitForIdle();
			Invoke(rows[1]);
			CollectionAssert.AreEqual(new[] { (first, 0) }, clicks);
			CloseFlyouts();
			await TestServices.WindowHelper.WaitForIdle();

			rows = await OpenEllipsisFlyout(bar);
			CollectionAssert.AreEqual(new[] { "item 2", "item 1", "item 0" }, rows.Select(ShownText).ToArray());
			source.RemoveAt(0);
			await TestServices.WindowHelper.WaitForIdle();

			// The row still stands for the item that was removed.
			clicks.Clear();
			Invoke(rows[2]);
			Assert.AreSame(first, clicks.Single().Item1);
			CloseFlyouts();

			host.Width = 600;
			await TestServices.WindowHelper.WaitForIdle();
			CollectionAssert.AreEqual(new[] { "item 1", "item 2", "item 3" }, ShownItems(bar).Select(ShownText).ToArray());
		}
		finally
		{
			CloseFlyouts();
		}
	}

	// A template that doesn't show the element itself leaves nothing for the flyout to take.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ItemTemplate_Reads_Element_Items_Then_Flyout_Uses_It()
	{
		var bar = new BreadcrumbBar
		{
			ItemsSource = new[] { new Border { Tag = "item 0" }, new Border { Tag = "item 1" }, new Border { Tag = "item 2" } },
			ItemTemplate = LoadTemplate("<TextBlock Text='{Binding Tag}' />"),
		};

		try
		{
			await UITestHelper.Load(new Border { Width = 60, Child = bar });
			var rows = await OpenEllipsisFlyout(bar);
			CollectionAssert.AreEqual(new[] { "item 1", "item 0" }, rows.Select(ShownText).ToArray());
		}
		finally
		{
			CloseFlyouts();
		}
	}

	[TestMethod]
	[DataRow("Items")]
	[DataRow("ItemsWithElements")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Hidden_Items_Are_Bound_Then_They_Keep_Their_DataContext(string kind)
	{
		var dataContext = new[] { "item 0", "item 1", "item 2" };
		var items = CreateBoundItems(kind);
		var bar = new BreadcrumbBar { ItemsSource = items, DataContext = dataContext };
		var host = new Border { Width = 60, Child = bar };

		try
		{
			await UITestHelper.Load(host);

			for (var i = 0; i < 2; i++)
			{
				var rows = await OpenEllipsisFlyout(bar);
				CollectionAssert.AreEqual(new[] { "item 1", "item 0" }, rows.Select(ShownText).ToArray(), $"opening {i}");
				CloseFlyouts();
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsTrue(items.All(item => ReferenceEquals(item.DataContext, dataContext)), $"The items should keep the bar's DataContext, opening {i}.");
			}

			host.Width = 600;
			await TestServices.WindowHelper.WaitForIdle();
			CollectionAssert.AreEqual(dataContext, ShownItems(bar).Select(ShownText).ToArray());
		}
		finally
		{
			CloseFlyouts();
		}
	}

	// An element has one place in the tree, and it stays in the bar that shows it.
	[TestMethod]
	[DataRow("Items")]
	[DataRow("ItemsWithElements")]
	[DataRow("Elements")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Two_Bars_List_The_Same_Items_Then_The_First_Keeps_Them(string kind)
	{
		var dataContext = new[] { "item 0", "item 1", "item 2" };
		var items = CreateBoundItems(kind);
		var first = new BreadcrumbBar { ItemsSource = items, DataContext = dataContext };
		var second = new BreadcrumbBar { DataContext = new[] { "other 0", "other 1", "other 2" } };
		var clicks = RecordClicks(second);

		await UITestHelper.Load(new StackPanel { Children = { first, second } });
		second.ItemsSource = new List<object> { items[2], items[1], items[0] };
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("first");

		second.DataContext = new[] { "changed 0", "changed 1", "changed 2" };
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("after the DataContext of the second bar changed");

		// WinUI and Uno keep the items when the source becomes null, so they are still the first bar's.
		first.ItemsSource = null;
		second.ItemsSource = new List<object> { items[2], items[1], items[0] };
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("after null");

		void AssertShown(string when)
		{
			CollectionAssert.AreEqual(dataContext, ShownItems(first).Select(ShownText).ToArray(), when);
			CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(first).Select(InlineState).ToArray(), when);
			CollectionAssert.IsSubsetOf(items, Descendants(first).ToArray(), when);
			CollectionAssert.AreEqual(new[] { "item 2", "item 1", "item 0" }, ShownItems(second).Select(ShownText).ToArray(), when);

			clicks.Clear();
			foreach (var item in ShownItems(second))
			{
				Invoke(item);
			}

			CollectionAssert.AreEqual(new (object, int)[] { (items[2], 0), (items[1], 1), (items[0], 2) }, clicks, when);
		}
	}

	[TestMethod]
	[DataRow("Items", null)]
	[DataRow("ItemsWithElements", null)]
	[DataRow("Elements", null)]
	[DataRow("Elements", "<ContentControl Content='{Binding}' />")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Items_Move_To_Another_Bar(string kind, string template)
	{
		var items = CreateBoundItems(kind);
		var dataContext = new[] { "item 0", "item 1", "item 2" };
		var first = new BreadcrumbBar { ItemsSource = items };
		var second = new BreadcrumbBar();
		if (template is not null)
		{
			first.ItemTemplate = second.ItemTemplate = LoadTemplate(template);
		}

		var host = new StackPanel { DataContext = dataContext, Children = { first, second } };
		await UITestHelper.Load(host);

		first.ItemsSource = new List<object> { "other" };
		second.ItemsSource = items;
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown(second, "while both are loaded");

		// The bar that leaves the tree still has them.
		host.Children.Remove(second);
		await TestServices.WindowHelper.WaitForIdle();
		first.ItemsSource = new List<object> { items[1], items[0], items[2] };
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown(first, "after the other bar left", 1, 0, 2);

		host.Children.Add(second);
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown(first, "after the other bar is back", 1, 0, 2);
		CollectionAssert.AreEqual(dataContext, ShownItems(second).Select(ShownText).ToArray());

		// The same without a layout pass in between.
		host.Children.Remove(first);
		second.ItemsSource = new List<object> { items[2], items[0], items[1] };
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown(second, "right after the first bar left", 2, 0, 1);

		void AssertShown(BreadcrumbBar bar, string when, params int[] order)
		{
			order = order.Length == 0 ? new[] { 0, 1, 2 } : order;
			CollectionAssert.AreEqual(order.Select(i => dataContext[i]).ToArray(), ShownItems(bar).Select(ShownText).ToArray(), when);
			CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray(), when);
			CollectionAssert.IsSubsetOf(items, Descendants(bar).ToArray(), when);
		}
	}

	[TestMethod]
	[DataRow("Items", false)]
	[DataRow("Items", true)]
	[DataRow("ItemsWithElements", false)]
	[DataRow("ItemsWithElements", true)]
	[DataRow("Elements", false)]
	[DataRow("Elements", true)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Template_Of_Bar_Changes_Then_It_Shows_Its_Items(string kind, bool viaNull)
	{
		var items = CreateBoundItems(kind);
		var dataContext = new[] { "item 0", "item 1", "item 2" };
		var bar = new BreadcrumbBar { ItemsSource = items, DataContext = dataContext };

		await UITestHelper.Load(bar);

		var original = bar.Template;
		var other = (ControlTemplate)XamlReader.Load("""
			<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="BreadcrumbBar">
				<Grid>
					<ItemsRepeater x:Name="PART_ItemsRepeater" />
				</Grid>
			</ControlTemplate>
			""");

		foreach (var template in new[] { other, original })
		{
			if (viaNull)
			{
				bar.Template = null;
				await TestServices.WindowHelper.WaitForIdle();
			}

			bar.Template = template;
			await TestServices.WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(dataContext, ShownItems(bar).Select(ShownText).ToArray());
			CollectionAssert.AreEqual(new[] { "Default", "Default", "LastItem" }, ShownItems(bar).Select(InlineState).ToArray());
			CollectionAssert.IsSubsetOf(items, Descendants(bar).ToArray());
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Same_Element_Supplied_Twice_Then_Shown_Twice()
	{
		var element = new TextBlock { Text = "item 0" };
		var bar = new BreadcrumbBar { ItemsSource = new List<object> { element, "item 1", element } };
		var clicks = RecordClicks(bar);

		await UITestHelper.Load(bar);

		var shown = ShownItems(bar);
		CollectionAssert.AreEqual(new[] { "item 0", "item 1", "item 0" }, shown.Select(ShownText).ToArray());
		CollectionAssert.Contains(Descendants(shown[0]).ToArray(), element);

		Invoke(shown[0]);
		Invoke(shown[2]);
		CollectionAssert.AreEqual(new (object, int)[] { (element, 0), (element, 2) }, clicks);
	}

	// The template of an item has a part for the last item and one for the rest, and the ContentTemplate is loaded in both.
	[TestMethod]
	[DataRow("ContentPresenter", FlowDirection.LeftToRight)]
	[DataRow("ContentPresenter", FlowDirection.RightToLeft)]
	[DataRow("ContentControl", FlowDirection.LeftToRight)]
	[DataRow(null, FlowDirection.RightToLeft)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ContentTemplate_Of_Supplied_Item_Shows_Its_Element(string control, FlowDirection flowDirection)
	{
		var items = CreateItems(true, "item 0", "item 1", "item 2");
		if (control is not null)
		{
			foreach (var item in items)
			{
				item.ContentTemplate = LoadTemplate($"<Border><{control} Content='{{Binding Content, RelativeSource={{RelativeSource TemplatedParent}}}}' /></Border>");
			}
		}

		var source = new ObservableCollection<object>(items);
		var bar = new BreadcrumbBar { ItemsSource = source, FlowDirection = flowDirection };
		var host = new StackPanel { Children = { bar } };

		await UITestHelper.Load(host);
		AssertShown("on load");

		// The last one goes to the middle, back to the end and to the front.
		source.Add("item 3");
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("in the middle");

		source.RemoveAt(3);
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("last again");

		items[2].Content = "text 2";
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("with text");

		// Unlike on WinUI, a ContentPresenter in the ContentTemplate of any control doesn't show a new element of that control.
		if (control is not "ContentPresenter")
		{
			foreach (var item in items)
			{
				item.Content = new TextBlock { Text = "new" };
			}

			await TestServices.WindowHelper.WaitForIdle();
			AssertShown("with new elements");
		}

		source.Move(2, 0);
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("first");

		host.Children.Remove(bar);
		await TestServices.WindowHelper.WaitForIdle();
		host.Children.Add(bar);
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("loaded again");

		void AssertShown(string when)
		{
			var expected = source.Select(s => s is BreadcrumbBarItem item ? item.Content : s).Select(c => c is TextBlock text ? text.Text : c).ToArray();
			CollectionAssert.AreEqual(expected, ShownItems(bar).Select(ShownText).ToArray(), when);
		}
	}

	// How the part of an item that isn't needed for now lets the other one show the element.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_ContentPresenter_Stands_By_Then_It_Shows_Nothing()
	{
#if HAS_UNO
		var element = new TextBlock { Text = "element" };
		var first = new ContentPresenter { Content = element };
		var second = new ContentPresenter();
		await UITestHelper.Load(new StackPanel { Children = { first, second } });

		first.IsStandingBy = true;
		second.Content = element;
		first.ContentTemplate = LoadTemplate("<TextBlock Text='template' />");
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(first));
		CollectionAssert.Contains(Descendants(second).ToArray(), element);

		first.IsStandingBy = false;
		await TestServices.WindowHelper.WaitForIdle();
		Assert.AreEqual("template", Descendants(first).OfType<TextBlock>().Single().Text);
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Last_Supplied_Item_Changes_Then_It_Shows_The_Change_In_The_Middle()
	{
		var items = CreateItems(false, "item 0", "item 1");
		var source = new ObservableCollection<object>(items) { "item 2" };
		var bar = new BreadcrumbBar { ItemsSource = source };

		await UITestHelper.Load(bar);

		source.RemoveAt(2);
		await TestServices.WindowHelper.WaitForIdle();
		items[1].Content = "new 1";
		items[1].ContentTemplate = LoadTemplate("<TextBlock Text='{Binding}' Tag='template' />");
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("last");

		source.Add("item 2");
		await TestServices.WindowHelper.WaitForIdle();
		AssertShown("in the middle");

		void AssertShown(string when)
		{
			Assert.AreEqual("new 1", ShownText(items[1]), when);
			Assert.IsTrue(UsesTemplate(items[1]), when);
		}
	}

	// Right after loading, before any item changes roles: the part that stands by must not refuse the element the other one shows.
	[TestMethod]
	[DataRow(null)]
	[DataRow("ContentControl")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_Item_Gets_A_New_Element_Then_It_Is_Shown(string control)
	{
		var items = CreateItems(true, "item 0", "item 1", "item 2");
		if (control is not null)
		{
			foreach (var item in items)
			{
				item.ContentTemplate = LoadTemplate($"<Border><{control} Content='{{Binding Content, RelativeSource={{RelativeSource TemplatedParent}}}}' /></Border>");
			}
		}

		var bar = new BreadcrumbBar { ItemsSource = items };
		await UITestHelper.Load(bar);

		foreach (var name in new[] { "first", "second" })
		{
			for (var i = 0; i < items.Length; i++)
			{
				items[i].Content = new TextBlock { Text = $"{name} {i}" };
			}

			await TestServices.WindowHelper.WaitForIdle();
			CollectionAssert.AreEqual(new[] { $"{name} 0", $"{name} 1", $"{name} 2" }, ShownItems(bar).Select(ShownText).ToArray());
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Supplied_Item_Has_ContentTemplate_Then_What_Stands_In_Uses_It()
	{
		var items = CreateItems(false, "item 0", "item 1");
		items[0].ContentTemplate = LoadTemplate("<TextBlock Text='{Binding}' Tag='template' />");
		var bar = new BreadcrumbBar { ItemsSource = new List<object> { items[0], items[1], items[0] } };
		var host = new Border { Width = 600, Child = bar };

		try
		{
			await UITestHelper.Load(host);
			CollectionAssert.AreEqual(new[] { true, false, true }, ShownItems(bar).Select(UsesTemplate).ToArray());

			host.Width = 60;
			await TestServices.WindowHelper.WaitForIdle();
			var rows = await OpenEllipsisFlyout(bar);
			CollectionAssert.AreEqual(new[] { "item 1", "item 0" }, rows.Select(ShownText).ToArray());
			CollectionAssert.AreEqual(new[] { false, true }, rows.Select(UsesTemplate).ToArray());
		}
		finally
		{
			CloseFlyouts();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_BreadcrumbBarItem_Is_Loaded_Again_Then_Its_Key_Handler_Does_Not_Accumulate()
	{
		var items = CreateItems(false, "item 0", "item 1");
		var source = new ObservableCollection<object>(items);
		var bar = new BreadcrumbBar { ItemsSource = source };
		var clicks = RecordClicks(bar);

		await UITestHelper.Load(bar);

		// Every change of the items takes them out of the bar and puts them back.
		for (var i = 0; i < 3; i++)
		{
			source.Add("item 2");
			await TestServices.WindowHelper.WaitForIdle();
			source.RemoveAt(2);
			await TestServices.WindowHelper.WaitForIdle();
		}

		Assert.AreEqual(1, PreviewKeyDownHandlerCount(items[0]));

		items[0].Focus(FocusState.Keyboard);
		await TestServices.KeyboardHelper.Enter();
		await TestServices.WindowHelper.WaitForIdle();
		CollectionAssert.AreEqual(new (object, int)[] { (items[0], 0) }, clicks);
	}

	private static int PreviewKeyDownHandlerCount(UIElement element)
	{
#if HAS_UNO
		var store = (IDictionary)typeof(UIElement).GetField("_eventHandlerStore", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(element);
		return ((ICollection)store[UIElement.PreviewKeyDownEvent]).Count;
#else
		throw new System.NotSupportedException();
#endif
	}

	private static BreadcrumbBarItem[] CreateItems(bool elementContent, params string[] texts)
		=> texts.Select(t => new BreadcrumbBarItem { Content = elementContent ? new TextBlock { Text = t } : t }).ToArray();

	// Three entries whose text comes from the DataContext, a list of strings. An element that isn't a BreadcrumbBarItem gets its
	// text directly, as the item that shows it makes the element its own DataContext.
	private static FrameworkElement[] CreateBoundItems(string kind)
		=> Enumerable.Range(0, 3).Select(i =>
		{
			if (kind is "Elements")
			{
				return new TextBlock { Text = $"item {i}" };
			}

			FrameworkElement source = kind is "Items" ? new BreadcrumbBarItem() : new TextBlock();
			var property = kind is "Items" ? ContentControl.ContentProperty : TextBlock.TextProperty;
			source.SetBinding(property, new Binding { Path = new PropertyPath($"[{i}]") });
			return kind is "ItemsWithElements" ? new BreadcrumbBarItem { Content = source } : source;
		}).ToArray();

	private static DataTemplate LoadTemplate(string content)
		=> (DataTemplate)XamlReader.Load($"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{content}</DataTemplate>");

	private static List<(object, int)> RecordClicks(BreadcrumbBar bar)
	{
		var clicks = new List<(object, int)>();
		bar.ItemClicked += (_, args) => clicks.Add((args.Item, args.Index));
		return clicks;
	}

	private static void Invoke(BreadcrumbBarItem item)
		=> ((IInvokeProvider)new BreadcrumbBarItemAutomationPeer(item)).Invoke();

	// The bar's items in order, without the ellipsis.
	private static BreadcrumbBarItem[] ShownItems(BreadcrumbBar bar)
	{
		var repeater = Descendants(bar).OfType<ItemsRepeater>().First();
		return Enumerable.Range(1, repeater.ItemsSourceView.Count - 1)
			.Select(i => (BreadcrumbBarItem)repeater.TryGetElement(i))
			.ToArray();
	}

	private static async Task<BreadcrumbBarItem[]> OpenEllipsisFlyout(BreadcrumbBar bar)
	{
		var ellipsis = (BreadcrumbBarItem)Descendants(bar).OfType<ItemsRepeater>().First().TryGetElement(0);
		Invoke(ellipsis);

		BreadcrumbBarItem[] rows = null;
		await TestServices.WindowHelper.WaitFor(
			() => (rows = VisualTreeHelper.GetOpenPopupsForXamlRoot(bar.XamlRoot)
				.SelectMany(p => Descendants(p.Child))
				.OfType<ItemsRepeater>()
				.Take(1)
				.SelectMany(r => Enumerable.Range(0, r.ItemsSourceView.Count).Select(i => r.TryGetElement(i) as BreadcrumbBarItem))
				.ToArray()) is { Length: > 0 } && rows.All(r => r is { IsLoaded: true, ActualHeight: > 0 }),
			message: "The ellipsis flyout did not show its rows.");
		return rows;
	}

	private static void CloseFlyouts()
	{
#if HAS_UNO
		VisualTreeHelper.CloseAllPopups(TestServices.WindowHelper.XamlRoot);
#endif
	}

	private static string ShownText(BreadcrumbBarItem item) => ShownTextBlock(item)?.Text;

	private static bool UsesTemplate(BreadcrumbBarItem item) => ShownTextBlock(item)?.Tag is "template";

	// The visible text of the item, without its chevron and the hidden template parts.
	private static TextBlock ShownTextBlock(BreadcrumbBarItem item)
		=> VisibleDescendants(item).OfType<TextBlock>().SingleOrDefault(t => t.Name is not "PART_ChevronTextBlock");

	private static IEnumerable<DependencyObject> VisibleDescendants(DependencyObject parent)
		=> Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent))
			.Select(i => VisualTreeHelper.GetChild(parent, i))
			.Where(c => c is UIElement { Visibility: Visibility.Visible })
			.SelectMany(c => VisibleDescendants(c).Prepend(c));

	private static string InlineState(BreadcrumbBarItem item)
		=> VisualStateManager.GetVisualStateGroups((FrameworkElement)VisualTreeHelper.GetChild(item, 0))
			.Single(g => g.States.Any(s => s.Name == "LastItem"))
			.CurrentState?.Name;

	private sealed partial class BreadcrumbItemFactory : IElementFactory
	{
		public List<object> RequestedData { get; } = new();

		public UIElement GetElement(global::Microsoft.UI.Xaml.ElementFactoryGetArgs args)
		{
			RequestedData.Add(args.Data);
			return new BreadcrumbBarItem { Tag = "factory" };
		}

		public void RecycleElement(global::Microsoft.UI.Xaml.ElementFactoryRecycleArgs args)
		{
		}
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			yield return child;
			foreach (var descendant in Descendants(child))
			{
				yield return descendant;
			}
		}
	}
}
