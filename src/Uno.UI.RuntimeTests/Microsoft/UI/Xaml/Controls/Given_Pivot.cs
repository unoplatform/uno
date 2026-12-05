using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using AwesomeAssertions.Execution;
using static Private.Infrastructure.TestServices;
using Uno.UI.Extensions;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	public class Given_Pivot
	{
		private TestsResources _testsResources;

		private DataTemplate PivotHeaderTemplate => _testsResources["PivotHeaderTemplate"] as DataTemplate;

		private DataTemplate PivotItemTemplate => _testsResources["PivotItemTemplate"] as DataTemplate;

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_Binding()
		{
			var SUT = new Pivot()
			{
				HeaderTemplate = PivotHeaderTemplate,
				ItemTemplate = PivotItemTemplate
			};

			var root = new Grid
			{
				DataContext = new MyContext()
			};

			root.Children.Add(SUT);
			WindowHelper.WindowContent = root;

			await WindowHelper.WaitForIdle();

			var items = (root.DataContext as MyContext)?.Items;

			SUT.SetBinding(Pivot.ItemsSourceProperty, new Binding { Path = new PropertyPath("Items") });

			PivotItem pi = null;
			await WindowHelper.WaitFor(() => (pi = SUT.ContainerFromItem(items[0]) as PivotItem) != null);

			// This requires two calls to WaitForIdle, even in Windows.
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();

			var tbs = pi.GetAllChildren(null, false).OfType<TextBlock>().Cast<TextBlock>();

			tbs.Should().NotBeNull();
			tbs.Should().HaveCount(1);
			items[0].Content.Should().Be(tbs.ElementAt(0).Text);

			await WindowHelper.WaitFor(() => (pi = SUT.ContainerFromItem(items[1]) as PivotItem) != null);

			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitForIdle();

			var tbs2 = pi.GetAllChildren(null, false).OfType<TextBlock>().Cast<TextBlock>();

			tbs2.Should().NotBeNull();

			// Pivot items are materialized on demand, there should not be any text block in the second item.
			tbs2.Should().HaveCount(0);
		}

#if !WINAPPSDK // GetTemplateChild is protected in UWP while public in Uno.
		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_Changing_Header_Affects_UI()
		{
			var pivotItem = new PivotItem { Header = "Initial text" };
			var SUT = new Pivot
			{
				Items = { pivotItem },
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var pivotHeaderPanel = (PivotHeaderPanel)SUT.GetTemplateChild("StaticHeader");
			var headerItem = (PivotHeaderItem)pivotHeaderPanel.Children.Single();
			headerItem.Content.Should().Be("Initial text");
			pivotItem.Header = "New text";
			headerItem.Content.Should().Be("New text");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25438")]
		public async Task When_Item_Inserted_Before_Selected_Then_Headers_Rebuilt()
		{
			var SUT = new Pivot
			{
				Items = { new PivotItem { Header = "A" }, new PivotItem { Header = "B" } },
				SelectedIndex = 1,
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			SUT.Items.Insert(0, new PivotItem { Header = "New" });
			await WindowHelper.WaitForIdle();

			var headers = (PivotHeaderPanel)SUT.GetTemplateChild("StaticHeader");
			headers.Children.Should().HaveCount(3);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25438")]
		public async Task When_Item_Removed_Before_Selected_Then_Selection_Clamped()
		{
			var SUT = new Pivot
			{
				Items = { new PivotItem { Header = "A" }, new PivotItem { Header = "B" } },
				SelectedIndex = 1,
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			SUT.Items.RemoveAt(0);
			await WindowHelper.WaitForIdle();

			var headers = (PivotHeaderPanel)SUT.GetTemplateChild("StaticHeader");
			headers.Children.Should().HaveCount(1);
			SUT.SelectedIndex.Should().Be(0);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25438")]
		public async Task When_SelectedIndex_Set_Before_Template_Then_Headers_Created()
		{
			var SUT = new Pivot
			{
				Items =
				{
					new PivotItem { Header = "A" },
					new PivotItem { Header = "B" },
					new PivotItem { Header = "C" },
				},
				SelectedIndex = 2,
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var headers = (PivotHeaderPanel)SUT.GetTemplateChild("StaticHeader");
			headers.Children.Should().HaveCount(3);
			SUT.SelectedIndex.Should().Be(2);
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_Changing_SelectedItem_Affects_SelectedIndex()
		{
			var pivotItem1 = new PivotItem { Header = "First" };
			var pivotItem2 = new PivotItem { Header = "Second" };
			var SUT = new Pivot
			{
				Items = { pivotItem1, pivotItem2 },
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			SUT.SelectedIndex.Should().Be(0);
			SUT.SelectedItem.Should().Be(pivotItem1);

			SUT.SelectedItem = pivotItem2;

			SUT.SelectedIndex.Should().Be(1);
			SUT.SelectedItem.Should().Be(pivotItem2);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/11914")]
		public async Task When_Pivot_LoadedWithItemsSource_Then_FirstItemContentIsVisible()
		{
			var items = new[]
			{
				new PivotItem { Header = "Tab 1", Content = new TextBlock { Text = "Content 1" } },
				new PivotItem { Header = "Tab 2", Content = new TextBlock { Text = "Content 2" } },
				new PivotItem { Header = "Tab 3", Content = new TextBlock { Text = "Content 3" } },
			};

			var SUT = new Pivot
			{
				ItemsSource = items,
			};

			await UITestHelper.Load(SUT);

			// The first item should be selected by default
			SUT.SelectedIndex.Should().Be(0);

			// Container generation and template application are asynchronous, they are not what #11914 is about.
			var container = await WindowHelper.WaitForNonNull(
				() => SUT.ContainerFromIndex(0) as PivotItem,
				message: "PivotItem container at index 0 should exist");
			container.Content.Should().NotBeNull("First PivotItem content should not be null after initial load");

			var contentPresenter = await WindowHelper.WaitForNonNull(
				() => container.FindFirstDescendant<ContentPresenter>(),
				message: "ContentPresenter inside PivotItem should exist");

			// Asserted without waiting: #11914 is precisely about the content not being set at once on initial load.
			contentPresenter.Content.Should().NotBeNull("ContentPresenter content should not be null on initial load (issue #11914: Pivot content is not set at once on Android)");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/11914")]
		public async Task When_Pivot_LoadedWithInlineItems_Then_FirstItemContentIsVisible()
		{
			var SUT = new Pivot();
			SUT.Items.Add(new PivotItem { Header = "Tab 1", Content = new TextBlock { Text = "Hello World" } });
			SUT.Items.Add(new PivotItem { Header = "Tab 2", Content = new TextBlock { Text = "Second Tab" } });

			await UITestHelper.Load(SUT);

			// SelectedIndex should be 0 after initial load
			SUT.SelectedIndex.Should().Be(0);
			SUT.SelectedItem.Should().NotBeNull("SelectedItem should not be null after initial load");

			// Container generation and template application are asynchronous, they are not what #11914 is about.
			var selectedContainer = await WindowHelper.WaitForNonNull(
				() => SUT.ContainerFromIndex(0) as PivotItem,
				message: "PivotItem container at index 0 should exist");

			var contentPresenter = await WindowHelper.WaitForNonNull(
				() => selectedContainer.FindFirstDescendant<ContentPresenter>(),
				message: "ContentPresenter inside PivotItem should exist");

			// Asserted without waiting: the selected item's content must be set on initial load, without reselection.
			contentPresenter.Content.Should().NotBeNull("Content of selected PivotItem should be set on initial load (issue #11914)");

			// TextBlock materialization is part of the visual-tree scaffolding, not the #11914 regression.
			var tb = await WindowHelper.WaitForNonNull(
				() => contentPresenter.FindFirstDescendant<TextBlock>(),
				message: "TextBlock inside ContentPresenter should exist after initial load");
			tb.Text.Should().Be("Hello World", "TextBlock content should match PivotItem content");
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public async Task Pivot_Single_ItemContent_Visible()
		{
			var items = Enumerable.Range(0, 3).ToArray();
			var setup = new Pivot
			{
				ItemsSource = items,
				SelectedItem = items.Last(),
			};
			await UITestHelper.Load(setup);

			var containers = items.Select((x, i) => setup.ContainerFromIndex(i)).OfType<PivotItem>().ToArray();

			Assert.HasCount(3, containers, "Should have 3 containers");
			Assert.AreEqual(1, containers.Count(x => x.Visibility == Visibility.Visible), "Only one PivotItem should be visible");
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21729")]
		public async Task When_PivotItem_Has_Wrapping_Text_Then_Measured_With_Pivot_Width(bool inScrollViewer)
		{
			const double PivotWidth = 300;

			var textBlock = new TextBlock
			{
				TextWrapping = TextWrapping.Wrap,
				Text = string.Concat(Enumerable.Repeat("Lorem ipsum dolor sit amet, consectetur adipiscing elit. ", 10)),
			};

			FrameworkElement content = inScrollViewer
				? new ScrollViewer { Content = new StackPanel { Children = { textBlock } } }
				: textBlock;

			var pivot = new Pivot
			{
				Width = PivotWidth,
				Height = 300,
				Items = { new PivotItem { Header = "One", Content = content } },
			};

			await UITestHelper.Load(pivot);

			Assert.IsLessThanOrEqualTo(PivotWidth, textBlock.DesiredSize.Width, "Wrapping text should be measured with the Pivot's width");
			Assert.IsLessThanOrEqualTo(PivotWidth, textBlock.ActualWidth, "Wrapping text should not exceed the Pivot's width");
			Assert.IsGreaterThan(textBlock.FontSize * 3, textBlock.ActualHeight, "Text should wrap to multiple lines");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3596")]
		public async Task When_Multiple_Items_Then_Headers_Not_Stretched()
		{
			const double PivotWidth = 400;

			var pivot = new Pivot
			{
				Width = PivotWidth,
				Height = 200,
				Items =
				{
					new PivotItem { Header = "One", Content = new TextBlock { Text = "Content 1" } },
					new PivotItem { Header = "Two", Content = new TextBlock { Text = "Content 2" } },
					new PivotItem { Header = "Three", Content = new TextBlock { Text = "Content 3" } },
				},
			};

			await UITestHelper.Load(pivot);

			var headers = pivot.GetAllChildren(null, false)
				.OfType<PivotHeaderItem>()
				.Where(h => h.ActualWidth > 0)
				.ToArray();

			Assert.IsGreaterThanOrEqualTo(3, headers.Length, "All headers should be laid out");
			foreach (var header in headers)
			{
				Assert.IsLessThan(PivotWidth / 2, header.ActualWidth, $"Header '{header.Content}' should not stretch across the Pivot");
			}
		}

		private class MyContext
		{
			public MyContext()
			{
				Items = new List<Item>
				{
					new Item { Title ="Pivot1", Content="ContentPivot1" },
					new Item { Title ="Pivot2", Content="ContentPivot2" },
					new Item { Title ="Pivot3", Content="ContentPivot3" },
				};
			}

			public IList<Item> Items { get; private set; }
		}
	}

	public class Item
	{
		public string Title { get; set; }
		public string Content { get; set; }
	}
}
