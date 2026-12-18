using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// DisplayMemberPath is shown through a template: the container's content is the item, and a TextBlock bound to the path
// shows the value as text, even when the value is an element (WinUI ItemsControl::PrepareContainerForItemOverrideImpl,
// DisplayMemberTemplate). The element is never placed.
[TestClass]
[RunsOnUIThread]
public class Given_DisplayMemberPath
{
	private static readonly string BorderText = typeof(Border).FullName!;

	[TestMethod]
	[DataRow("ItemsControl")]
	[DataRow("ListView")]
	[DataRow("ComboBox")]
	public async Task When_The_Path_Leads_To_An_Element_Then_Its_Text_Is_Shown(string kind)
	{
		var free = new Border { Width = 10, Height = 10 };
		var child = new Border { Width = 10, Height = 10 };
		var panel = new StackPanel { Children = { child } };
		var items = new[] { new Holder { Value = free }, new Holder { Value = child }, new Holder { Value = "text" } };
		var control = Create(kind);
		control.DisplayMemberPath = nameof(Holder.Value);
		control.ItemsSource = items;

		await Host(panel, control);
		await OpenIfComboBox(control, async () =>
		{
			await AssertShows(control, 0, items[0], BorderText);
			await AssertShows(control, 1, items[1], BorderText);
			await AssertShows(control, 2, items[2], "text");

			Assert.IsNull(VisualTreeHelper.GetParent(free), "The element without a parent was placed");
			Assert.AreSame(panel, VisualTreeHelper.GetParent(child), "The element left its panel");
			Assert.AreEqual(1, panel.Children.Count);
		});
	}

	// A plain ItemsControl and the ComboBox's selection box keep showing the old path's value until their containers
	// are prepared again, on WinUI as on Uno, so only the lists that follow the change are covered.
	[TestMethod]
	[DataRow("ListView")]
	[DataRow("ComboBox")]
	public async Task When_The_Path_Changes_Then_The_Containers_Show_The_New_Value(string kind)
	{
		var child = new Border { Width = 10, Height = 10 };
		var panel = new StackPanel { Children = { child } };
		var items = new[] { new Holder { Name = "a", Value = child }, new Holder { Name = "b", Value = "text" } };
		var control = Create(kind);
		control.DisplayMemberPath = nameof(Holder.Name);
		control.ItemsSource = items;

		await Host(panel, control);
		await OpenIfComboBox(control, async () =>
		{
			await AssertShows(control, 0, items[0], "a");
			await AssertShows(control, 1, items[1], "b");
		});

		control.DisplayMemberPath = nameof(Holder.Value);
		await WindowHelper.WaitForIdle();
		await OpenIfComboBox(control, async () =>
		{
			await AssertShows(control, 0, items[0], BorderText);
			await AssertShows(control, 1, items[1], "text");
			Assert.AreSame(panel, VisualTreeHelper.GetParent(child), "The element left its panel");
		});

		control.DisplayMemberPath = nameof(Holder.Name);
		await WindowHelper.WaitForIdle();
		await OpenIfComboBox(control, async () =>
		{
			await AssertShows(control, 0, items[0], "a");
			await AssertShows(control, 1, items[1], "b");
		});
	}

	[TestMethod]
	[DataRow(0)]
	[DataRow(1)]
	[DataRow(2)]
	public async Task When_The_ComboBox_Selection_Path_Leads_To_An_Element_Then_The_Box_Shows_Its_Text(int index)
	{
		var free = new Border { Width = 10, Height = 10 };
		var child = new Border { Width = 10, Height = 10 };
		var panel = new StackPanel { Children = { child } };
		var items = new[] { new Holder { Value = free }, new Holder { Value = child }, new Holder { Value = "text" } };
		var comboBox = new ComboBox { DisplayMemberPath = nameof(Holder.Value), ItemsSource = items };

		await Host(panel, comboBox);
		comboBox.SelectedIndex = index;
		await WindowHelper.WaitForIdle();

		var box = await AssertBoxShows(comboBox, index == 2 ? "text" : BorderText);
		Assert.AreSame(items[index], box.Content, "The selection box doesn't show the item");
		Assert.IsNull(VisualTreeHelper.GetParent(free), "The element without a parent was placed");
		Assert.AreSame(panel, VisualTreeHelper.GetParent(child), "The element left its panel");
	}

