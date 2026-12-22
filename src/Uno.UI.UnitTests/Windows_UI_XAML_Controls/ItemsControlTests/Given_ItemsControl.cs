using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.Extensions;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using AwesomeAssertions.Execution;
using Uno.UI.Helpers;
using Uno.UI.Extensions;

namespace Uno.UI.Tests.ItemsControlTests
{
#if !IS_UNIT_TESTS
	[RuntimeTests.RunsOnUIThread]
#endif
	[UITestClass]
	public class Given_ItemsControl
	{
#if __CROSSRUNTIME__
		[TestMethod]
		public async Task When_EarlyItems()
		{
			var style = new Style(typeof(ItemsControl));
			style.Setters.Add(new Setter(Control.TemplateProperty, XamlHelper.LoadXaml<ControlTemplate>("""
				<ControlTemplate>
					<ItemsPresenter />
				</ControlTemplate>
			""")));
			var panelTemplate = XamlHelper.LoadXaml<ItemsPanelTemplate>("""
				<ItemsPanelTemplate>
					<StackPanel x:Name="SutPanel" />
				</ItemsPanelTemplate>
			""");
			var SUT = new ItemsControl()
			{
				Style = style,
				ItemsPanel = panelTemplate,
				Items = {
					new Border { Name = "b1" }
				}
			};

			// ItemsPanelTemplate won't materialized until ItemsPresenter is measured.
			SUT.Measure(new Size(1000, 1000));

			// Search on the panel for now, as the name lookup is not properly
			// aligned on net46.
			Assert.IsNotNull(SUT.FindName("b1"));
		}
#endif

		[TestMethod]
		public void When_ItemsChanged()
		{
			var SUT = new MyItemsControl();

			int onVectorChanged = 0;

			SUT.Items.VectorChanged += (s, e) => onVectorChanged++;

			Assert.AreEqual(0, SUT.OnItemsChangedCallCount);
			Assert.AreEqual(0, onVectorChanged);

			SUT.Items.Add(new Border());

			Assert.AreEqual(1, SUT.OnItemsChangedCallCount);
			Assert.AreEqual(1, onVectorChanged);
			Assert.IsNotNull(SUT.ItemsChangedArgs as IVectorChangedEventArgs);

			SUT.Items.RemoveAt(0);

			Assert.AreEqual(2, SUT.OnItemsChangedCallCount);
			Assert.AreEqual(2, onVectorChanged);
			Assert.IsEmpty(SUT.Items);
		}

#if IS_UNIT_TESTS
		[TestMethod]
		public void When_TemplatedParent_Before_Loading()
		{
			var itemsPresenter = new ItemsPresenter();

			var style = new Style(typeof(ItemsControl))
			{
				Setters =  {
					new Setter(Control.TemplateProperty, new ControlTemplate(null, (_, _) => itemsPresenter))
				}
			};

			var panel = new StackPanel();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				Items = {
					new Border { Name = "b1" }
				},
				Style = style
			};

			//Assert.IsNull(SUT.ItemsPresenter);

			// Materialize the SUT template so the ItemsPresenter becomes a descendant of the
			// ItemsControl, then load it: ItemsPresenter.OnLoaded finds its templated-parent
			// ItemsControl and wires up SUT.ItemsPresenter.
			SUT.ApplyTemplate();
			SUT.FindFirstDescendantOrThrow<ItemsPresenter>().ForceLoaded();

			Assert.IsNotNull(SUT.ItemsPresenter);
		}
#endif

