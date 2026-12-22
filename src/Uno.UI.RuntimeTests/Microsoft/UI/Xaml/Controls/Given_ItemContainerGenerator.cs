#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.Foundation.Collections;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ItemContainerGenerator
{
	private sealed class Group : ObservableCollection<string>
	{
		public Group(string key, params string[] items) : base(items) => Key = key;

		public string Key { get; }
	}

	[TestCleanup]
	public void Cleanup() => WindowHelper.WindowContent = null;

	private static ItemsPanelTemplate PanelTemplate(string panel) => (ItemsPanelTemplate)XamlReader.Load(
		$"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{panel}</ItemsPanelTemplate>");

	private static DataTemplate Template(string content) => (DataTemplate)XamlReader.Load(
		$"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{content}</DataTemplate>");

	private static string[] ShownTexts(DependencyObject root)
	{
		List<string> texts = new();
		void Visit(DependencyObject element)
		{
			if (element is TextBlock { Text.Length: > 0 } textBlock)
			{
				texts.Add(textBlock.Text);
			}

			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
			{
				Visit(VisualTreeHelper.GetChild(element, i));
			}
		}

		Visit(root);
		return texts.ToArray();
	}

	[TestMethod]
	public async Task When_Plain_Panel_Then_Maps_Containers()
	{
		ItemsControl sut = new() { ItemsSource = new List<string> { "a", "b", "c" } };
		await UITestHelper.Load(sut, x => x.IsLoaded);

		var generator = sut.ItemContainerGenerator;
		var container = sut.ItemsPanelRoot.Children[1];

		Assert.HasCount(3, sut.ItemsPanelRoot.Children);
		Assert.AreSame(container, generator.ContainerFromIndex(1));
		Assert.AreSame(container, generator.ContainerFromItem("b"));
		Assert.AreEqual(1, generator.IndexFromContainer(container));
		Assert.AreEqual("b", generator.ItemFromContainer(container));
		Assert.AreSame(container, sut.ContainerFromIndex(1));
	}

	[TestMethod]
	public async Task When_Source_Changes_Then_ItemsChanged_Raised()
	{
		ObservableCollection<string> source = new() { "a", "b" };
		ItemsControl sut = new() { ItemsSource = source };
		await UITestHelper.Load(sut, x => x.IsLoaded);

		List<CollectionChange> changes = new();
		sut.ItemContainerGenerator.ItemsChanged += (_, e) => changes.Add((CollectionChange)e.Action);

		source.Insert(1, "c");
		source.RemoveAt(0);

		CollectionAssert.AreEqual(new[] { CollectionChange.ItemInserted, CollectionChange.ItemRemoved }, changes);
		CollectionAssert.AreEqual(new[] { "c", "b" }, sut.ItemsPanelRoot.Children.Select(sut.ItemFromContainer).ToArray());
		Assert.AreEqual(1, sut.IndexFromContainer(sut.ItemsPanelRoot.Children[1]));
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Layout_Updated_While_Source_Changes_Then_Containers_Mapped(bool replaceSource)
	{
		ObservableCollection<string> source = new() { "a", "b" };
		ItemsControl sut = new() { ItemsSource = source };
		await UITestHelper.Load(sut, x => x.IsLoaded);

		// Raised while the generator still holds the containers it's about to drop.
		sut.ItemContainerGenerator.ItemsChanged += (_, _) => sut.UpdateLayout();
		sut.Items.VectorChanged += (_, _) => sut.UpdateLayout();

		if (replaceSource)
		{
			sut.ItemsSource = new List<string> { "x", "y", "z" };
		}
		else
		{
			source.Clear();
			source.Add("x");
			source.Add("y");
			source.Add("z");
		}

		await WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "x", "y", "z" }, sut.ItemsPanelRoot.Children.Select(sut.ItemFromContainer).ToArray());
		Assert.AreEqual("x y z", string.Join(" ", ShownTexts(sut)));
	}

	[TestMethod]
	public async Task When_Grouped_In_Plain_Panel_Then_GroupItems_Generated()
	{
		ObservableCollection<Group> source = new() { new("A", "a1", "a2"), new("B", "b1") };
		CollectionViewSource cvs = new() { IsSourceGrouped = true, Source = source };
		ItemsControl sut = new()
		{
			ItemsPanel = PanelTemplate("<StackPanel />"),
			ItemTemplate = Template("<TextBlock Text='{Binding}' />"),
		};
		sut.GroupStyle.Add(new GroupStyle { HeaderTemplate = Template("<TextBlock Text='{Binding Key}' />") });
		sut.ItemsSource = cvs.View;
		await UITestHelper.Load(sut, x => x.IsLoaded);

		Assert.IsTrue(sut.IsGrouping);
		Assert.HasCount(2, sut.ItemsPanelRoot.Children);
		Assert.IsTrue(sut.ItemsPanelRoot.Children.All(child => child is GroupItem));
		Assert.AreEqual("A a1 a2 B b1", string.Join(" ", ShownTexts(sut)));

		source[1].Add("b2");
		source.Insert(1, new("N", "n1"));
		await WindowHelper.WaitForIdle();

		Assert.HasCount(3, sut.ItemsPanelRoot.Children);
		Assert.AreEqual("A a1 a2 N n1 B b1 b2", string.Join(" ", ShownTexts(sut)));

		source.RemoveAt(0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("N n1 B b1 b2", string.Join(" ", ShownTexts(sut)));
	}

	[TestMethod]
	public async Task When_WrapGrid_Then_Items_Wrap()
	{
		ObservableCollection<string> source = new() { "a", "b", "c" };
		ItemsControl sut = new()
		{
			Width = 300,
			Height = 300,
			ItemsPanel = PanelTemplate("<WrapGrid Orientation='Horizontal' ItemWidth='60' ItemHeight='30' MaximumRowsOrColumns='2' />"),
			ItemTemplate = Template("<TextBlock Text='{Binding}' />"),
			ItemsSource = source,
		};
		await UITestHelper.Load(sut, x => x.IsLoaded);

		Point PositionOf(int index)
		{
			var container = (UIElement)sut.ContainerFromIndex(index);
			var position = container.TransformToVisual(sut.ItemsPanelRoot).TransformPoint(default);

			// The display scale leaves a rounding error in the transform.
			return new Point(Math.Round(position.X), Math.Round(position.Y));
		}

		Assert.AreEqual(new Point(0, 0), PositionOf(0));
		Assert.AreEqual(new Point(60, 0), PositionOf(1));
		Assert.AreEqual(new Point(0, 30), PositionOf(2));

		source.Insert(0, "new");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("new", sut.ItemFromContainer(sut.ContainerFromIndex(0)));
		Assert.AreEqual(new Point(0, 0), PositionOf(0));
		Assert.AreEqual(new Point(60, 30), PositionOf(3));
	}
}