	// The box's text is bound to the selected item, as the containers' text is (WinUI ComboBox::SetContentPresenter
	// copies the container's template), so it follows a change of the value without a new selection.
	[TestMethod]
	public async Task When_The_Selected_Value_Changes_Then_The_Box_Follows()
	{
		var items = new[] { new Holder { Name = "a" }, new Holder { Name = "b" } };
		var comboBox = new ComboBox { DisplayMemberPath = nameof(Holder.Name), ItemsSource = items, SelectedIndex = 0 };

		await Host(comboBox);
		await AssertBoxShows(comboBox, "a");

		items[0].Name = "z";
		await AssertBoxShows(comboBox, "z");
	}

	// The text is left-aligned without wrapping whatever the container's text settings (WinUI
	// CContentPresenter::CreateDefaultContent with a DisplayMemberPath).
	[TestMethod]
	public async Task When_The_Container_Sets_Text_Wrapping_Then_The_Text_Does_Not_Wrap()
	{
		var items = new[] { new Holder { Name = "a" } };
		var control = new ItemsControl
		{
			DisplayMemberPath = nameof(Holder.Name),
			ItemsSource = items,
			ItemContainerStyle = (Style)XamlReader.Load(
				"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentPresenter'>"
				+ "<Setter Property='TextWrapping' Value='Wrap' /></Style>"),
		};

		await Host(control);
		await AssertShows(control, 0, items[0], "a");

		var text = Descendants(control.ContainerFromIndex(0)).OfType<TextBlock>().Single(t => t.Text == "a");
		Assert.AreEqual(TextWrapping.NoWrap, text.TextWrapping);
		Assert.AreEqual(TextAlignment.Left, text.TextAlignment);
		Assert.AreEqual(HorizontalAlignment.Left, text.HorizontalAlignment);
		Assert.AreEqual(VerticalAlignment.Top, text.VerticalAlignment);
	}