		[TestMethod]
		public void When_OnItemsSourceChanged()
		{
			var count = 0;
			var panel = new StackPanel();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				}),
				ItemsSource = new[]
				{
					"Item1"
				}
			};

			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(1, count);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25444")]
		public void When_ItemTemplateSelector_Never_Receives_Null_Item()
		{
			var panel = new StackPanel();
			var selector = new RecordingTemplateSelector();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplateSelector = selector,
				ItemsSource = new[] { "a", "b", "c" },
			};

			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(0, selector.NullItemCalls);
			CollectionAssert.AreEquivalent(new[] { "a", "b", "c" }, selector.Items.Distinct().ToArray());
			Assert.AreEqual(3, panel.Children.Count);
			Assert.AreEqual(0, selector.DefaultTemplateCalls, "The selector should not run while the container shows an ImplicitTextBlock placeholder.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25444")]
		public void When_ItemTemplateSelector_Dereferences_Item()
		{
			var panel = new StackPanel();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplateSelector = new DereferencingTemplateSelector(),
				ItemsSource = new[] { "a", "b", "c" },
			};

			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(3, panel.Children.Count);
		}

		private class RecordingTemplateSelector : DataTemplateSelector
		{
			private readonly DataTemplate _template = new DataTemplate(null, (_, _) => new Border());

			public int NullItemCalls { get; private set; }

			// Counts calls made while the container already shows an ImplicitTextBlock placeholder.
			public int DefaultTemplateCalls { get; private set; }

			public List<object> Items { get; } = new();

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
			{
				if (item is null)
				{
					NullItemCalls++;
					return null;
				}

				if (container is ContentPresenter { IsUsingDefaultTemplate: true })
				{
					DefaultTemplateCalls++;
				}

				Items.Add(item);
				return _template;
			}
		}

		private class DereferencingTemplateSelector : DataTemplateSelector
		{
			private readonly DataTemplate _template = new DataTemplate(null, (_, _) => new Border());

			protected override DataTemplate SelectTemplateCore(object item, DependencyObject container)
				=> ((string)item).Length > 0 ? _template : null;
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterRemove_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list.RemoveAt(1);
			}

			CheckItemsSourceChanged(Operation);
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterInsert_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list.Insert(2, "new item");
			}

			CheckItemsSourceChanged(Operation);
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterAdd_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list.Add("new item at the end");
			}

			CheckItemsSourceChanged(Operation);
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterClear_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list.Clear();
			}

			CheckItemsSourceChanged(Operation);
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterMove_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list.Move(1, 3);
			}

			CheckItemsSourceChanged(Operation);
		}

		[TestMethod]
		public void When_OnItemsSourceChanged_AfterReplace_ThenIndexesAreRecalculated()
		{
			void Operation(ObservableCollection<string> list)
			{
				list[1] = "new index 1";
			}

			CheckItemsSourceChanged(Operation);
		}

		private static void CheckItemsSourceChanged(Action<ObservableCollection<string>> operation)
		{
			var source = new ObservableCollection<string>();

			source.Add("item 0");
			source.Add("item 1");
			source.Add("item 2");
			source.Add("item 3");
			source.Add("item 4");

			var panel = new StackPanel();
			var sut = new ItemsControl
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) => { return new Border(); }),
				ItemsSource = source
			};

			sut.Measure(new Size(1000, 1000));

			using var _ = new AssertionScope();

			CheckIndexes();

			operation(source);
			sut.Measure(new Size(1000, 1000));

			CheckIndexes();

			void CheckIndexes()
			{
				panel.Children.Should().HaveCount(source.Count);

				for (var i = 0; i < panel.Children.Count; i++)
				{
					var child = panel.Children[i];
					var index = sut.IndexFromContainer(child);
					index.Should().Be(i);
				}
			}
		}

		[TestMethod]
		public void When_CollectionViewSource()
		{
			var count = 0;
			var panel = new StackPanel();

			var cvs = new CollectionViewSource();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				}),
				ItemsSource = cvs
			};

			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(0, count);

			cvs.Source = new[] { 42 };
			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(1, count);
		}

#if IS_UNIT_TESTS
		[TestMethod]
		public void When_GroupedCollectionViewSource()
		{
			var count = 0;
			var panel = new StackPanel();

			var ungrouped = new[] { "Arg", "Aought", "Crab", "Crump", "Dart", "Fish", "Flash", "Fork", "Lion", "Louse", "Lemur" };
			var groups = ungrouped.GroupBy(s => s.First().ToString()).ToArray();
			var obsGroups = groups.Select(g => new Helpers.GroupedObservableCollection<string>(g)).ToArray();
			var source = new ObservableCollection<object>(obsGroups);

			var cvs = new CollectionViewSource
			{
				Source = source,
				IsSourceGrouped = true
			}.View;

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				}),
			};

			SUT.ItemsSource = cvs;
			SUT.Measure(new Size(1000, 1000));

			Assert.AreEqual(11, count);
		}
