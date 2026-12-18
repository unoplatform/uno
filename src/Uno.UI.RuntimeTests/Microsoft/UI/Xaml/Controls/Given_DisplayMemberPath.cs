using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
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
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27730")]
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
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27730")]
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

	// WinUI shows an item without a path through the same template (ItemsControl::PrepareContainerForItemOverrideImpl), so the
	// presenter's text settings do the same to both. Settings from the style wrap both texts on Uno and neither on WinUI;
	// settings that change later wrap both on Uno and WinUI.
	[TestMethod]
	public async Task When_The_Container_Sets_Text_Wrapping_Then_It_Does_The_Same_With_And_Without_A_Path()
	{
		var (pathText, defaultText) = await ShowWithAndWithoutPath(
			new Setter(ContentPresenter.TextWrappingProperty, TextWrapping.Wrap),
			new Setter(ContentPresenter.MaxLinesProperty, 2));

		Assert.AreEqual(defaultText.TextWrapping, pathText.TextWrapping, "Wrapping, from the style");
		Assert.AreEqual(defaultText.MaxLines, pathText.MaxLines, "Max lines, from the style");
		Assert.AreEqual(defaultText.ActualHeight, pathText.ActualHeight, "Height, from the style");

		foreach (var text in new[] { pathText, defaultText })
		{
			var presenter = (ContentPresenter)VisualTreeHelper.GetParent(text);
			presenter.TextWrapping = TextWrapping.WrapWholeWords;
			presenter.MaxLines = 3;
		}

		await WindowHelper.WaitForIdle();
		foreach (var text in new[] { pathText, defaultText })
		{
			Assert.AreEqual(TextWrapping.WrapWholeWords, text.TextWrapping);
			Assert.AreEqual(3, text.MaxLines);
		}
	}

	// Uno-only: WinUI's ContentPresenter has no TextAlignment.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_The_Container_Sets_Text_Alignment_Then_It_Applies_With_And_Without_A_Path()
	{
#if HAS_UNO
		var (pathText, defaultText) = await ShowWithAndWithoutPath(new Setter(ContentPresenter.TextAlignmentProperty, TextAlignment.Right));

		Assert.AreEqual(TextAlignment.Right, defaultText.TextAlignment);
		Assert.AreEqual(TextAlignment.Right, pathText.TextAlignment);
#else
		await Task.CompletedTask;
#endif
	}

	// Uno hides both texts from the control and content views, WinUI neither.
	[TestMethod]
	public async Task When_The_Container_Is_In_The_Raw_Accessibility_View_Then_The_Text_Is_In_The_Same_Views_With_And_Without_A_Path()
	{
		var (pathText, defaultText) = await ShowWithAndWithoutPath(new Setter(AutomationProperties.AccessibilityViewProperty, AccessibilityView.Raw));

		var pathPeer = FrameworkElementAutomationPeer.CreatePeerForElement(pathText);
		var defaultPeer = FrameworkElementAutomationPeer.CreatePeerForElement(defaultText);
		Assert.AreEqual(defaultPeer.IsControlElement(), pathPeer.IsControlElement(), "Control view");
		Assert.AreEqual(defaultPeer.IsContentElement(), pathPeer.IsContentElement(), "Content view");
	}

	// WinUI makes the text of a path and the text of an item without a path the same way (CContentPresenter::CreateDefaultContent),
	// and an app's implicit TextBlock style reaches neither (ResourceResolver::ResolveImplicitStyleKeyImpl).
	[TestMethod]
	[DataRow("ItemsControl", false)]
	[DataRow("ItemsControl", true)]
	[DataRow("ListView", false)]
	[DataRow("ListView", true)]
	[DataRow("GridView", false)]
	[DataRow("GridView", true)]
	[DataRow("ListBox", false)]
	[DataRow("ListBox", true)]
	[DataRow("FlipView", false)]
	[DataRow("FlipView", true)]
	[DataRow("ComboBox", false)]
	[DataRow("ComboBox", true)]
	public async Task When_The_App_Has_An_Implicit_TextBlock_Style_Then_The_Text_Looks_The_Same_With_And_Without_A_Path(string kind, bool aligned)
	{
		using var _ = StyleHelper.UseAppLevelResources(new ResourceDictionary { [typeof(TextBlock)] = CreateTextStyle() });

		var (withPath, withoutPath) = CreateWithAndWithoutPath(kind, aligned);
		var plain = new TextBlock { Text = "plain" };
		await Host(plain, withPath, withoutPath);
		Assert.AreEqual(30d, plain.FontSize, "The app's implicit style doesn't apply");

		var look = await AssertSameLook(withPath, withoutPath);
		Assert.AreNotEqual(30d, look.FontSize, "The text takes the app's implicit style");

		static Style CreateTextStyle()
		{
			var style = new Style(typeof(TextBlock));
			style.Setters.Add(new Setter(TextBlock.FontSizeProperty, 30d));
			style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Microsoft.UI.Colors.Red)));
			style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
			style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
			return style;
		}
	}

	[TestMethod]
	[DataRow("ListView")]
	[DataRow("ComboBox")]
	public async Task When_The_Flow_Is_Right_To_Left_Then_The_Text_Looks_The_Same_With_And_Without_A_Path(string kind)
	{
		var (withPath, withoutPath) = CreateWithAndWithoutPath(kind, aligned: true);
		withPath.FlowDirection = FlowDirection.RightToLeft;
		withoutPath.FlowDirection = FlowDirection.RightToLeft;

		await Host(withPath, withoutPath);

		var look = await AssertSameLook(withPath, withoutPath);
		if (kind != "ComboBox")
		{
			// On Uno, the text in the drop-down is left-to-right: https://github.com/unoplatform/uno/issues/24422
			Assert.AreEqual(FlowDirection.RightToLeft, look.FlowDirection);
		}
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
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27730")]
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

	// Without a path, the item itself is shown. WinUI does that through the same template, with an empty path; Uno through the
	// presenter's default text, so its ContentTemplate stays null.
	[TestMethod]
	[DataRow("ItemsControl")]
	[DataRow("ListView")]
	[DataRow("ComboBox")]
	public async Task When_There_Is_No_Path_Then_The_Item_Is_Shown(string kind)
	{
		var item = new Named("a");
		var control = Create(kind);
		control.ItemsSource = new[] { item };

		await Host(control);
		await OpenIfComboBox(control, async () =>
		{
			FrameworkElement? container = null;
			await WaitUntil(() => (container = control.ContainerFromIndex(0) as FrameworkElement) is not null && Texts(container).Contains("a"));
			Assert.IsNotNull(container);
			CollectionAssert.Contains(Texts(container), "a");
			var (content, template) = ReadContent(container);
			Assert.AreSame(item, content);
#if HAS_UNO
			Assert.IsNull(template);
#else
			Assert.IsNotNull(template);
#endif
		});
	}

	// A virtualized list gives a container it reuses the same template and another item: its text follows the new item.
	[TestMethod]
	public async Task When_A_Container_Is_Reused_Then_It_Shows_Its_New_Item()
	{
		var items = Enumerable.Range(0, 200).Select(i => new Holder { Name = "item " + i }).ToArray();
		var list = new ListView { Width = 200, Height = 200, DisplayMemberPath = nameof(Holder.Name), ItemsSource = items };
		await Host(list);

		var before = Realized();
		list.ScrollIntoView(items[^1]);
		await WindowHelper.WaitFor(() => list.ContainerFromIndex(items.Length - 1) is not null, message: "The last item isn't realized");
		await WindowHelper.WaitForIdle();

		var reused = Realized().Where(c => before.TryGetValue(c.Key, out var old) && old != c.Value).ToArray();
		Assert.AreNotEqual(0, reused.Length, "premise: no container was reused");
		foreach (var (container, index) in reused)
		{
			await AssertShows(list, index, items[index], items[index].Name!);

			items[before[container]].Name = "old " + index;
			items[index].Name = "new " + index;
			await AssertShows(list, index, items[index], "new " + index);
			CollectionAssert.DoesNotContain(Texts(container), "old " + index);
		}

		Dictionary<DependencyObject, int> Realized() => Enumerable.Range(0, items.Length)
			.Select(i => (Container: list.ContainerFromIndex(i), Index: i))
			.Where(c => c.Container is not null)
			.ToDictionary(c => c.Container, c => c.Index);
	}

	private static ItemsControl Create(string kind) => kind switch
	{
		"ItemsControl" => new ItemsControl(),
		"ListView" => new ListView(),
		"GridView" => new GridView(),
		"ListBox" => new ListBox(),
		"FlipView" => new FlipView(),
		"ComboBox" => new ComboBox(),
		_ => throw new ArgumentOutOfRangeException(nameof(kind)),
	};

	private static (ItemsControl WithPath, ItemsControl WithoutPath) CreateWithAndWithoutPath(string kind, bool aligned)
	{
		var items = new[] { new Named("name"), new Named("other") };
		var withPath = Create(kind);
		var withoutPath = Create(kind);
		withPath.DisplayMemberPath = nameof(Named.Name);
		foreach (var control in new[] { withPath, withoutPath })
		{
			control.Width = 300;
			control.Height = 160;
			control.ItemsSource = items;
			if (aligned)
			{
				control.HorizontalContentAlignment = HorizontalAlignment.Right;
				control.VerticalContentAlignment = VerticalAlignment.Bottom;
				control.ItemContainerStyle = CreateAlignedContainerStyle(kind);
			}
		}

		return (withPath, withoutPath);
	}

	private static Style CreateAlignedContainerStyle(string kind)
	{
		var type = kind switch
		{
			"ItemsControl" => typeof(ContentPresenter),
			"ListView" => typeof(ListViewItem),
			"GridView" => typeof(GridViewItem),
			"ListBox" => typeof(ListBoxItem),
			"FlipView" => typeof(FlipViewItem),
			"ComboBox" => typeof(ComboBoxItem),
			_ => throw new ArgumentOutOfRangeException(nameof(kind)),
		};

		var isPresenter = type == typeof(ContentPresenter);
		var style = new Style(type);
		style.Setters.Add(new Setter(isPresenter ? ContentPresenter.HorizontalContentAlignmentProperty : Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
		style.Setters.Add(new Setter(isPresenter ? ContentPresenter.VerticalContentAlignmentProperty : Control.VerticalContentAlignmentProperty, VerticalAlignment.Bottom));
		style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 80d));
		return style;
	}

	// The texts of a long name in two narrow ItemsControls, whose containers (ContentPresenters) have the given setters.
	private static async Task<(TextBlock PathText, TextBlock DefaultText)> ShowWithAndWithoutPath(params Setter[] setters)
	{
		var items = new[] { new Named("a long name that needs more than one line") };
		var style = new Style(typeof(ContentPresenter));
		foreach (var setter in setters)
		{
			style.Setters.Add(setter);
		}

		var withPath = new ItemsControl { Width = 80, DisplayMemberPath = nameof(Named.Name), ItemsSource = items, ItemContainerStyle = style };
		var withoutPath = new ItemsControl { Width = 80, ItemsSource = items, ItemContainerStyle = style };

		await Host(withPath, withoutPath);
		return (await Find(withPath), await Find(withoutPath));

		async Task<TextBlock> Find(ItemsControl control)
			=> (await WindowHelper.WaitForNonNull(() => FindText(control.ContainerFromIndex(0), items[0].Name)))!;
	}

	// Compares the first item's text in the containers, and in the selection boxes of two ComboBoxes.
	private static async Task<TextLook> AssertSameLook(ItemsControl withPath, ItemsControl withoutPath)
	{
		var look = await ReadContainerLook(withPath);
		Assert.AreEqual(await ReadContainerLook(withoutPath), look, "In the item's container");

		if (withPath is ComboBox boxWithPath && withoutPath is ComboBox boxWithoutPath)
		{
			boxWithPath.SelectedIndex = 0;
			boxWithoutPath.SelectedIndex = 0;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(
				await ReadLook(() => SelectionBox(boxWithoutPath), boxWithoutPath),
				await ReadLook(() => SelectionBox(boxWithPath), boxWithPath),
				"In the selection box");
		}

		return look;

		static async Task<TextLook> ReadContainerLook(ItemsControl control)
		{
			TextLook? look = null;
			await OpenIfComboBox(control, async () => look = await ReadLook(() => control.ContainerFromIndex(0), null));
			return look!;
		}
	}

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

		var (content, template) = ReadContent(container);
		Assert.AreSame(item, content, $"Container {index} doesn't hold its item");
		Assert.IsNotNull(template, $"Container {index} has no template for the path");

		if (container is ListViewItem or ComboBoxItem)
		{
			// The item's automation name is the shown text (SelectorItem::GetPlainText reads the template root).
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(container);
			Assert.AreEqual(text, peer.GetName(), $"Automation name of container {index}");
		}
	}

	private static (object? Content, DataTemplate? Template) ReadContent(FrameworkElement container) => container switch
	{
		ContentPresenter presenter => (presenter.Content, presenter.ContentTemplate),
		ContentControl contentControl => (contentControl.Content, contentControl.ContentTemplate),
		_ => throw new InvalidOperationException($"Unexpected container {container.GetType()}"),
	};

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

	private static TextBlock? FindText(DependencyObject? root, string text)
		=> root is null ? null : Descendants(root).OfType<TextBlock>().FirstOrDefault(t => t.Text == text);

	// How the first item's text looks, and where it is inside the ancestor (the root when null).
	private static async Task<TextLook> ReadLook(Func<DependencyObject?> root, UIElement? ancestor)
	{
		TextBlock? text = null;
		await WaitUntil(() => (text = FindText(root(), "name")) is { ActualHeight: > 0 });
		Assert.IsNotNull(text, "The item's text isn't shown");

		var position = text.TransformToVisual(ancestor ?? (UIElement)root()!).TransformPoint(default);
		return new(
			text.FontSize,
			(text.Foreground as SolidColorBrush)?.Color.ToString(),
			text.TextWrapping,
			text.TextTrimming,
			text.TextAlignment,
			text.HorizontalAlignment,
			text.VerticalAlignment,
			text.FlowDirection,
			Math.Round(text.ActualWidth),
			Math.Round(text.ActualHeight),
			Math.Round(position.X),
			Math.Round(position.Y));
	}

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

	private sealed record TextLook(
		double FontSize,
		string? Foreground,
		TextWrapping Wrapping,
		TextTrimming Trimming,
		TextAlignment TextAlignment,
		HorizontalAlignment HorizontalAlignment,
		VerticalAlignment VerticalAlignment,
		FlowDirection FlowDirection,
		double Width,
		double Height,
		double X,
		double Y);

	// Shows the same text with a path to Name and without one.
	public sealed class Named(string name)
	{
		public string Name { get; } = name;

		public override string ToString() => Name;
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
