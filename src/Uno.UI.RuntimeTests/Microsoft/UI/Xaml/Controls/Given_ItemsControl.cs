using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using AwesomeAssertions.Execution;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.Extensions;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	public class Given_ItemsControl
	{
		private ResourceDictionary _testsResources;

		private DataTemplate TextBlockItemTemplate => _testsResources["TextBlockItemTemplate"] as DataTemplate;

		private Style CounterItemsControlContainerStyle => _testsResources["CounterItemsControlContainerStyle"] as Style;

		private DataTemplate CounterItemTemplate => _testsResources["CounterItemTemplate"] as DataTemplate;

		[TestInitialize]
		public void Init()
		{
			_testsResources = new TestsResources();

			CounterGrid.Reset();
			CounterGrid2.Reset();
		}


		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContainerSet_Then_ContentShouldBeSet()
		{
			var resources = new TestsResources();

			var SUT = new ItemsControl
			{
				ItemTemplate = TextBlockItemTemplate
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			var source = new[] {
				"item 0",
			};

			SUT.ItemsSource = source;

			ContentPresenter cp = null;
			await WindowHelper.WaitFor(() => (cp = SUT.ContainerFromItem(source[0]) as ContentPresenter) != null);
			Assert.AreEqual("item 0", cp.Content);

			var tb = cp.FindFirstDescendant<TextBlock>();
			Assert.IsNotNull(tb);
			Assert.AreEqual("item 0", tb.Text);
		}

		public class ItemForDisplayMemberPath
		{
			public string DisplayName { get; set; }
			public override string ToString() => "This is .ToString() result - should not be used";
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SpecifyingDisplayMemberPath_Then_ContentShouldBeSet()
		{
			var resources = new TestsResources();

			var SUT = new ItemsControl
			{
				DisplayMemberPath = "DisplayName"
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			var source = new[]
			{
				new ItemForDisplayMemberPath {DisplayName = "item 0"},
				new ItemForDisplayMemberPath {DisplayName = "item 1"},
				new ItemForDisplayMemberPath {DisplayName = "item 2"}
			};

			SUT.ItemsSource = source;

			async Task Assert(int index, string s)
			{
				ContentPresenter cp = null;
				await WindowHelper.WaitFor(() => (cp = SUT.ContainerFromItem(source[index]) as ContentPresenter) != null);
#if !WINAPPSDK // This is an Uno implementation detail
				cp.Content.Should().Be(s, $"ContainerFromItem() at index {index}");
#endif

				var tb = cp.FindFirstDescendant<TextBlock>();
				tb.Should().NotBeNull($"Item at index {index}");
				tb.Text.Should().Be(s, $"TextBlock.Text at index {index}");
			}

			using var _ = new AssertionScope();

			await Assert(0, "item 0");
			await Assert(1, "item 1");
			await Assert(2, "item 2");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_IsItsOwnItemContainer_Then_Gets_Ancestor_Implicit_Style()
		{
			var implicitStyle = new Style(typeof(Button));
			implicitStyle.Setters.Add(new Setter(FrameworkElement.WidthProperty, 123d));

			var button = new Button { Content = "item" };
			var SUT = new ItemsControl();
			SUT.Items.Add(button);

			var root = new Grid();
			root.Resources[typeof(Button)] = implicitStyle;
			root.Children.Add(SUT);

			WindowHelper.WindowContent = root;
			await WindowHelper.WaitForLoaded(button);

			// The items host panel isn't the item's public Parent, but resource lookup still goes through it.
			Microsoft.VisualStudio.TestTools.UnitTesting.Assert.AreEqual(123d, button.Width);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_IsItsOwnItemContainer_Then_FindFirstParent_Reaches_ItemsControl()
		{
			var button = new Button { Content = "item" };
			var SUT = new ItemsControl();
			SUT.Items.Add(button);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(button);

			Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsNull(button.Parent);
			Microsoft.VisualStudio.TestTools.UnitTesting.Assert.AreSame(SUT, button.FindFirstParent<ItemsControl>());
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_IsItsOwnItemContainer_FromSource()
		{
			var SUT = new ItemsControl();

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new FrameworkElement[] {
				new TextBlock {Text = "item 1"},
				new ContentControl { Content = "item 2"},
				new Ellipse() {Fill = new SolidColorBrush(Colors.HotPink), Width = 50, Height = 50}
			};

			SUT.ItemsSource = source;

			TextBlock tb = null;
			await WindowHelper.WaitFor(() => (tb = SUT.ContainerFromItem(source[0]) as TextBlock) != null);

			Assert.AreEqual("item 1", tb.Text);

			SUT.ItemsSource = source;

			ContentControl cc = null;
			await WindowHelper.WaitFor(() => (cc = SUT.ContainerFromItem(source[1]) as ContentControl) != null);

			Assert.AreEqual("item 2", cc.Content);

			await WindowHelper.WaitFor(() => (SUT.ContainerFromItem(source[2]) as Ellipse) != null);
		}


		[TestMethod]
		[RunsOnUIThread]
		public async Task When_NoItemTemplate()
		{
			var SUT = new ItemsControl()
			{
				ItemTemplate = null,
				ItemTemplateSelector = null,
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var source = new[] {
				"Item 1"
			};

			SUT.ItemsSource = source;

			ContentPresenter cp = null;
			await WindowHelper.WaitFor(() => (cp = SUT.ContainerFromItem(source[0]) as ContentPresenter) != null);

			Assert.AreEqual("Item 1", cp.Content);

			var tb = cp.FindFirstDescendant<TextBlock>();
			Assert.IsNotNull(tb);
			Assert.AreEqual("Item 1", tb.Text);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_Creation_Count_ItemsSource_Before_Load()
		{
			var source = new[] { "Zero", "One", "Two", "Three" };

			var SUT = new ContentControlItemsControl
			{
				ItemContainerStyle = CounterItemsControlContainerStyle,
				ItemTemplate = CounterItemTemplate,
				ItemsSource = source
			};

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, CounterGrid.CreationCount);
			Assert.AreEqual(0, CounterGrid2.CreationCount);

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(SUT);

			Assert.AreEqual(4, CounterGrid.CreationCount);
			Assert.AreEqual(4, CounterGrid2.CreationCount);
			Assert.AreEqual(4, CounterGrid.BindCount);
			Assert.AreEqual(4, CounterGrid2.BindCount);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_Creation_Count_ItemsSource_After_Load()
		{
			var SUT = new ContentControlItemsControl
			{
				ItemContainerStyle = CounterItemsControlContainerStyle,
				ItemTemplate = CounterItemTemplate
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, CounterGrid.CreationCount);
			Assert.AreEqual(0, CounterGrid2.CreationCount);

			var source = new[] { "Zero", "One", "Two", "Three" };

			SUT.ItemsSource = source;

			ContentControl cc = null;
			await WindowHelper.WaitFor(() => (cc = SUT.ContainerFromItem(source[0]) as ContentControl) != null);

			// Not required on WinUI.
			// In Uno, ContainerFromItem is available very early, making the above WaitFor completes synchronously.
			// In WinUI, ContainerFromItem is available more late, so WaitFor completes asynchronously allowing for a next layout pass to happen.
			// This should be okay for now.
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(4, CounterGrid.CreationCount);
			Assert.AreEqual(4, CounterGrid2.CreationCount);
			Assert.AreEqual(4, CounterGrid.BindCount);
			Assert.AreEqual(4, CounterGrid2.BindCount);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_ItemContainerStyle_TextBlock()
		{
			var containerStyle = (Style)XamlReader.Load(
			   @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='TextBlock'> 
		                        <Setter Property='Foreground' Value='Green'/>
		                    </Style>");
			var itemStyle = (Style)XamlReader.Load(
			   @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='TextBlock'> 
		                        <Setter Property='Foreground' Value='Red'/>
		                    </Style>");



			var source = new[]
			{
				new TextBlock { Text = "First" },
				new TextBlock { Text = "Second", Style = itemStyle },
				new TextBlock { Text = "Third" },
			};

			var SUT = new ItemsControl()
			{
				ItemContainerStyle = containerStyle,
				ItemsSource = source,
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			TextBlock firstTb = null;
			await WindowHelper.WaitFor(() => (firstTb = SUT.ContainerFromItem(source[0]) as TextBlock) != null);

			TextBlock secondTb = null;
			await WindowHelper.WaitFor(() => (secondTb = SUT.ContainerFromItem(source[1]) as TextBlock) != null);

			TextBlock thirdTb = null;
			await WindowHelper.WaitFor(() => (thirdTb = SUT.ContainerFromItem(source[2]) as TextBlock) != null);

			Assert.AreEqual(firstTb.Style, containerStyle);
			Assert.AreEqual(secondTb.Style, itemStyle);
			Assert.AreEqual(thirdTb.Style, containerStyle);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task Check_ItemContainerStyle_ContentControl()
		{
			var containerStyle = (Style)XamlReader.Load(
			   @"<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
		   TargetType=""ContentControl"">
           <Setter Property=""Foreground"" Value=""Red""/>
		<Setter Property=""Template"">
			<Setter.Value>
				<ControlTemplate TargetType=""ContentControl"">
						<ContentPresenter Content=""{TemplateBinding Content}""
                                          Foreground=""{TemplateBinding Foreground}""
										  ContentTemplate=""{TemplateBinding ContentTemplate}"" />
				</ControlTemplate>
			</Setter.Value>
		</Setter>
	</Style>");
			var itemStyle = (Style)XamlReader.Load(
			   @"<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
		   TargetType=""ContentControl"">
           <Setter Property=""Foreground"" Value=""Green""/>
		<Setter Property=""Template"">
			<Setter.Value>
				<ControlTemplate TargetType=""ContentControl"">
						<ContentPresenter Content=""{TemplateBinding Content}""
                                          Foreground=""{TemplateBinding Foreground}""
										  ContentTemplate=""{TemplateBinding ContentTemplate}"" />
				</ControlTemplate>
			</Setter.Value>
		</Setter>
	</Style>");



			var source = new[]
			{
				new ContentControl { Content = "First"},
				new ContentControl { Content = "Second", Style = itemStyle},
				new ContentControl { Content = "Third"},
			};

			var SUT = new ItemsControl()
			{
				ItemContainerStyle = containerStyle,
				ItemsSource = source,
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			ContentControl first = null;
			await WindowHelper.WaitFor(() => (first = SUT.ContainerFromItem(source[0]) as ContentControl) != null);

			ContentControl second = null;
			await WindowHelper.WaitFor(() => (second = SUT.ContainerFromItem(source[1]) as ContentControl) != null);

			ContentControl third = null;
			await WindowHelper.WaitFor(() => (third = SUT.ContainerFromItem(source[2]) as ContentControl) != null);

			Assert.AreEqual(first.Style, containerStyle);
			Assert.AreEqual(second.Style, itemStyle);
			Assert.AreEqual(third.Style, containerStyle);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContentControl_ContainerRecycled_And_Explicit_Item()
		{
			var dataTemplate = (DataTemplate)XamlReader.Load(
				"""
				<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<TextBlock Text="{Binding}"/>
				</DataTemplate>
				""");

			var selector = new TestTemplateSelector();

			var source = new[]
			{
				new ContentControl { Content = "First", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
				new ContentControl { Content = "Second", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
				new ContentControl { Content = "Third", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
			};

			var SUT = new ItemsControl()
			{
				ItemsSource = source,
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			ContentControl first = null;
			await WindowHelper.WaitFor(() => (first = SUT.ContainerFromItem(source[0]) as ContentControl) != null);

			ContentControl second = null;
			await WindowHelper.WaitFor(() => (second = SUT.ContainerFromItem(source[1]) as ContentControl) != null);

			ContentControl third = null;
			await WindowHelper.WaitFor(() => (third = SUT.ContainerFromItem(source[2]) as ContentControl) != null);

			Assert.IsNotNull(first);
			Assert.IsNotNull(second);
			Assert.IsNotNull(third);
			Assert.IsNotNull(first.ContentTemplate);
			Assert.IsNotNull(second.ContentTemplate);
			Assert.IsNotNull(third.ContentTemplate);
			Assert.IsNotNull(first.ContentTemplateSelector);
			Assert.IsNotNull(second.ContentTemplateSelector);
			Assert.IsNotNull(third.ContentTemplateSelector);

			SUT.ItemsSource = null;

			Assert.AreEqual("First", source[0].Content);
			Assert.AreEqual("Second", source[1].Content);
			Assert.AreEqual("Third", source[2].Content);
			Assert.IsNotNull(first.ContentTemplate);
			Assert.IsNotNull(second.ContentTemplate);
			Assert.IsNotNull(third.ContentTemplate);
			Assert.IsNotNull(first.ContentTemplateSelector);
			Assert.IsNotNull(second.ContentTemplateSelector);
			Assert.IsNotNull(third.ContentTemplateSelector);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContentPresenter_ContainerRecycled_And_Explicit_Item()
		{
			var dataTemplate = (DataTemplate)XamlReader.Load(
				"""
				<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<TextBlock Text="{Binding}"/>
				</DataTemplate>
				""");

			var selector = new TestTemplateSelector();

			var source = new[]
			{
				new ContentPresenter { Content = "First", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
				new ContentPresenter { Content = "Second", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
				new ContentPresenter { Content = "Third", ContentTemplate = dataTemplate, ContentTemplateSelector = selector },
			};

			var SUT = new ItemsControl()
			{
				ItemsSource = source,
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			ContentPresenter first = null;
			await WindowHelper.WaitFor(() => (first = SUT.ContainerFromItem(source[0]) as ContentPresenter) != null);

			ContentPresenter second = null;
			await WindowHelper.WaitFor(() => (second = SUT.ContainerFromItem(source[1]) as ContentPresenter) != null);

			ContentPresenter third = null;
			await WindowHelper.WaitFor(() => (third = SUT.ContainerFromItem(source[2]) as ContentPresenter) != null);

			Assert.IsNotNull(first);
			Assert.IsNotNull(second);
			Assert.IsNotNull(third);
			Assert.IsNotNull(first.ContentTemplate);
			Assert.IsNotNull(second.ContentTemplate);
			Assert.IsNotNull(third.ContentTemplate);
			Assert.IsNotNull(first.ContentTemplateSelector);
			Assert.IsNotNull(second.ContentTemplateSelector);
			Assert.IsNotNull(third.ContentTemplateSelector);

			SUT.ItemsSource = null;

			Assert.AreEqual("First", source[0].Content);
			Assert.AreEqual("Second", source[1].Content);
			Assert.AreEqual("Third", source[2].Content);
			Assert.IsNotNull(first.ContentTemplate);
			Assert.IsNotNull(second.ContentTemplate);
			Assert.IsNotNull(third.ContentTemplate);
			Assert.IsNotNull(first.ContentTemplateSelector);
			Assert.IsNotNull(second.ContentTemplateSelector);
			Assert.IsNotNull(third.ContentTemplateSelector);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ContentPresenter_ContainerRecycled_And_ContentControl_Template()
		{
			var dataTemplate = (DataTemplate)XamlReader.Load(
				"""
				<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<ContentControl Content="{Binding}"/>
				</DataTemplate>
				""");

			var selector = new TestTemplateSelector();

			var source = new[]
			{
				"First",
				"Second",
			};

			var SUT = new ItemsControl()
			{
				ItemsSource = source,
				ItemTemplate = dataTemplate
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForIdle();

			{
				ContentPresenter first = null;
				await WindowHelper.WaitFor(() => (first = SUT.ContainerFromItem(source[0]) as ContentPresenter) != null);

				ContentPresenter second = null;
				await WindowHelper.WaitFor(() => (second = SUT.ContainerFromItem(source[1]) as ContentPresenter) != null);

				Assert.IsNotNull(first);
				Assert.IsNotNull(second);

				Assert.IsNotNull(first.Content);
				Assert.IsNotNull(second.Content);

				var firstInnerContent = VisualTreeHelper.GetChild(first, 0) as ContentControl;
				Assert.AreEqual(source[0], firstInnerContent?.Content);
				Assert.IsNotNull(firstInnerContent.GetBindingExpression(ContentControl.ContentProperty));

				var secondInnerContent = VisualTreeHelper.GetChild(second, 0) as ContentControl;
				Assert.AreEqual(source[1], secondInnerContent.Content);
				Assert.IsNotNull(secondInnerContent.GetBindingExpression(ContentControl.ContentProperty));
			}

			SUT.ItemsSource = null;
			await WindowHelper.WaitForIdle();

			SUT.ItemsSource = source;
			await WindowHelper.WaitForIdle();

			{
				ContentPresenter first = null;
				await WindowHelper.WaitFor(() => (first = SUT.ContainerFromItem(source[0]) as ContentPresenter) != null);

				ContentPresenter second = null;
				await WindowHelper.WaitFor(() => (second = SUT.ContainerFromItem(source[1]) as ContentPresenter) != null);

				Assert.IsNotNull(first);
				Assert.IsNotNull(second);

				Assert.IsNotNull(first.Content);
				Assert.IsNotNull(second.Content);

				var firstInnerContent = VisualTreeHelper.GetChild(first, 0) as ContentControl;
				Assert.AreEqual(source[0], firstInnerContent?.Content);
				Assert.IsNotNull(firstInnerContent.GetBindingExpression(ContentControl.ContentProperty));

				var secondInnerContent = VisualTreeHelper.GetChild(second, 0) as ContentControl;
				Assert.AreEqual(source[1], secondInnerContent.Content);
				Assert.IsNotNull(secondInnerContent.GetBindingExpression(ContentControl.ContentProperty));
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_NestedItemsControl_RecycleTemplate()
		{
			var template = (DataTemplate)XamlReader.Load(@"
				<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<ItemsControl ItemsSource='{Binding NestedSource}'
								  BorderBrush='Black' BorderThickness='1'>
						<ItemsControl.ItemTemplate>
							<DataTemplate>
								<Rectangle Fill='Red' Height='50' Width='50' />
							</DataTemplate>
						</ItemsControl.ItemTemplate>
					</ItemsControl>
				</DataTemplate>
			".Replace('\'', '"'));
			var initialSource = new object[] { new { NestedSource = new object[1] }, };
			var resetSource = new object[] { new { NestedSource = new object[0] }, };
			var SUT = new ItemsControl()
			{
				ItemsSource = initialSource,
				ItemTemplate = template,
			};
			WindowHelper.WindowContent = SUT;

			var item = default(ContentPresenter);

			// [initial stage]: load the nested ItemsControl with items, so it has an initial height
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitFor(() => (item = SUT.ContainerFromItem(initialSource[0]) as ContentPresenter) != null, message: "initial state: failed to find the item");
			Assert.AreEqual(50, item.ActualHeight, delta: 1.0, "initial state: expecting the item to have an starting height of 50");

			// [reset stage]: ItemsSource is reset with empty NestedSource, and we expected the height to be RE-measured
			SUT.ItemsSource = resetSource;
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => (item = SUT.ContainerFromItem(resetSource[0]) as ContentPresenter) != null, message: "reset state: failed to find the item");
			Assert.AreEqual(0, item.ActualHeight, "reset state: expecting the item's height to be remeasured to 0");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26423")]
		public async Task When_ItemContainerStyle_Set_After_Containers_Realized()
		{
			var SUT = new ItemsControl { ItemsSource = new[] { "a", "b" } };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is not null);

			SUT.ItemContainerStyle = CreateContentPresenterOpacityStyle(0.5);
			await AssertContainersOpacity(SUT, 0.5);

			SUT.ItemContainerStyle = null;
			await AssertContainersOpacity(SUT, 1.0);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26423")]
		public async Task When_ItemContainerStyleSelector_Set_After_Containers_Realized()
		{
			var SUT = new ItemsControl { ItemsSource = new[] { "a", "b" } };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is not null);

			SUT.ItemContainerStyleSelector = new TestStyleSelector { Style = CreateContentPresenterOpacityStyle(0.5) };
			await AssertContainersOpacity(SUT, 0.5);
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26423")]
		public async Task When_ItemContainerStyleSelector_Set_While_ItemContainerStyle_Set()
		{
			var SUT = new ItemsControl { ItemsSource = new[] { "a", "b" } };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is not null);

			SUT.ItemContainerStyle = CreateContentPresenterOpacityStyle(0.5);
			await AssertContainersOpacity(SUT, 0.5);

			// The selector is ignored while ItemContainerStyle is set.
			SUT.ItemContainerStyleSelector = new TestStyleSelector { Style = CreateContentPresenterOpacityStyle(0.25) };
			await AssertContainersOpacity(SUT, 0.5);

			// Clearing ItemContainerStyle lets the selector take over.
			SUT.ItemContainerStyle = null;
			await AssertContainersOpacity(SUT, 0.25);
		}

		private static async Task AssertContainersOpacity(ItemsControl itemsControl, double expected)
		{
			// WinUI regenerates the containers when the style changes, so query them again after the next layout pass.
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => itemsControl.ContainerFromIndex(0) is not null && itemsControl.ContainerFromIndex(1) is not null);

			Assert.AreEqual(expected, ((ContentPresenter)itemsControl.ContainerFromIndex(0)).Opacity);
			Assert.AreEqual(expected, ((ContentPresenter)itemsControl.ContainerFromIndex(1)).Opacity);
		}

		private static Style CreateContentPresenterOpacityStyle(double opacity)
			=> (Style)XamlReader.Load(
				"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentPresenter'>" +
				$"<Setter Property='Opacity' Value='{opacity.ToString(System.Globalization.CultureInfo.InvariantCulture)}'/></Style>");

		private class TestStyleSelector : StyleSelector
		{
			public Style Style { get; set; }

			protected override Style SelectStyleCore(object item, DependencyObject container) => Style;
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25444")]
		public async Task When_ItemTemplateSelector_Only_Then_Selector_Sees_Items()
		{
			var selector = new RecordingItemTemplateSelector
			{
				Template = (DataTemplate)XamlReader.Load(
					"""
					<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
						<Border Height="20" Width="100" />
					</DataTemplate>
					"""),
			};

			var source = new[] { "a", "b", "c" };
			var SUT = new ItemsControl
			{
				ItemTemplateSelector = selector,
				ItemsSource = source,
			};

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);

				foreach (var item in source)
				{
					ContentPresenter container = null;
					await WindowHelper.WaitFor(() => (container = SUT.ContainerFromItem(item) as ContentPresenter) != null);
					await WindowHelper.WaitFor(() => VisualTreeHelper.GetChildrenCount(container) > 0);
					Assert.IsInstanceOfType(VisualTreeHelper.GetChild(container, 0), typeof(Border), $"Item '{item}' should use the selected template.");
				}

				Assert.AreEqual(0, selector.NullItemCalls, "The selector should never receive a null item.");
				CollectionAssert.AreEquivalent(source, selector.Items.Distinct().ToArray());
#if HAS_UNO
				Assert.AreEqual(0, selector.DefaultTemplateCalls, "The selector should not run while the container shows an ImplicitTextBlock placeholder.");
#endif
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private class RecordingItemTemplateSelector : DataTemplateSelector
		{
			public DataTemplate Template { get; set; }

			public int NullItemCalls { get; private set; }

			public int DefaultTemplateCalls { get; private set; }

			public List<object> Items { get; } = new();

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
			{
				if (item is null)
				{
					NullItemCalls++;
					return null;
				}

#if HAS_UNO
				if (container is ContentPresenter { IsUsingDefaultTemplate: true })
				{
					DefaultTemplateCalls++;
				}
#endif

				Items.Add(item);
				return Template;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Items_Indexer_Set_Then_Container_Updated(bool useListView)
		{
			var SUT = useListView ? new ListView() : new ItemsControl();
			SUT.Items.Add("a");
			SUT.Items.Add("b");
			SUT.Items.Add("c");

			var changes = new List<string>();
			SUT.Items.VectorChanged += (_, e) => changes.Add($"{e.CollectionChange}@{e.Index}");

			object ContentAt(int index) => SUT.ContainerFromIndex(index) switch
			{
				ContentControl control => control.Content,
				ContentPresenter presenter => presenter.Content,
				var other => other,
			};

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(2) is not null, timeoutMS: 5000, message: "Expected the containers to be realized.");

				var first = SUT.ContainerFromIndex(0);
				var last = SUT.ContainerFromIndex(2);

				// A plain ItemsControl has no automation peer.
				var peer = useListView ? FrameworkElementAutomationPeer.CreatePeerForElement(SUT) : null;
				object[] PeerItems() => peer.GetChildren().OfType<ItemAutomationPeer>().Select(p => p.Item).ToArray();
				if (peer is not null)
				{
					CollectionAssert.AreEqual(new object[] { "a", "b", "c" }, PeerItems());
				}

				SUT.Items[1] = "x";
				await WindowHelper.WaitForIdle();

				CollectionAssert.AreEqual(new[] { "ItemChanged@1" }, changes);
				CollectionAssert.AreEqual(new object[] { "a", "x", "c" }, SUT.Items.ToArray());

				// WinUI's ListView fills the replaced container on a later layout pass.
				await WindowHelper.WaitFor(() => Equals(ContentAt(1), "x"), timeoutMS: 5000, message: "Expected the container at 1 to show the new item.");
				Assert.AreEqual(1, SUT.IndexFromContainer(SUT.ContainerFromItem("x")));
				Assert.IsNull(SUT.ContainerFromItem("b"));

				// Only the replaced item's container changes.
				Assert.AreSame(first, SUT.ContainerFromIndex(0));
				Assert.AreSame(last, SUT.ContainerFromIndex(2));

				// The replaced item's automation peer is dropped.
				if (peer is not null)
				{
					CollectionAssert.AreEqual(new object[] { "a", "x", "c" }, PeerItems());
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Items_Indexer_Set_Same_UIElement_Then_Throws_And_It_Stays_Attached(bool useListView)
		{
			var SUT = useListView ? new ListView() : new ItemsControl();
			var first = new Button { Content = "first" };
			SUT.Items.Add(first);
			SUT.Items.Add(new Button { Content = "second" });

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is not null, message: "Expected the containers to be realized.");

				var changes = 0;
				SUT.Items.VectorChanged += (_, _) => changes++;
				Exception error = null;
				try
				{
					SUT.Items[0] = first;
				}
				// Uno throws InvalidOperationException, WinUI a COMException (E_NER_INVALID_OPERATION).
				catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
				{
					error = e;
				}
				await WindowHelper.WaitForIdle();

				Assert.IsNotNull(error, "WinUI throws: the element is already a child.");
				Assert.AreEqual(unchecked((int)0x800F1000), error.HResult);
				Assert.AreEqual(0, changes, "VectorChanged");
				Assert.AreSame(first, SUT.Items[0]);
				Assert.IsNotNull(VisualTreeHelper.GetParent(first), "The element should stay in the visual tree.");
				Assert.IsTrue(first.IsLoaded);
				Assert.AreEqual(0, SUT.IndexFromContainer(SUT.ContainerFromItem(first)));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Indexer_Set_On_Selected_Item_Then_Selection_Cleared()
		{
			var SUT = new ListView();
			SUT.Items.Add("a");
			SUT.Items.Add("b");
			SUT.Items.Add("c");
			SUT.SelectedIndex = 1;

			var removed = new List<object>();
			var added = new List<object>();
			SUT.SelectionChanged += (_, e) =>
			{
				removed.AddRange(e.RemovedItems);
				added.AddRange(e.AddedItems);
			};

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(2) is not null, message: "Expected the containers to be realized.");

				SUT.Items[1] = "x";
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(-1, SUT.SelectedIndex);
				Assert.IsNull(SUT.SelectedItem);
				CollectionAssert.AreEqual(new object[] { "b" }, removed);
				Assert.IsEmpty(added);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(0)]
		[DataRow(1)]
		public async Task When_Items_Indexer_Set_With_Selected_ListViewItem_Then_It_Is_Selected(int index)
		{
			var SUT = new ListView();
			var a = new ListViewItem { Content = "a" };
			var b = new ListViewItem { Content = "b" };
			SUT.Items.Add(a);
			SUT.Items.Add(b);
			SUT.SelectedIndex = 0;

			var changes = new List<string>();
			SUT.SelectionChanged += (_, e) => changes.Add($"-[{string.Join(",", e.RemovedItems.Cast<ContentControl>().Select(i => i.Content))}]+[{string.Join(",", e.AddedItems.Cast<ContentControl>().Select(i => i.Content))}]");

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => b.IsLoaded, message: "Expected the containers to be loaded.");

				var replaced = (ListViewItem)SUT.Items[index];
				var x = new ListViewItem { Content = "x", IsSelected = true };
				SUT.Items[index] = x;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(index, SUT.SelectedIndex);
				Assert.AreSame(x, SUT.SelectedItem);
				Assert.IsTrue(x.IsSelected);
				Assert.AreEqual("-[a]+[x]", string.Join(" ", changes));

				await WindowHelper.WaitFor(() => x.IsLoaded, timeoutMS: 5000, message: "Expected the new item to be shown.");
				Assert.IsFalse(replaced.IsLoaded, "The replaced item should leave the visual tree.");
				CollectionAssert.DoesNotContain(SUT.ItemsPanelRoot.Children.ToArray(), replaced);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true, true)]
		[DataRow(false, true)]
		[DataRow(true, false)]
		public async Task When_Items_Indexer_Set_Own_Container_Then_ListView_Shows_It(bool oldIsContainer, bool newIsContainer)
		{
			var SUT = new ListView();
			var old = oldIsContainer ? (object)new ListViewItem { Content = "b" } : "b";
			SUT.Items.Add("a");
			SUT.Items.Add(old);

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is FrameworkElement { IsLoaded: true }, message: "Expected the containers to be loaded.");

				var x = newIsContainer ? (object)new ListViewItem { Content = "x" } : "x";
				SUT.Items[1] = x;
				await WindowHelper.WaitForIdle();

				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is ListViewItem { IsLoaded: true, Content: "x" }, timeoutMS: 5000, message: "Expected the new item to be shown.");
				var container = (ListViewItem)SUT.ContainerFromIndex(1);
				if (newIsContainer)
				{
					Assert.AreSame(x, container);
				}

				if (oldIsContainer)
				{
					Assert.AreNotSame(old, container);
					Assert.AreEqual("b", ((ListViewItem)old).Content, "The replaced item must not be reused for the new one.");
					Assert.IsFalse(((ListViewItem)old).IsLoaded, "The replaced item should leave the visual tree.");
					CollectionAssert.DoesNotContain(SUT.ItemsPanelRoot.Children.ToArray(), old);
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(ListViewSelectionMode.Multiple, "b,c", "c", "-[b]")]
		[DataRow(ListViewSelectionMode.Multiple, "a,b", "a", "-[b]")]
		[DataRow(ListViewSelectionMode.Extended, "b,c", "c", "-[b]")]
		[DataRow(ListViewSelectionMode.Extended, "a,b", "a", "-[b]")]
		public async Task When_Items_Indexer_Set_On_Multi_Selection_Then_Only_Replaced_Unselected(ListViewSelectionMode mode, string selectedBefore, string selectedAfter, string events)
		{
			var SUT = new ListView { SelectionMode = mode };
			SUT.Items.Add("a");
			SUT.Items.Add("b");
			SUT.Items.Add("c");

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(2) is not null, message: "Expected the containers to be realized.");

				foreach (var item in selectedBefore.Split(','))
				{
					SUT.SelectedItems.Add(item);
				}
				await WindowHelper.WaitForIdle();

				var changes = new List<string>();
				SUT.SelectionChanged += (_, e) => changes.Add($"-[{string.Join(",", e.RemovedItems)}]" + (e.AddedItems.Count > 0 ? $"+[{string.Join(",", e.AddedItems)}]" : ""));

				SUT.Items[1] = "x";
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(selectedAfter, string.Join(",", SUT.SelectedItems));
				Assert.AreEqual(events, string.Join(" ", changes));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(SelectionMode.Single, "x", "-[a]+[x]")]
		[DataRow(SelectionMode.Multiple, "a,x", "+[x]")]
		[DataRow(SelectionMode.Extended, "a,x", "+[x]")]
		public async Task When_ListBox_Items_Indexer_Set_With_Selected_ListBoxItem_Then_It_Is_Selected(SelectionMode mode, string selectedAfter, string events)
		{
			var SUT = new ListBox { SelectionMode = mode };
			SUT.Items.Add(new ListBoxItem { Content = "a", IsSelected = true });
			SUT.Items.Add(new ListBoxItem { Content = "b" });

			string Names(System.Collections.IEnumerable items) => string.Join(",", items.Cast<ContentControl>().Select(i => i.Content));

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("a", Names(SUT.SelectedItems));

				var changes = new List<string>();
				SUT.SelectionChanged += (_, e) => changes.Add((e.RemovedItems.Count > 0 ? $"-[{Names(e.RemovedItems)}]" : "") + $"+[{Names(e.AddedItems)}]");

				var x = new ListBoxItem { Content = "x", IsSelected = true };
				SUT.Items[1] = x;
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(selectedAfter, Names(SUT.SelectedItems));
				Assert.IsTrue(x.IsSelected);
				Assert.AreEqual(events, string.Join(" ", changes));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Items_Indexer_Set_UIElement_From_Other_Index_Then_Throws()
		{
			var SUT = new ItemsControl();
			var buttons = new[] { new Button { Content = "b0" }, new Button { Content = "b1" }, new Button { Content = "b2" } };
			foreach (var button in buttons)
			{
				SUT.Items.Add(button);
			}

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => buttons.All(b => b.IsLoaded), message: "Expected the buttons to be loaded.");

				var threw = false;
				try
				{
					SUT.Items[0] = SUT.Items[1];
				}
				// Uno throws InvalidOperationException, WinUI a COMException (E_NER_INVALID_OPERATION).
				catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
				{
					threw = true;
				}
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(threw, "WinUI throws: the element is already a child.");
				CollectionAssert.AreEqual(buttons, SUT.Items.ToArray());
				CollectionAssert.AreEqual(buttons, SUT.ItemsPanelRoot.Children.ToArray());
				Assert.IsTrue(buttons.All(b => b.IsLoaded && VisualTreeHelper.GetParent(b) == SUT.ItemsPanelRoot));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_ItemsSource_Has_Selected_ListViewItem_Then_IsSelected_Is_Reset()
		{
			var a = new ListViewItem { Content = "a" };
			var b = new ListViewItem { Content = "b", IsSelected = true };
			var SUT = new ListView { ItemsSource = new[] { a, b } };

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => b.IsLoaded, message: "Expected the containers to be loaded.");
				await WindowHelper.WaitForIdle();

				// Only an item added to Items is selected by its own IsSelected.
				Assert.AreEqual(-1, SUT.SelectedIndex);
				Assert.IsFalse(b.IsSelected);
				Assert.IsFalse(a.IsSelected);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Items_Indexer_Set_Other_UIElement_Then_Old_Detached(bool useListView)
		{
			var SUT = useListView ? new ListView() : new ItemsControl();
			var oldButton = new Button { Content = "old" };
			SUT.Items.Add(oldButton);
			SUT.Items.Add(new Button { Content = "second" });

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(1) is not null, message: "Expected the containers to be realized.");

				var newButton = new Button { Content = "new" };
				SUT.Items[0] = newButton;
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitFor(() => newButton.IsLoaded, message: "Expected the new element to be loaded.");

				Assert.IsNull(VisualTreeHelper.GetParent(oldButton), "The replaced element should leave the visual tree.");
				Assert.IsFalse(oldButton.IsLoaded);
				Assert.IsNull(SUT.ContainerFromItem(oldButton));
				Assert.AreEqual(0, SUT.IndexFromContainer(SUT.ContainerFromItem(newButton)));
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}

	internal partial class ContentControlItemsControl : ItemsControl
	{
		protected override DependencyObject GetContainerForItemOverride() => new ContentControl();
	}

	internal class TestTemplateSelector : DataTemplateSelector
	{
		public DataTemplate Template { get; set; }

		protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => Template;
	

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(Orientation.Horizontal)]
		[DataRow(Orientation.Vertical)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25458")]
		public async Task When_ItemsStackPanel_Then_Items_Stacked(Orientation orientation)
		{
			var SUT = new ItemsControl
			{
				Width = 300,
				Height = 300,
				ItemTemplate = (DataTemplate)XamlReader.Load(
					"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border Width='20' Height='20'><TextBlock Text='{Binding}' /></Border></DataTemplate>"),
				ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
					$"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ItemsStackPanel Orientation='{orientation}' /></ItemsPanelTemplate>"),
				ItemsSource = new[] { "A", "B", "C", "D", "E", "F" },
			};

			try
			{
				await UITestHelper.Load(SUT, x => x.IsLoaded);
				await WindowHelper.WaitFor(() => SUT.ContainerFromIndex(5) is UIElement { ActualSize.X: > 0 }, timeoutMS: 5000, message: "Expected the last container to be arranged.");

				Assert.AreEqual(6, SUT.ItemsPanelRoot.Children.Count);
				for (var i = 0; i < 6; i++)
				{
					var offset = ((UIElement)SUT.ContainerFromIndex(i)).ActualOffset;
					var (along, across) = orientation is Orientation.Horizontal ? (offset.X, offset.Y) : (offset.Y, offset.X);
					Assert.AreEqual(20 * i, along, 1, $"Offset of item {i} along the panel orientation.");
					Assert.AreEqual(0, across, 1, $"Offset of item {i} across the panel orientation.");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25458")]
		public Task When_ItemsStackPanel_ItemsSource_Changes() => When_ItemsHost_ItemsSource_Changes("ItemsStackPanel");

		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI rejects a CarouselPanel outside of a ComboBox
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25458")]
		public Task When_CarouselPanel_ItemsSource_Changes() => When_ItemsHost_ItemsSource_Changes("CarouselPanel");

		private async Task When_ItemsHost_ItemsSource_Changes(string panel)
		{
			var source = new System.Collections.ObjectModel.ObservableCollection<string>(Enumerable.Range(0, 200).Select(i => $"Item {i}"));
			var SUT = new ItemsControl
			{
				Width = 200,
				Height = 200,
				ItemTemplate = FixedHeightItemTemplate(20),
				ItemsPanel = ItemsPanelOf(panel),
				ItemsSource = source,
			};

			try
			{
				await UITestHelper.Load(SUT, x => x.IsLoaded);

				await WaitForContainer(SUT, 0, "Item 0", 20, "initial");
				AssertSingleContainerPerItem(SUT, source, "initial");

				source.Insert(0, "Inserted");
				await WaitForContainer(SUT, 0, "Inserted", 20, "after insert");
				AssertSingleContainerPerItem(SUT, source, "after insert");

				source.RemoveAt(0);
				await WaitForContainer(SUT, 0, "Item 0", 20, "after remove");
				AssertSingleContainerPerItem(SUT, source, "after remove");

				var newSource = Enumerable.Range(0, 5).Select(i => $"New {i}").ToArray();
				SUT.ItemsSource = newSource;
				await WaitForContainer(SUT, 0, "New 0", 20, "after ItemsSource replaced");
				AssertSingleContainerPerItem(SUT, newSource, "after ItemsSource replaced");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25458")]
		public async Task When_ItemsStackPanel_Items_Changes()
		{
			var SUT = new ItemsControl
			{
				Width = 200,
				Height = 200,
				ItemTemplate = FixedHeightItemTemplate(20),
				ItemsPanel = ItemsPanelOf("ItemsStackPanel"),
			};
			for (var i = 0; i < 5; i++)
			{
				SUT.Items.Add($"Item {i}");
			}

			try
			{
				await UITestHelper.Load(SUT, x => x.IsLoaded);

				await WaitForContainer(SUT, 0, "Item 0", 20, "initial");
				AssertSingleContainerPerItem(SUT, SUT.Items.Cast<string>().ToArray(), "initial");

				SUT.Items.Insert(0, "Inserted");
				await WaitForContainer(SUT, 0, "Inserted", 20, "after insert");
				AssertSingleContainerPerItem(SUT, SUT.Items.Cast<string>().ToArray(), "after insert");

				SUT.ItemTemplate = FixedHeightItemTemplate(30);
				await WaitForContainer(SUT, 0, "Inserted", 30, "after ItemTemplate changed");
				AssertSingleContainerPerItem(SUT, SUT.Items.Cast<string>().ToArray(), "after ItemTemplate changed");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static DataTemplate FixedHeightItemTemplate(double height) => (DataTemplate)XamlReader.Load(
			$"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border Height='{height}'><TextBlock Text='{{Binding}}' /></Border></DataTemplate>");

		private static ItemsPanelTemplate ItemsPanelOf(string panel) => (ItemsPanelTemplate)XamlReader.Load(
			$"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><{panel} /></ItemsPanelTemplate>");

		private static async Task WaitForContainer(ItemsControl sut, int index, string content, double height, string step)
		{
			await WindowHelper.WaitFor(
				() => sut.ContainerFromIndex(index) is ContentPresenter { ActualHeight: var actualHeight } container
					&& Equals(container.Content, content)
					&& actualHeight == height,
				timeoutMS: 5000,
				message: $"{step}: expected the container at {index} to show '{content}' at height {height}, got " +
					(sut.ContainerFromIndex(index) is ContentPresenter c ? $"'{c.Content}' at height {c.ActualHeight}" : "none"));

			// The containers are kept across item changes, so the one at the index can show its item before the layout
			// pass that recycles the removed ones.
			await WindowHelper.WaitForIdle();
		}

		// Recycled containers can linger in the panel, so only the arranged ones are expected to show an item.
		private static void AssertSingleContainerPerItem(ItemsControl sut, IReadOnlyCollection<string> items, string step)
		{
			var children = sut.ItemsPanelRoot.Children.OfType<FrameworkElement>().ToArray();
			var shown = children
				.Where(c => c.ActualHeight > 0)
				.Select(c => (c as ContentPresenter)?.Content as string)
				.ToArray();

			Assert.IsTrue(children.Length <= items.Count, $"{step}: {children.Length} containers for {items.Count} items");
			Assert.AreEqual(shown.Length, shown.Distinct().Count(), $"{step}: an item is shown by more than one container");
			Assert.IsTrue(shown.All(items.Contains), $"{step}: a container shows a stale item ({string.Join(", ", shown.Except(items))})");
		}
}
}