#endif

		[TestMethod]
		public void When_ObservableVectorIntChanged()
		{
			var count = 0;
			var panel = new StackPanel();

			var source = new ObservableVector<int>() { 1, 2, 3 };

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};

			Assert.AreEqual(0, count);

			SUT.ItemsSource = source;
			SUT.Measure(new Size(1000, 1000));
			Assert.AreEqual(3, count);

			source.Add(4);
			Assert.AreEqual(4, count);

			source.Remove(1);
			Assert.AreEqual(4, count);

			source[0] = 5;
			// Data template is not recreated because of pooling
			Assert.AreEqual(FrameworkTemplatePool.IsPoolingEnabled ? 4 : 5, count);
		}

		[TestMethod]
		public void When_ObservableVectorStringChanged()
		{
			var count = 0;
			var panel = new StackPanel();

			var source = new ObservableVector<string>() { "1", "2", "3" };

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};

			Assert.AreEqual(0, count);

			SUT.ItemsSource = source;
			SUT.Measure(new Size(1000, 1000));
			Assert.AreEqual(3, count);

			source.Add("4");
			Assert.AreEqual(4, count);

			source.Remove("1");
			Assert.AreEqual(4, count);

			source[0] = "5";
			// Data template is not recreated because of pooling
			Assert.AreEqual(FrameworkTemplatePool.IsPoolingEnabled ? 4 : 5, count);
		}

		[TestMethod]
		public void When_ObservableCollectionChanged()
		{
			var count = 0;
			var panel = new StackPanel();

			var source = new ObservableCollection<int>() { 1, 2, 3 };

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};

			Assert.AreEqual(0, count);

			SUT.ItemsSource = source;
			SUT.Measure(new Size(1000, 1000));
			Assert.AreEqual(3, count);
			Assert.HasCount(3, SUT.Items);
			Assert.HasCount(3, SUT.ItemsPanelRoot.Children);

			source.Add(4);
			Assert.AreEqual(4, count);
			Assert.HasCount(4, SUT.Items);
			Assert.HasCount(4, SUT.ItemsPanelRoot.Children);

			source.Remove(1);
			Assert.AreEqual(4, count);
			Assert.HasCount(3, SUT.Items);
			Assert.HasCount(3, SUT.ItemsPanelRoot.Children);

			source[0] = 5;
			// Data template is not recreated because of pooling
			Assert.AreEqual(FrameworkTemplatePool.IsPoolingEnabled ? 4 : 5, count);
			Assert.HasCount(3, SUT.Items);
			Assert.HasCount(3, SUT.ItemsPanelRoot.Children);
		}

		[TestMethod]
		public void When_ContainerStyleSet()
		{
			var count = 0;
			var panel = new StackPanel();

			var source = new ObservableVector<int>() { 1, 2, 3 };

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemContainerStyle = BuildBasicContainerStyle(),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};

			SUT.ApplyTemplate();

			Assert.AreEqual(0, count);

			SUT.ItemsSource = source;
			SUT.Measure(new Size(1000, 1000));
			Assert.AreEqual(3, count);

			source.Add(4);
			Assert.AreEqual(4, count);

			source.Remove(1);
			Assert.AreEqual(4, count);
		}

		[TestMethod]
		public void When_ItemsSource_Changes_Items_VectorChanged_Triggered()
		{
			var listView = new ItemsControl();

			var triggerCount = 0;
			listView.Items.VectorChanged += (s, e) =>
			{
				triggerCount++;
			};

			listView.ItemsSource = new List<int>() { 1, 2 };

			Assert.AreEqual(1, triggerCount);
			Assert.HasCount(2, listView.Items);

			listView.ItemsSource = new List<int>() { 3, 4 };

			Assert.AreEqual(2, triggerCount);
			Assert.HasCount(2, listView.Items);

			listView.ItemsSource = null;

			Assert.AreEqual(3, triggerCount);
			Assert.IsEmpty(listView.Items);
		}

#if IS_UNIT_TESTS
		[TestMethod]
		public void When_Collection_Reset()
		{
			var count = 0;
			var panel = new StackPanel();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemContainerStyle = BuildBasicContainerStyle(),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};
			SUT.ApplyTemplate();

			var c = new Helpers.ObservableCollectionEx<string>();
			c.Add("One");
			c.Add("Two");
			c.Add("Three");

			SUT.ItemsSource = c;
			SUT.Measure(new Size(1000, 1000));
			Assert.AreEqual(3, count);

			Assert.HasCount(3, SUT.Items);

			using (c.BatchUpdate())
			{
				c.Add("Four");
				c.Add("Five");
			}
			SUT.Measure(new Size(1000, 1000));

			Assert.HasCount(5, SUT.Items);
			Assert.AreEqual(count, FrameworkTemplatePool.IsPoolingEnabled ? 5 : 8);
			Assert.IsNotNull(SUT.ContainerFromItem("One"));
			Assert.IsNotNull(SUT.ContainerFromItem("Four"));
			Assert.IsNotNull(SUT.ContainerFromItem("Five"));
		}
#endif

		[TestMethod]
		public void When_Collection_Append()
		{
			var count = 0;
			var panel = new StackPanel();

			var SUT = new ItemsControl()
			{
				ItemsPanel = new ItemsPanelTemplate(null, (_, _) => panel),
				ItemContainerStyle = BuildBasicContainerStyle(),
				ItemTemplate = new DataTemplate(null, (_, _) =>
				{
					count++;
					return new Border();
				})
			};
			SUT.ApplyTemplate();

			var c = new ObservableCollection<string>();

			SUT.ItemsSource = c;
			SUT.Measure(new Size(1000, 1000));

			c.Add("One");
			Assert.AreEqual(1, count);

			c.Add("Two");
			Assert.AreEqual(2, count);

			c.Add("Three");
			Assert.AreEqual(3, count);

			Assert.HasCount(3, SUT.Items);

			c.Add("Four");

			Assert.HasCount(4, SUT.Items);
			Assert.AreEqual(4, count);
		}

		// Empty ItemContainerStyle: these tests assert only item/container generation, not container visuals.
		// The previous Setter<ListViewItem>("Template", ...) was a type-guarded no-op on the ContentPresenter
		// containers ItemsControl actually creates, and a real Control.Template setter is invalid there, so no
		// container Template is applied either way.
		private Style BuildBasicContainerStyle() =>
			new Style(typeof(Microsoft.UI.Xaml.Controls.ListViewItem));

	}

	public partial class MyItemsControl : ItemsControl
	{
		public int OnItemsChangedCallCount { get; private set; }
		public object ItemsChangedArgs { get; private set; }

		protected override void OnItemsChanged(object e)
		{
			OnItemsChangedCallCount++;
			ItemsChangedArgs = e;
			base.OnItemsChanged(e);
		}
	}
}
