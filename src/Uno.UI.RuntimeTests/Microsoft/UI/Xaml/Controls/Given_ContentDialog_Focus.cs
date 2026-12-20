using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
#if HAS_UNO
using Uno.UI.DevTools.Input;
using NativeWindowWrapperBase = Uno.UI.Xaml.Controls.NativeWindowWrapperBase;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// Where focus goes when a ContentDialog closes.
	[TestClass]
	[RunsOnUIThread]
	public class Given_ContentDialog_Focus
	{
		private readonly List<ContentDialog> _dialogs = new();
		private readonly List<Popup> _popups = new();
		private readonly List<Task> _showTasks = new();
		private Button _first;
		private Button _opener;
		private Button _last;
		private StackPanel _page;

		[TestCleanup]
		public async Task Cleanup()
		{
			foreach (var dialog in _dialogs)
			{
				dialog.Hide();
			}

			foreach (var popup in _popups)
			{
				popup.IsOpen = false;
			}

			// WinUI refuses the next test's dialog until this one has closed.
			await TestServices.WindowHelper.WaitFor(() => _showTasks.All(t => t.IsCompleted));
			_dialogs.Clear();
			_popups.Clear();
			_showTasks.Clear();
			await TestServices.WindowHelper.WaitForIdle();
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow("PrimaryButton")]
		[DataRow("CloseButton")]
		public async Task When_Closed_By_A_Button(string button)
		{
			await LoadPage();
			var dialog = NewDialog();
			var showTask = await Show(dialog);

			Click(dialog, button);

			await WaitForClosed(showTask);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow("Popup")]
		[DataRow("LightDismissPopup")]
		[DataRow("Flyout")]
		public async Task When_Opener_Is_In_A_Popup_Or_Flyout(string host)
		{
			await LoadPage();
			var inner = new Button { Content = "InnerOpener" };
			var panel = new StackPanel { Children = { new Button { Content = "InnerFirst" }, inner } };
			var flyout = new Flyout();
			Popup popup = null;
			if (host == "Flyout")
			{
				flyout.Content = panel;
				flyout.ShowAt(_opener);
			}
			else
			{
				popup = OpenPopup(panel, isLightDismissEnabled: host == "LightDismissPopup");
			}

			try
			{
				await TestServices.WindowHelper.WaitForLoaded(inner);
				await FocusAndWait(inner);

				await ShowAndHide(NewDialog());

				AssertFocused(inner);
				Assert.IsTrue(popup?.IsOpen ?? flyout.IsOpen);
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow("removed")]
		[DataRow("disabled")]
		[DataRow("collapsed")]
		public async Task When_Opener_Can_No_Longer_Take_Focus(string change)
		{
			await LoadPage();
			var dialog = NewDialog();
			var showTask = await Show(dialog);
			switch (change)
			{
				case "removed":
					_page.Children.Remove(_opener);
					break;
				case "disabled":
					_opener.IsEnabled = false;
					break;
				default:
					_opener.Visibility = Visibility.Collapsed;
					break;
			}

			await TestServices.WindowHelper.WaitForIdle();
			dialog.Hide();

			await WaitForClosed(showTask);
			AssertFocused(_first);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Opener_Is_A_TextBox_Keeps_Its_Selection()
		{
			await LoadPage();
			var textBox = new TextBox { Text = "hello world" };
			_page.Children.Add(textBox);
			await TestServices.WindowHelper.WaitForLoaded(textBox);
			await FocusAndWait(textBox);
			textBox.Select(2, 3);
			await TestServices.WindowHelper.WaitForIdle();

			await ShowAndHide(NewDialog());

			AssertFocused(textBox);
			Assert.AreEqual(2, textBox.SelectionStart);
			Assert.AreEqual(3, textBox.SelectionLength);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Opener_Is_A_Hyperlink()
		{
			await LoadPage();
			var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
			var text = new TextBlock { Inlines = { link } };
			_page.Children.Add(text);
			await TestServices.WindowHelper.WaitForLoaded(text);
			Assert.IsTrue(link.Focus(FocusState.Programmatic));
			await TestServices.WindowHelper.WaitForIdle();
			AssertFocused(link);

			await ShowAndHide(NewDialog());

			AssertFocused(link);
		}

		// The dialog gives focus back when it starts to close, so only a Focus() call made after that decides.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow("while open", false)]
		[DataRow("PrimaryButtonClick", false)]
		[DataRow("Closing", false)]
		[DataRow("Closed", true)]
		[DataRow("after ShowAsync", true)]
		public async Task When_App_Moves_Focus(string when, bool isKept)
		{
			await LoadPage();
			var dialog = NewDialog();
			dialog.PrimaryButtonClick += (s, e) => MoveFocusIf("PrimaryButtonClick");
			dialog.Closing += (s, e) => MoveFocusIf("Closing");
			dialog.Closed += (s, e) => MoveFocusIf("Closed");
			var showTask = await Show(dialog);
			MoveFocusIf("while open");
			await TestServices.WindowHelper.WaitForIdle();

			Click(dialog, "PrimaryButton");

			await TestServices.WindowHelper.WaitFor(() => showTask.IsCompleted, message: "ShowAsync never completed");
			MoveFocusIf("after ShowAsync");
			await TestServices.WindowHelper.WaitForIdle();
			AssertFocused(isKept ? _last : _opener);

			void MoveFocusIf(string now)
			{
				if (now == when)
				{
					_last.Focus(FocusState.Programmatic);
				}
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_App_Moves_Focus_Right_After_ShowAsync()
		{
			await LoadPage();
			var dialog = NewDialog();
			var showing = Show(dialog);
			_last.Focus(FocusState.Programmatic);
			var showTask = await showing;

			dialog.Hide();

			await WaitForClosed(showTask);
			AssertFocused(_last);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Hidden_In_The_Same_Tick_As_Shown(bool moveFocus)
		{
			await LoadPage();
			var dialog = NewDialog();
			var showTask = StartShowing(dialog);
			if (moveFocus)
			{
				_last.Focus(FocusState.Programmatic);
			}

			dialog.Hide();

			await WaitForClosed(showTask);
			AssertFocused(moveFocus ? _last : _opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Another_Dialog_Is_Shown_After_Closing(bool fromClosed)
		{
			await LoadPage();
			var first = NewDialog("First dialog");
			var second = NewDialog("Second dialog");
			Task<Task<ContentDialogResult>> showingSecond = null;
			first.Closed += (s, e) =>
			{
				if (fromClosed)
				{
					showingSecond = Show(second);
				}
			};
			var firstTask = await Show(first);
			first.Hide();
			await TestServices.WindowHelper.WaitFor(() => firstTask.IsCompleted, message: "ShowAsync never completed");
			showingSecond ??= Show(second);
			var secondTask = await showingSecond;

			second.Hide();

			await WaitForClosed(secondTask);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Closing_Cancelled_Then_Closed_And_Shown_Again()
		{
			await LoadPage();
			var dialog = NewDialog();
			var cancel = true;
			dialog.Closing += (s, e) => e.Cancel = cancel;
			var showTask = await Show(dialog);

			dialog.Hide();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(showTask.IsCompleted);
			AssertFocused(dialog.Content);

			cancel = false;
			dialog.Hide();
			await WaitForClosed(showTask);
			AssertFocused(_opener);

			// Each show saves its own element.
			await FocusAndWait(_last);
			await ShowAndHide(dialog);
			AssertFocused(_last);
		}

#if HAS_UNO
		// On WinUI, Opened is raised before the content loads.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_App_Focuses_The_Dialog_Before_Opened()
		{
			await LoadPage();
			var dialog = NewDialog();
			var content = (Control)dialog.Content;
			var isOpened = false;
			var isOpenedAtFocus = (bool?)null;
			dialog.Opened += (s, e) => isOpened = true;
			content.Loaded += (s, e) =>
			{
				isOpenedAtFocus ??= isOpened;
				content.Focus(FocusState.Programmatic);
			};
			var showTask = await Show(dialog);
			Assert.IsFalse(isOpenedAtFocus, "Opened was raised before the content loaded.");

			dialog.Hide();

			await WaitForClosed(showTask);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Closed_By_Escape()
		{
			await LoadPage();
			var showTask = await Show(NewDialog());

			await TestServices.KeyboardHelper.Escape();

			await WaitForClosed(showTask);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Opened_And_Closed_By_Pointer(bool touch)
		{
			await LoadPage(focusOpener: false);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			var dialog = NewDialog();
			Task<Task<ContentDialogResult>> showing = null;
			_opener.Click += (s, e) => showing = Show(dialog);

			Tap(_opener);
			await TestServices.WindowHelper.WaitFor(() => showing is not null);
			var showTask = await showing;
			Tap(FindButton(dialog, "CloseButton"));

			await WaitForClosed(showTask);
			AssertFocused(_opener);

			void Tap(FrameworkElement element)
			{
				var center = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
				if (touch)
				{
					using var finger = injector.GetFinger();
					finger.Press(center);
					finger.Release();
				}
				else
				{
					using var mouse = injector.GetMouse();
					mouse.Press(center);
					mouse.Release();
				}
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Nothing_Focused_Before(bool moveFocusInClosing)
		{
			await LoadPage();
			global::Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(_page).ClearFocus();
			AssertFocused(null);
			var dialog = NewDialog();
			dialog.Closing += (s, e) =>
			{
				if (moveFocusInClosing)
				{
					_last.Focus(FocusState.Programmatic);
				}
			};

			await ShowAndHide(dialog);

			AssertFocused(moveFocusInClosing ? _last : _first);
		}

		[TestMethod]
		[RequiresFullWindow]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Islands)] // An island has no window to report a state for.
		public async Task When_Window_Is_Deactivated_While_Open()
		{
			await LoadPage();
			var dialog = NewDialog();
			var showTask = await Show(dialog);
			var nativeWindow = (NativeWindowWrapperBase)_page.XamlRoot.HostWindow.NativeWrapper;
			var initialState = nativeWindow.ActivationState;
			nativeWindow.ActivationState = CoreWindowActivationState.Deactivated;
			try
			{
				await TestServices.WindowHelper.WaitForIdle();
				dialog.Hide();
				await WaitForClosed(showTask);
			}
			finally
			{
				nativeWindow.ActivationState = initialState;
			}

			await TestServices.WindowHelper.WaitForIdle();
			AssertFocused(_opener);
		}

		// WinUI allows one open popup dialog, so the cases with several exist only on Uno.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow("0,1")]
		[DataRow("1,0")]
		[DataRow("0,1,2")]
		[DataRow("2,0,1")]
		[DataRow("2,1,0")]
		[DataRow("all")]
		public async Task When_Dialogs_Close_In_Any_Order(string closeOrder)
		{
			await LoadPage();

			// "all": three dialogs hidden in one tick.
			var hideAll = closeOrder == "all";
			var order = hideAll ? new[] { 0, 1, 2 } : closeOrder.Split(',').Select(int.Parse).ToArray();
			var dialogs = order.Select((_, i) => NewDialog($"Dialog {i}")).ToArray();
			var showTasks = new List<Task<ContentDialogResult>>();
			foreach (var dialog in dialogs)
			{
				showTasks.Add(await Show(dialog));
			}

			var open = dialogs.ToList();
			foreach (var index in order)
			{
				dialogs[index].Hide();
				open.Remove(dialogs[index]);
				if (!hideAll && open.Count > 0)
				{
					await WaitForClosed(showTasks[index]);
					AssertFocused(open[^1].Content);
				}
			}

			foreach (var showTask in showTasks)
			{
				await WaitForClosed(showTask);
			}

			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow("Flyout")]
		[DataRow("Popup")]
		[DataRow("ComboBox")]
		public async Task When_Lower_Dialog_Closes_While_Focus_Is_In_A_Popup_Of_The_Top_One(string kind)
		{
			await LoadPage();
			var lower = NewDialog("Lower");
			var top = NewDialog("Top");
			var comboBox = new ComboBox { ItemsSource = new[] { "One", "Two" }, SelectedIndex = 0 };
			var inPopup = new Button { Content = "InPopup" };
			var flyout = new Flyout { Content = inPopup };
			if (kind == "ComboBox")
			{
				top.Content = comboBox;
			}

			var lowerTask = await Show(lower);
			var topTask = await Show(top);
			try
			{
				Popup popup = null;
				switch (kind)
				{
					case "Flyout":
						flyout.ShowAt((FrameworkElement)top.Content);
						break;
					case "Popup":
						popup = OpenPopup(inPopup);
						break;
					default:
						comboBox.IsDropDownOpen = true;
						break;
				}

				if (kind != "ComboBox")
				{
					await TestServices.WindowHelper.WaitForLoaded(inPopup);
					await FocusAndWait(inPopup);
				}

				await TestServices.WindowHelper.WaitForIdle();
				var focused = FocusManager.GetFocusedElement(_page.XamlRoot);

				lower.Hide();

				await WaitForClosed(lowerTask);
				AssertFocused(focused);
				Assert.IsTrue(kind switch
				{
					"Flyout" => flyout.IsOpen,
					"Popup" => popup.IsOpen,
					_ => comboBox.IsDropDownOpen,
				}, "The popup closed.");

				flyout.Hide();
				comboBox.IsDropDownOpen = false;
				if (popup is not null)
				{
					popup.IsOpen = false;
				}

				await TestServices.WindowHelper.WaitForIdle();
				top.Hide();
				await WaitForClosed(topTask);
				AssertFocused(_opener);
			}
			finally
			{
				flyout.Hide();
				comboBox.IsDropDownOpen = false;
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Lower_Dialog_Closes_While_Focus_Is_On_The_Page()
		{
			await LoadPage();
			var lower = NewDialog("Lower");
			var top = NewDialog("Top");
			var lowerTask = await Show(lower);
			await Show(top);
			await FocusAndWait(_last);

			lower.Hide();

			await WaitForClosed(lowerTask);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_A_Dialog_Shows_Another_And_Closes(bool fromButtonClick)
		{
			await LoadPage();
			var first = NewDialog("First dialog");
			var second = NewDialog("Second dialog");
			Task<Task<ContentDialogResult>> showingSecond = null;
			var firstTask = await Show(first);
			if (fromButtonClick)
			{
				first.PrimaryButtonClick += (s, e) => showingSecond = Show(second);
				Click(first, "PrimaryButton");
			}
			else
			{
				showingSecond = Show(second);
				first.Hide();
			}

			await WaitForClosed(firstTask);
			var secondTask = await showingSecond;
			AssertFocused(second.Content);
			second.Hide();

			await WaitForClosed(secondTask);
			AssertFocused(_opener);
		}

		// The second show of the outer dialog is recorded as opened from the inner one, which was opened from that same dialog.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_Again_From_A_Dialog_It_Opened()
		{
			await LoadPage();
			var outer = NewDialog("Outer");
			var inner = NewDialog("Inner");
			var outerTask = await Show(outer);
			var innerTask = await Show(inner);
			outer.Hide();
			await WaitForClosed(outerTask);
			AssertFocused(inner.Content);

			var outerTask2 = await Show(outer);
			inner.Hide();
			await WaitForClosed(innerTask);
			AssertFocused(outer.Content);

			outer.Hide();

			await WaitForClosed(outerTask2);
			AssertFocused(_opener);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Top_Dialog_Closes_And_The_Element_Below_Cannot_Take_Focus()
		{
			await LoadPage();
			var lower = NewDialog("Lower");
			var top = NewDialog("Top");
			var lowerTask = await Show(lower);
			var topTask = await Show(top);
			((Control)lower.Content).IsEnabled = false;

			top.Hide();

			await WaitForClosed(topTask);
			Assert.AreNotSame(_opener, FocusManager.GetFocusedElement(_page.XamlRoot), "Focus went behind the dialog that is still open.");
			Assert.IsFalse(lowerTask.IsCompleted);
		}
#endif

		private async Task LoadPage(bool focusOpener = true)
		{
			_first = new Button { Content = "First" };
			_opener = new Button { Content = "Opener" };
			_last = new Button { Content = "Last" };
			_page = new StackPanel { Children = { _first, _opener, _last } };
			TestServices.WindowHelper.WindowContent = _page;
			await TestServices.WindowHelper.WaitForLoaded(_page);
			if (focusOpener)
			{
				await FocusAndWait(_opener);
			}
		}

		private async Task FocusAndWait(Control control)
		{
			control.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(_page.XamlRoot), control), message: $"{Describe(control)} didn't get focus.");
		}

		private ContentDialog NewDialog(string title = "Dialog title")
		{
			var dialog = new ContentDialog
			{
				Title = title,
				Content = new Button { Content = $"In {title}" },
				PrimaryButtonText = "OK",
				CloseButtonText = "Close",
				XamlRoot = _page.XamlRoot,
			};
			_dialogs.Add(dialog);
			return dialog;
		}

		private Popup OpenPopup(UIElement child, bool isLightDismissEnabled = false)
		{
			var popup = new Popup { Child = child, IsLightDismissEnabled = isLightDismissEnabled, XamlRoot = _page.XamlRoot };
			_popups.Add(popup);
			popup.IsOpen = true;
			return popup;
		}

		private Task<ContentDialogResult> StartShowing(ContentDialog dialog)
		{
			var showTask = dialog.ShowAsync().AsTask();
			_showTasks.Add(showTask);
			return showTask;
		}

		private async Task<Task<ContentDialogResult>> Show(ContentDialog dialog)
		{
			var opened = false;
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => opened = true;
			dialog.Opened += OnOpened;
			var showTask = StartShowing(dialog);

			// WinUI moves focus into the dialog after it raises Opened.
			await TestServices.WindowHelper.WaitFor(
				() => showTask.IsCompleted || (opened && ReferenceEquals(FocusManager.GetFocusedElement(_page.XamlRoot), dialog.Content)),
				message: "The dialog never opened with focus in it.");
			dialog.Opened -= OnOpened;
			Assert.IsFalse(showTask.IsCompleted, showTask.Exception?.ToString());
			await TestServices.WindowHelper.WaitForIdle();
			return showTask;
		}

		private async Task ShowAndHide(ContentDialog dialog)
		{
			var showTask = await Show(dialog);
			dialog.Hide();
			await WaitForClosed(showTask);
		}

		private static async Task WaitForClosed(Task<ContentDialogResult> showTask)
		{
			await TestServices.WindowHelper.WaitFor(() => showTask.IsCompleted, timeoutMS: 3000, message: "ShowAsync never completed");
			await showTask;
			await TestServices.WindowHelper.WaitForIdle();
		}

		private static void Click(ContentDialog dialog, string name)
			=> ((IInvokeProvider)new ButtonAutomationPeer(FindButton(dialog, name))).Invoke();

		private static Button FindButton(ContentDialog dialog, string name)
			=> VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot)
				.Select(p => p.Child)
				.Prepend(dialog)
				.Select(root => FindDescendant(root, name))
				.First(b => b is not null);

		private static Button FindDescendant(DependencyObject root, string name)
		{
			if (root is null or Button)
			{
				return root is Button button && button.Name == name ? button : null;
			}

			return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(root))
				.Select(i => FindDescendant(VisualTreeHelper.GetChild(root, i), name))
				.FirstOrDefault(b => b is not null);
		}

		private void AssertFocused(object expected)
		{
			var focused = FocusManager.GetFocusedElement(_page.XamlRoot);
			Assert.IsTrue(ReferenceEquals(expected, focused), $"Expected focus on {Describe(expected)}, but it is on {Describe(focused)}.");
		}

		private static string Describe(object element)
			=> element switch
			{
				null => "nothing",
				ContentControl { Content: string text } => text,
				_ => element.GetType().Name,
			};
	}
}
