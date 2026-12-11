using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
#if HAS_UNO_WINUI
using PointerDeviceType = Microsoft.UI.Input.PointerDeviceType;
#else
using PointerDeviceType = Windows.Devices.Input.PointerDeviceType;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The text boxes mark Tapped handled as WinUI's CTextBoxBase::OnTapped does, except for a tap on the TextBox delete
// button or the PasswordBox reveal button (TextBox::ValidateEvent, PasswordBox::ValidateEvent).
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Injected input would take over the machine's pointer
public class Given_TextBox_Tapped
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow("TextBox", PointerDeviceType.Mouse)]
	[DataRow("TextBox", PointerDeviceType.Touch)]
	[DataRow("PasswordBox", PointerDeviceType.Mouse)]
	[DataRow("PasswordBox", PointerDeviceType.Touch)]
	[DataRow("AutoSuggestBox", PointerDeviceType.Mouse)]
	[DataRow("AutoSuggestBox", PointerDeviceType.Touch)]
	[DataRow("NumberBox", PointerDeviceType.Mouse)]
	[DataRow("NumberBox", PointerDeviceType.Touch)]
	[DataRow("RichEditBox", PointerDeviceType.Mouse)]
	[DataRow("RichEditBox", PointerDeviceType.Touch)]
	public async Task When_Tapped_In_Box_Then_Ancestor_Gets_It_Handled(string control, PointerDeviceType type)
	{
		var box = CreateBox(control);
		var ancestor = await LoadInAncestor(box);

		Tap(type, box.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("Tapped:handled", ancestor.Log, "with handledEventsToo");
		Assert.AreEqual(0, ancestor.PlainCount, "without handledEventsToo");
		var focused = FocusManager.GetFocusedElement(box.XamlRoot) as DependencyObject;
		Assert.IsTrue(focused is not null && box.IsAncestorOrSelf(focused), "the tap still focuses the box");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow("TextBox", "HeaderContentPresenter", PointerDeviceType.Mouse)]
	[DataRow("TextBox", "HeaderContentPresenter", PointerDeviceType.Touch)]
	[DataRow("TextBox", "DescriptionPresenter", PointerDeviceType.Mouse)]
	[DataRow("TextBox", "DescriptionPresenter", PointerDeviceType.Touch)]
	[DataRow("PasswordBox", "HeaderContentPresenter", PointerDeviceType.Mouse)]
	[DataRow("PasswordBox", "HeaderContentPresenter", PointerDeviceType.Touch)]
	[DataRow("PasswordBox", "DescriptionPresenter", PointerDeviceType.Mouse)]
	[DataRow("PasswordBox", "DescriptionPresenter", PointerDeviceType.Touch)]
	public async Task When_Tapped_On_Header_Or_Description_Then_Ancestor_Gets_It_Handled(string control, string part, PointerDeviceType type)
	{
		var box = CreateBox(control);
		switch (box)
		{
			case TextBox textBox:
				textBox.Header = "Header";
				textBox.Description = "Description";
				break;
			case PasswordBox passwordBox:
				passwordBox.Header = "Header";
				passwordBox.Description = "Description";
				break;
		}

		var ancestor = await LoadInAncestor(box);
		var target = (FrameworkElement)box.FindName(part);
		Assert.IsNotNull(target, part);

		Tap(type, target.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("Tapped:handled", ancestor.Log, "with handledEventsToo");
		Assert.AreEqual(0, ancestor.PlainCount, "without handledEventsToo");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow("TextBox", PointerDeviceType.Mouse)]
	[DataRow("TextBox", PointerDeviceType.Touch)]
	[DataRow("AutoSuggestBox", PointerDeviceType.Mouse)]
	[DataRow("AutoSuggestBox", PointerDeviceType.Touch)]
	[DataRow("NumberBox", PointerDeviceType.Mouse)]
	[DataRow("NumberBox", PointerDeviceType.Touch)]
	public async Task When_Tapped_On_Delete_Button_Then_Ancestor_Gets_It_Unhandled(string control, PointerDeviceType type)
	{
		var box = CreateBox(control);
		var ancestor = await LoadInAncestor(box);
		var textBox = box as TextBox ?? FindDescendant<TextBox>(box);
		textBox.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var deleteButton = (FrameworkElement)textBox.FindName("DeleteButton");
		Assert.AreEqual(Visibility.Visible, deleteButton.Visibility, "the delete button shows in a focused, non-empty box");

		Tap(type, deleteButton.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("", textBox.Text, "the delete button still clears the text");
		Assert.AreEqual("Tapped", ancestor.Log, "with handledEventsToo");
		Assert.AreEqual(1, ancestor.PlainCount, "without handledEventsToo");
		Assert.IsTrue(deleteButton.IsAncestorOrSelf(ancestor.LastSource), "the tap's source is in the delete button");
	}

	// The box's own handling runs before the app's handlers on the box (as WinUI's CEventManager::Raise runs the
	// control's virtual first), so a plain Tapped handler on the box itself no longer runs.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow("TextBox", PointerDeviceType.Mouse)]
	[DataRow("TextBox", PointerDeviceType.Touch)]
	[DataRow("PasswordBox", PointerDeviceType.Mouse)]
	[DataRow("PasswordBox", PointerDeviceType.Touch)]
	public async Task When_Tapped_In_Box_Then_Own_Plain_Handler_Not_Called(string control, PointerDeviceType type)
	{
		var box = CreateBox(control);
		var plain = 0;
		var withHandled = new List<string>();
		box.Tapped += (_, _) => plain++;
		box.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => withHandled.Add(e.Handled ? "Tapped:handled" : "Tapped")), handledEventsToo: true);
		await LoadInAncestor(box);

		Tap(type, box.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, plain, "the box's own Tapped += handler");
		Assert.AreEqual("Tapped:handled", string.Join(" ", withHandled), "the box's own handledEventsToo handler");
	}

	// The second press's Tapped at the ancestor is #27502's subject (fixed by #27515), so this checks the first only.
	[TestMethod]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Double_Tapped_In_Box_Then_Ancestor_Gets_First_Tapped_Handled(PointerDeviceType type)
	{
		var box = CreateBox("TextBox");
		var ancestor = await LoadInAncestor(box);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(box.GetAbsoluteCenter());
			pointer.Tap(box.GetAbsoluteCenter());
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(ancestor.Entries.Count > 0, "the ancestor gets the tap");
		Assert.AreEqual("Tapped:handled", ancestor.Entries[0], $"first Tapped, with handledEventsToo (log: {ancestor.Log})");
		Assert.IsTrue(ancestor.PlainCount <= 1, $"without handledEventsToo: {ancestor.PlainCount}");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Tapped_On_Reveal_Button_Then_Ancestor_Gets_It_Unhandled(PointerDeviceType type)
	{
		var box = new PasswordBox { Password = "Hello", Width = 200, IsPasswordRevealButtonEnabled = true };
		var ancestor = await LoadInAncestor(box);
		box.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var revealButton = (FrameworkElement)box.FindName("RevealButton");
		Assert.AreEqual(Visibility.Visible, revealButton.Visibility, "the reveal button shows in a focused box");

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Press(revealButton.GetAbsoluteCenter());
			await TestServices.WindowHelper.WaitForIdle();
#if HAS_UNO
			Assert.AreEqual("Hello", box.Core.TextBoxView.DisplayBlock.Text, "pressing the reveal button still shows the password");
#endif
			pointer.Release();
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual("Hello", box.Password);
		Assert.AreEqual("Tapped", ancestor.Log, "with handledEventsToo");
		Assert.AreEqual(1, ancestor.PlainCount, "without handledEventsToo");
		Assert.IsTrue(revealButton.IsAncestorOrSelf(ancestor.LastSource), "the tap's source is in the reveal button");
	}

	// Taps, double-clicks, triple-clicks and right-clicks keep doing what they did before the boxes handled Tapped.
	[TestMethod]
	public async Task When_Clicked_Then_Caret_Selection_And_Context_Flyout_Unchanged()
	{
		var box = new TextBox { Text = "Hello world", Width = 150 };
		var ancestor = await LoadInAncestor(box);
		var bounds = box.GetAbsoluteBounds();

		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// Past the end of the text: the caret goes to the end.
			mouse.Press(new Point(bounds.Right - 8, bounds.Top + bounds.Height / 2));
			mouse.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(FocusState.Pointer, box.FocusState);
			Assert.AreEqual(box.Text.Length, box.SelectionStart, "caret placed at the click");
			Assert.AreEqual(0, box.SelectionLength);

			await Task.Delay(600); // out of the multi-click time

			mouse.MoveTo(box.GetAbsoluteCenter());
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(6, box.SelectionStart, "double-click selects the word");
			Assert.AreEqual(5, box.SelectionLength, "double-click selects the word");

			mouse.Press();
			mouse.Release();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, box.SelectionStart, "triple-click selects the line");
			Assert.AreEqual(box.Text.Length, box.SelectionLength, "triple-click selects the line");

			await Task.Delay(600);

			mouse.PressRight(box.GetAbsoluteCenter());
			mouse.ReleaseRight();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsTrue(box.ContextFlyout.IsOpen, "right-click opens the context flyout");
		}
		finally
		{
			box.ContextFlyout?.Hide();
			await TestServices.WindowHelper.WaitForIdle();
		}
	}

	// ListViewBaseItem::OnPointerReleased (ListViewBaseItem_Partial.cpp) selects only on an unhandled release, and the
	// box handles the release: a tap in a box doesn't select the item, before and after the box handles Tapped.
	[TestMethod]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Tapped_In_Box_In_ListViewItem_Then_Item_Not_Selected(PointerDeviceType type)
	{
		var box = new TextBox { Text = "Hello", Width = 200 };
		var list = new ListView { ItemsSource = new object[] { box, "Two" }, Width = 300, Height = 200 };
		await UITestHelper.Load(list);

		Tap(type, box.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(-1, list.SelectedIndex);
		Assert.AreEqual(FocusState.Pointer, box.FocusState);
	}

	// The box handles the press, so the button is never pressed and doesn't click, before and after the box handles Tapped.
	[TestMethod]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Tapped_In_Box_In_Button_Then_Button_Not_Clicked(PointerDeviceType type)
	{
		var box = new TextBox { Text = "Hello", Width = 200 };
		var button = new Button { Content = box, Padding = new Thickness(20) };
		var clicks = 0;
		button.Click += (_, _) => clicks++;
		await UITestHelper.Load(button);

		Tap(type, box.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, clicks);
		Assert.AreEqual(FocusState.Pointer, box.FocusState);
	}

	// ItemContainer::OnTapped (ItemContainer.cpp) invokes the item only for an unhandled tap, and ItemsView raises
	// ItemInvoked from it (for a tap, only without selection: ItemsView::CanRaiseItemInvoked).
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27530")]
	[DataRow(PointerDeviceType.Mouse)]
	[DataRow(PointerDeviceType.Touch)]
	public async Task When_Tapped_In_Box_In_ItemsView_Then_Item_Not_Invoked(PointerDeviceType type)
	{
		var itemsView = new ItemsView
		{
			IsItemInvokedEnabled = true,
			SelectionMode = ItemsViewSelectionMode.None,
			ItemsSource = new[] { "Hello" },
			ItemTemplate = (DataTemplate)XamlReader.Load(
				@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
					<ItemContainer>
						<TextBox Text='{Binding}' Width='200' Margin='20' />
					</ItemContainer>
				</DataTemplate>"),
			Width = 300,
			Height = 200,
		};
		var invoked = 0;
		itemsView.ItemInvoked += (_, _) => invoked++;
		await UITestHelper.Load(itemsView);
		var box = FindDescendant<TextBox>(itemsView);
		Assert.IsNotNull(box);

		Tap(type, box.GetAbsoluteCenter());
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(0, invoked);
		Assert.AreEqual(FocusState.Pointer, box.FocusState);
	}

	private static Control CreateBox(string control)
	{
		Control box = control switch
		{
			"TextBox" => new TextBox { Text = "Hello" },
			"PasswordBox" => new PasswordBox { Password = "Hello" },
			"AutoSuggestBox" => new AutoSuggestBox { Text = "Hello" },
			"NumberBox" => new NumberBox { Value = 1 },
			"RichEditBox" => new RichEditBox(),
			_ => throw new ArgumentOutOfRangeException(nameof(control)),
		};
		box.Width = 200;
		return box;
	}

	private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match || (match = FindDescendant<T>(child)) is not null)
			{
				return match;
			}
		}

		return null;
	}

	private static void Tap(PointerDeviceType type, Point point)
	{
		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		var pointer = injector.GetPointer(type);
		using (pointer as IDisposable)
		{
			pointer.Tap(point);
		}
	}

	private static async Task<AncestorLog> LoadInAncestor(Control box)
	{
		var ancestor = new Border
		{
			Child = box,
			Padding = new Thickness(20),
			Background = new SolidColorBrush(Microsoft.UI.Colors.LightGray),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		var log = new AncestorLog();
		ancestor.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) =>
		{
			log.Entries.Add(e.Handled ? "Tapped:handled" : "Tapped");
			log.LastSource = e.OriginalSource as DependencyObject;
		}), handledEventsToo: true);
		ancestor.Tapped += (_, _) => log.PlainCount++;

		await UITestHelper.Load(ancestor);
		return log;
	}

	private sealed class AncestorLog
	{
		public List<string> Entries { get; } = new();

		public string Log => string.Join(" ", Entries);

		public int PlainCount { get; set; }

		public DependencyObject LastSource { get; set; }
	}
}

file static class TappedTestExtensions
{
	public static bool IsAncestorOrSelf(this DependencyObject ancestor, DependencyObject element)
	{
		for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
		{
			if (current == ancestor)
			{
				return true;
			}
		}

		return false;
	}
}