	// Uno-only: Uno gives the item to the container's DataContext, with a path as without one. WinUI leaves the
	// container's own DataContext inherited and gives the item to the presenter inside (CContentPresenter::SetDataContext).
	[TestMethod]
	[DataRow("ListView")]
	[DataRow("ComboBox")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_The_Path_Is_Set_Then_The_Container_DataContext_Is_The_Item(string kind)
	{
		var items = new[] { new Holder { Name = "a" } };
		var control = Create(kind);
		control.DisplayMemberPath = nameof(Holder.Name);
		control.ItemsSource = items;

		await Host(control);
		await OpenIfComboBox(control, async () =>
		{
			await AssertShows(control, 0, items[0], "a");
			Assert.AreSame(items[0], ((FrameworkElement)control.ContainerFromIndex(0)).DataContext);
		});
	}

	// An item that is an element itself is placed as is: the path isn't used (WinUI only gives DisplayMemberTemplate to
	// an item that isn't an element).
	[TestMethod]
	public async Task When_The_Item_Is_An_Element_Then_It_Is_Placed_As_Is()
	{
		var item = new Border { Width = 10, Height = 10, Tag = "tag" };
		var list = new ListView { DisplayMemberPath = nameof(FrameworkElement.Tag), ItemsSource = new[] { item } };

		await Host(list);

		var container = (ContentControl)await WindowHelper.WaitForNonNull(() => list.ContainerFromIndex(0));
		await WindowHelper.WaitFor(() => IsInside(item, container), message: "The element isn't in its container");
		Assert.AreSame(item, container.Content);
		CollectionAssert.DoesNotContain(Texts(container), "tag");
	}

	private static ItemsControl Create(string kind) => kind switch
	{
		"ItemsControl" => new ItemsControl(),
		"ListView" => new ListView(),
		"ComboBox" => new ComboBox(),
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};

	private static async Task Host(params UIElement[] children)
	{
		var root = new StackPanel();
		foreach (var child in children)
		{
			root.Children.Add(child);
		}

		WindowHelper.WindowContent = root;
		await WindowHelper.WaitForLoaded(root);
		await WindowHelper.WaitForIdle();
	}

	private static async Task OpenIfComboBox(ItemsControl control, Func<Task> action)
	{
		if (control is not ComboBox comboBox)
		{
			await action();
			return;
		}

		comboBox.IsDropDownOpen = true;
		await WindowHelper.WaitForIdle();
		try
		{
			await action();
		}
		finally
		{
			comboBox.IsDropDownOpen = false;
			await WindowHelper.WaitForIdle();
		}
	}

	private static async Task AssertShows(ItemsControl control, int index, object item, string text)
	{
		// The container is read again on each try: a path change can replace the containers.
		FrameworkElement? container = null;
		await WaitUntil(() => (container = control.ContainerFromIndex(index) as FrameworkElement) is not null && Texts(container).Contains(text));
		if (container is null)
		{
			Assert.Fail($"No container for item {index}");
		}

		CollectionAssert.Contains(Texts(container), text, $"Container {index} shows: {string.Join(", ", Texts(container))}");

		var (content, template) = container switch
		{
			ContentPresenter presenter => (presenter.Content, presenter.ContentTemplate),
			ContentControl contentControl => (contentControl.Content, contentControl.ContentTemplate),
			_ => throw new InvalidOperationException($"Unexpected container {container.GetType()}"),
		};
		Assert.AreSame(item, content, $"Container {index} doesn't hold its item");
		Assert.IsNotNull(template, $"Container {index} has no template for the path");

		if (container is ListViewItem or ComboBoxItem)
		{
			// The item's automation name is the shown text (SelectorItem::GetPlainText reads the template root).
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(container);
			Assert.AreEqual(text, peer.GetName(), $"Automation name of container {index}");
		}
	}

	// Read after layout: WinUI fills the box's template in its layout pass.
	private static async Task<ContentPresenter> AssertBoxShows(ComboBox comboBox, string text)
	{
		var box = SelectionBox(comboBox);
		await WaitUntil(() => Texts(box).Contains(text));
		CollectionAssert.Contains(Texts(box), text, $"The selection box shows: {string.Join(", ", Texts(box))} (content: {box.Content})");
		Assert.IsNotNull(box.ContentTemplate, "The selection box has no template for the path");
		return box;
	}

	// Polls for up to 5 seconds; the caller asserts afterwards, so that a failure says what was shown.
	private static async Task WaitUntil(Func<bool> condition)
	{
		for (var i = 0; i < 100 && !condition(); i++)
		{
			await Task.Delay(50);
		}
	}

	private static ContentPresenter SelectionBox(ComboBox comboBox)
		=> Descendants(comboBox).OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "ContentPresenter")
			?? throw new InvalidOperationException("Failed to find the ComboBox's ContentPresenter part");

	private static List<string> Texts(DependencyObject root) => Descendants(root).OfType<TextBlock>().Select(t => t.Text).ToList();

	private static bool IsInside(DependencyObject element, DependencyObject ancestor)
	{
		for (var current = VisualTreeHelper.GetParent(element); current is not null; current = VisualTreeHelper.GetParent(current))
		{
			if (ReferenceEquals(current, ancestor))
			{
				return true;
			}
		}

		return false;
	}

	private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
	{
		var count = VisualTreeHelper.GetChildrenCount(root);
		for (var i = 0; i < count; i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			yield return child;
			foreach (var descendant in Descendants(child))
			{
				yield return descendant;
			}
		}
	}

	public sealed class Holder : INotifyPropertyChanged
	{
		private object? _value;
		private string? _name;

		public event PropertyChangedEventHandler? PropertyChanged;

		public object? Value
		{
			get => _value;
			set => Set(ref _value, value);
		}

		public string? Name
		{
			get => _name;
			set => Set(ref _name, value);
		}

		private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
		{
			field = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}
}
