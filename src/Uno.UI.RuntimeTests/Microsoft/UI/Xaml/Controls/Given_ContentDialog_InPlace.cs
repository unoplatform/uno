using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
#if HAS_UNO
using Uno.UI.DevTools.Input;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_ContentDialog_InPlace
	{
		private readonly List<ContentDialog> _dialogs = new();
		private readonly List<Popup> _popups = new();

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

			_dialogs.Clear();
			_popups.Clear();
			await TestServices.WindowHelper.WaitForIdle();
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Not_Shown_Takes_No_Space()
		{
			var (_, host, dialog, _) = await SetupPage();

			Assert.AreEqual(0, dialog.ActualWidth);
			Assert.AreEqual(0, dialog.ActualHeight);
			Assert.AreEqual(Visibility.Collapsed, dialog.LayoutRoot.Visibility);
			Assert.AreSame(host, VisualTreeHelper.GetParent(dialog));
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Shown_Stays_In_Its_Parent(bool defaultStyle)
		{
			var (page, host, dialog, _) = await SetupPage(defaultStyle: defaultStyle);

			var showTask = await ShowAndWaitOpened(dialog);

			Assert.AreSame(host, dialog.Parent);
			Assert.AreSame(host, VisualTreeHelper.GetParent(dialog));
			Assert.IsTrue(host.Children.Contains(dialog));
			Assert.AreEqual(0, VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot).Count);

			Assert.AreEqual(host.ActualWidth, dialog.ActualWidth);
			Assert.AreEqual(host.ActualHeight, dialog.ActualHeight);
			AssertCenteredIn(dialog.BackgroundElement, host);

			Assert.AreEqual("DialogShowing", GetDialogShowingState(dialog));
			Assert.AreEqual(KeyboardNavigationMode.Cycle, dialog.BackgroundElement.TabFocusNavigation);

			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));

			Assert.AreSame(host, VisualTreeHelper.GetParent(dialog));
			Assert.AreEqual("DialogHidden", GetDialogShowingState(dialog));
			await TestServices.WindowHelper.WaitFor(() => dialog.LayoutRoot.Visibility == Visibility.Collapsed);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_FullSizeDesired(bool defaultStyle)
		{
			var (_, host, dialog, _) = await SetupPage(hostHeight: 600, defaultStyle: defaultStyle);
			dialog.FullSizeDesired = true;

			await ShowAndWaitOpened(dialog);

			Assert.AreEqual(host.ActualHeight, dialog.BackgroundElement.ActualHeight, 1);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Hidden_Events_Follow_The_Transitions()
		{
			var (page, _, dialog, before) = await SetupPage();
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closing += (s, e) => events.Add("Closing");
			dialog.Closed += (s, e) => events.Add("Closed:" + e.Result);

			var showTask = await ShowAndWaitOpened(dialog);
			CollectionAssert.AreEqual(new[] { "Opened" }, events);

			dialog.Hide();

			// Closing is raised by Hide; Closed waits for the hide transition. Focus is back at once.
			CollectionAssert.AreEqual(new[] { "Opened", "Closing" }, events);
			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			CollectionAssert.AreEqual(new[] { "Opened", "Closing", "Closed:None" }, events);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Shown_Focus_Moves_In_And_Tab_Stays_Inside(bool defaultStyle)
		{
			var (page, _, dialog, before) = await SetupPage(defaultStyle: defaultStyle);

			var showTask = await ShowAndWaitOpened(dialog);
			Assert.AreSame(dialog.Content, FocusManager.GetFocusedElement(page.XamlRoot));

			var visited = new List<string>();
			for (var i = 0; i < 6; i++)
			{
				FocusManager.TryMoveFocus(FocusNavigationDirection.Next, new FindNextElementOptions { SearchRoot = page.XamlRoot.Content });
				await TestServices.WindowHelper.WaitForIdle();
				visited.Add(Describe(FocusManager.GetFocusedElement(page.XamlRoot)));
			}

			CollectionAssert.AreEqual(
				new[] { "PrimaryButton", "CloseButton", "Inside", "PrimaryButton", "CloseButton", "Inside" },
				visited,
				string.Join(" -> ", visited));

			dialog.Hide();
			await WaitForResult(showTask);
			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Closing_Cancelled_Then_Hidden_And_Shown_Again()
		{
			var (_, host, dialog, _) = await SetupPage();
			var cancel = true;
			var closedCount = 0;
			dialog.Closing += (s, e) => e.Cancel = cancel;
			dialog.Closed += (s, e) => closedCount++;

			var showTask = await ShowAndWaitOpened(dialog);

			dialog.Hide();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(showTask.IsCompleted);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(dialog));
			Assert.AreEqual(0, closedCount);

			cancel = false;
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			Assert.AreEqual(1, closedCount);

			var reshowTask = await ShowAndWaitOpened(dialog);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(dialog));
			Assert.AreEqual(host.ActualWidth, dialog.LayoutRoot.ActualWidth);
			AssertCenteredIn(dialog.BackgroundElement, host);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(reshowTask));
			Assert.AreEqual(2, closedCount);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Hidden_In_The_Same_Tick_As_Shown()
		{
			var (_, _, dialog, _) = await SetupPage();
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closing += (s, e) => events.Add("Closing");
			dialog.Closed += (s, e) => events.Add("Closed");

			var showTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			dialog.Hide();

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			await Task.Delay(500);
			await TestServices.WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(new[] { "Closing", "Closed" }, events, string.Join(", ", events));
			Assert.AreEqual(Visibility.Collapsed, dialog.LayoutRoot.Visibility);
		}

		// Hiding while the show transition runs must leave nothing behind for the next show.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(0)]
		[DataRow(60)]
		public async Task When_Hidden_During_The_Show_Transition_Then_Shown_Again(int delay)
		{
			var (_, _, dialog, _) = await SetupPage();
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closing += (s, e) => events.Add("Closing");
			dialog.Closed += (s, e) => events.Add("Closed");

			for (var i = 0; i < 2; i++)
			{
				events.Clear();
				var interrupted = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
				if (delay > 0)
				{
					await Task.Delay(delay);
				}

				dialog.Hide();
				await WaitForResult(interrupted);
				await TestServices.WindowHelper.WaitForIdle();
				events.Remove("Opened"); // A slow machine can finish the transition within the delay.
				CollectionAssert.AreEqual(new[] { "Closing", "Closed" }, events, $"interrupted show {i}: {string.Join(", ", events)}");

				events.Clear();
				var showTask = await ShowAndWaitOpened(dialog);
				await Task.Delay(500);
				CollectionAssert.AreEqual(new[] { "Opened" }, events, $"show {i}: {string.Join(", ", events)}");
				dialog.Hide();
				await WaitForResult(showTask);
				CollectionAssert.AreEqual(new[] { "Opened", "Closing", "Closed" }, events, $"show {i}: {string.Join(", ", events)}");
			}
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Focus_Moved_Right_After_ShowAsync_It_Goes_Back_There()
		{
			var (page, _, dialog, _) = await SetupPage();
			var other = new Button { Content = "Later", VerticalAlignment = VerticalAlignment.Bottom };
			page.Children.Add(other);
			await TestServices.WindowHelper.WaitForLoaded(other);

			var showing = ShowAndWaitOpened(dialog);
			other.Focus(FocusState.Programmatic);
			var showTask = await showing;
			Assert.AreSame(dialog.Content, FocusManager.GetFocusedElement(page.XamlRoot));

			dialog.Hide();
			await WaitForResult(showTask);
			Assert.AreSame(other, FocusManager.GetFocusedElement(page.XamlRoot));
		}

		// The inner dialog leaves the tree with the outer one and closes a tick later, so it must not take focus back then.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(null)]
		[DataRow("Closed")]
		[DataRow("after ShowAsync")]
		public async Task When_The_Popup_Dialog_Around_It_Closes_First(string appMovesFocus)
		{
			var (page, _, _, before) = await SetupPage();
			var other = (Button)((StackPanel)page.Children[0]).Children[0];
			var inner = NewDialog("InsideInner");
			var outer = NewDialog(null);
			outer.Content = new Grid { Width = 300, Height = 250, Children = { inner } };
			outer.XamlRoot = page.XamlRoot;
			if (appMovesFocus == "Closed")
			{
				outer.Closed += (s, e) => other.Focus(FocusState.Programmatic);
			}

			var outerTask = outer.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => inner.LayoutRoot is not null);
			await TestServices.WindowHelper.WaitForIdle();
			var innerTask = await ShowAndWaitOpened(inner);
			Assert.AreSame(inner.Content, FocusManager.GetFocusedElement(page.XamlRoot));

			outer.Hide();

			await WaitForResult(outerTask);
			if (appMovesFocus == "after ShowAsync")
			{
				other.Focus(FocusState.Programmatic);
			}

			await TestServices.WindowHelper.WaitForIdle();
#if HAS_UNO // On WinUI, ShowAsync never completes when the dialog leaves the tree.
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(innerTask));
			await TestServices.WindowHelper.WaitForIdle();
#endif
			var focused = FocusManager.GetFocusedElement(page.XamlRoot);
			Assert.AreSame(appMovesFocus is null ? before : other, focused, Describe(focused));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_With_A_Popup_Dialog()
		{
			var (page, host, inPlace, _) = await SetupPage();
			var popupDialog = NewDialog("InsidePopup");
			popupDialog.XamlRoot = page.XamlRoot;

			// A popup dialog first, then an in-place one.
			var popupTask = popupDialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => IsInOpenPopup(popupDialog));
			var inPlaceTask = await ShowAndWaitOpened(inPlace);
			Assert.AreSame(host, inPlace.Parent);
			Assert.IsTrue(IsInOpenPopup(popupDialog));

			inPlace.Hide();
			popupDialog.Hide();
			await WaitForResult(inPlaceTask);
			await WaitForResult(popupTask);

			// Then the other way round.
			inPlaceTask = await ShowAndWaitOpened(inPlace);
			popupTask = popupDialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => IsInOpenPopup(popupDialog));
			Assert.AreSame(host, inPlace.Parent);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(inPlace));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Not_In_The_Tree_Falls_Back_To_Popup()
		{
			var (page, _, _, _) = await SetupPage();
			var dialog = NewDialog("Inside");
			dialog.XamlRoot = page.XamlRoot;

			var showTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			await TestServices.WindowHelper.WaitFor(() => dialog.BackgroundElement is { ActualHeight: > 0 });

			Assert.IsInstanceOfType(dialog.Parent, typeof(Popup));

			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_In_Two_Parents()
		{
			var page = new Grid { Width = 640, Height = 480 };
			var hostA = new Grid { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Left };
			var hostB = new Grid { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Right };
			var a = NewDialog("InsideA");
			var b = NewDialog("InsideB");
			hostA.Children.Add(a);
			hostB.Children.Add(b);
			page.Children.Add(hostA);
			page.Children.Add(hostB);
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);

			await ShowAndWaitOpened(a);
			await ShowAndWaitOpened(b);

			Assert.AreSame(hostA, a.Parent);
			Assert.AreSame(hostB, b.Parent);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(a));
			Assert.AreEqual("DialogShowing", GetDialogShowingState(b));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Hidden_Twice_During_The_Hide_Transition()
		{
			var (_, _, dialog, _) = await SetupPage();
			var closing = 0;
			var closed = 0;
			var primaryClicks = 0;
			dialog.Closing += (s, e) => closing++;
			dialog.Closed += (s, e) => closed++;
			dialog.PrimaryButtonClick += (s, e) => primaryClicks++;

			var showTask = await ShowAndWaitOpened(dialog);

			// While the hide transition plays, a second hide and a button click do nothing.
			dialog.Hide();
			dialog.Hide();
			((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(dialog.PrimaryButton)).Invoke();

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(1, closing);
			Assert.AreEqual(1, closed);
			Assert.AreEqual(0, primaryClicks);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Moved_To_Another_Parent_In_One_Go_Stays_Open()
		{
			var (page, host, dialog, _) = await SetupPage();
			var otherHost = new Grid { Width = 300, Height = 240, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
			page.Children.Add(otherHost);
			await TestServices.WindowHelper.WaitForLoaded(otherHost);

			var showTask = await ShowAndWaitOpened(dialog);
			host.Children.Remove(dialog);
			otherHost.Children.Add(dialog);
			await TestServices.WindowHelper.WaitFor(() => dialog.ActualWidth == 300);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsFalse(showTask.IsCompleted);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(dialog));

			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
		}

		// A dialog with the default style (not a subclass on the older Generic.xaml style) draws no smoke in place.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Default_Style_Shown_In_Place_Then_In_A_Popup()
		{
			var dialog = new ContentDialog { Title = "Dialog title", Content = new Button { Content = "Inside" }, PrimaryButtonText = "OK", CloseButtonText = "Close" };
			_dialogs.Add(dialog);
			var host = new Grid { Width = 480, Height = 360, Children = { dialog } };
			var page = new Grid { Children = { host } };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is not null);

			var showTask = await ShowAndWaitOpened(dialog);
			Assert.AreEqual(host.ActualWidth, dialog.ActualWidth);
			Assert.AreEqual(host.ActualHeight, dialog.ActualHeight);
			AssertNoSmokeInPlace(dialog);

			dialog.Hide();
			await WaitForResult(showTask);
			host.Children.Remove(dialog);
			dialog.XamlRoot = page.XamlRoot;
			var popupTask = dialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => IsInOpenPopup(dialog) && FindByName(dialog, "BackgroundElement") is FrameworkElement { ActualHeight: > 0 });
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(page.XamlRoot.Size.Width, dialog.ActualWidth, 1);
			Assert.AreEqual(page.XamlRoot.Size.Height, dialog.ActualHeight, 1);
#if HAS_UNO
			// Uno draws the popup's smoke with the template's smoke layer.
			var smoke = (FrameworkElement)FindByName(dialog, "SmokeLayerBackground");
			Assert.AreEqual(Visibility.Visible, smoke.Visibility);
			Assert.AreEqual(page.XamlRoot.Size.Width, smoke.ActualWidth, 1);
			Assert.AreEqual(page.XamlRoot.Size.Height, smoke.ActualHeight, 1);
#endif
			dialog.Hide();
			await WaitForResult(popupTask);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Default_Style_Shown_In_A_Popup_Then_In_Place()
		{
			var page = new Grid();
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			var dialog = new ContentDialog { Title = "Dialog title", Content = new Button { Content = "Inside" }, PrimaryButtonText = "OK", CloseButtonText = "Close", XamlRoot = page.XamlRoot };
			_dialogs.Add(dialog);

			var popupTask = dialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => IsInOpenPopup(dialog) && FindByName(dialog, "BackgroundElement") is FrameworkElement { ActualHeight: > 0 });
			dialog.Hide();
			await WaitForResult(popupTask);

			// The popup placement sets the dialog's Width and Height, as on WinUI.
			dialog.ClearValue(FrameworkElement.WidthProperty);
			dialog.ClearValue(FrameworkElement.HeightProperty);
			var host = new Grid { Width = 300, Height = 240 };
			page.Children.Add(host);
			host.Children.Add(dialog);
			await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);

			await ShowAndWaitOpened(dialog);
			Assert.AreEqual(300, dialog.ActualWidth);
			Assert.AreEqual(240, dialog.ActualHeight);
			AssertNoSmokeInPlace(dialog);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false, false)]
		[DataRow(false, true)]
		[DataRow(true, false)]
		[DataRow(true, true)]
		public async Task When_Closed_Stays_Closed_After_A_Theme_Change_Or_Leaving_The_Tree(bool defaultStyle, bool leaveTree)
		{
			var dialog = defaultStyle ? new ContentDialog() : new MyContentDialog();
			dialog.Title = "Dialog title";
			dialog.Content = new Button { Content = "Inside" };
			dialog.CloseButtonText = "Close";
			_dialogs.Add(dialog);
			var after = new Border { Width = 50, Height = 20 };
			var panel = new StackPanel { Width = 480, Children = { dialog, after } };
			var page = new Grid { Children = { panel } };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is not null);

			var showTask = await ShowAndWaitOpened(dialog);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			await TestServices.WindowHelper.WaitForIdle();

			if (leaveTree)
			{
				page.Children.Remove(panel);
				await TestServices.WindowHelper.WaitForIdle();
				page.Children.Add(panel);
				await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			}
			else
			{
				page.RequestedTheme = page.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
			}

			await Task.Delay(200);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Collapsed, ((UIElement)FindByName(dialog, "LayoutRoot")).Visibility);
			Assert.AreEqual(0, after.TransformToVisual(panel).TransformPoint(default).Y);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow("PrimaryButton", false)]
		[DataRow("SecondaryButton", false)]
		[DataRow("CloseButton", false)]
		[DataRow("PrimaryButton", true)]
		[DataRow("SecondaryButton", true)]
		[DataRow("CloseButton", true)]
		public async Task When_Closed_By_A_Button(string button, bool defaultStyle)
		{
			var (page, _, dialog, before) = await SetupPage(defaultStyle: defaultStyle);
			dialog.SecondaryButtonText = "Two";
			var showTask = await ShowAndWaitOpened(dialog);

			Click(dialog, button);

			var expected = button switch
			{
				"PrimaryButton" => ContentDialogResult.Primary,
				"SecondaryButton" => ContentDialogResult.Secondary,
				_ => ContentDialogResult.None,
			};
			Assert.AreEqual(expected, await WaitForResult(showTask));
			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));
			await TestServices.WindowHelper.WaitFor(() => dialog.LayoutRoot.Visibility == Visibility.Collapsed);
#if HAS_UNO
			// Uno arranges a closed dialog to 0x0 at once; native WinUI still reports its last size here.
			Assert.AreEqual(0, dialog.ActualHeight);
#endif
		}

		// The buttons work however late the template arrives.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow("host collapsed at load")]
		[DataRow("host collapsed at load, shown while collapsed")]
		[DataRow("dialog collapsed at load")]
		[DataRow("template replaced before the show")]
		public async Task When_Button_Clicked_After_A_Late_Template(string kind)
		{
			var dialog = NewDialog("Inside");
			var host = new Grid { Width = 480, Height = 360, Children = { dialog } };
			var page = new Grid { Children = { host } };
			if (kind.StartsWith("host collapsed", StringComparison.Ordinal))
			{
				host.Visibility = Visibility.Collapsed;
			}
			else if (kind == "dialog collapsed at load")
			{
				dialog.Visibility = Visibility.Collapsed;
			}

			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			await TestServices.WindowHelper.WaitForIdle();

			Task<ContentDialogResult> showTask = null;
			if (kind == "host collapsed at load, shown while collapsed")
			{
				showTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
				await TestServices.WindowHelper.WaitForIdle();
			}

			host.Visibility = Visibility.Visible;
			dialog.Visibility = Visibility.Visible;
			await TestServices.WindowHelper.WaitForIdle();
			if (kind == "template replaced before the show")
			{
				await ReplaceTemplate(dialog);
			}

			showTask ??= await ShowAndWaitOpened(dialog);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "PrimaryButton") is FrameworkElement { ActualWidth: > 0 });
			await TestServices.WindowHelper.WaitForIdle();

			Click(dialog, "PrimaryButton");

			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(showTask));
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true, false)]
		[DataRow(true, true)]
		[DataRow(false, false)]
		public async Task When_Template_Replaced_While_Shown(bool inPlace, bool defaultStyle)
		{
			var (_, dialog, _) = await SetupDialog(inPlace, defaultStyle);
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closing += (s, e) => events.Add("Closing");
			dialog.Closed += (s, e) => events.Add("Closed");
			var showTask = await ShowAndWaitOpened(dialog, inPlace);

			await ReplaceTemplate(dialog);

			// WinUI puts the new template in the showing state, which raises Opened again in place once its transition ends.
			await TestServices.WindowHelper.WaitFor(() => events.Count(e => e == "Opened") == (inPlace ? 2 : 1), message: string.Join(", ", events));
			await Task.Delay(200);
			await TestServices.WindowHelper.WaitForIdle();

			var raised = string.Join(", ", events);
			var layoutRoot = (FrameworkElement)FindByName(dialog, "LayoutRoot");
			Assert.AreEqual(Visibility.Visible, layoutRoot.Visibility, raised);
			Assert.AreEqual(1.0, layoutRoot.Opacity, raised);
			Assert.IsTrue(((FrameworkElement)FindByName(dialog, "BackgroundElement")).ActualHeight > 0, raised);
			if (inPlace && defaultStyle)
			{
				AssertNoSmokeInPlace(dialog);
			}

			Assert.IsFalse(showTask.IsCompleted, raised);

			// The new template's buttons work, and the new showing states end the show.
			Click(dialog, "PrimaryButton");
			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(showTask));
			if (inPlace)
			{
				await TestServices.WindowHelper.WaitFor(() => layoutRoot.Visibility == Visibility.Collapsed);
			}

			CollectionAssert.AreEqual(inPlace ? new[] { "Opened", "Opened" } : new[] { "Opened" }, raised.Split(", "), raised);
		}

#if HAS_UNO // On native WinUI this sequence ends the test app with an unhandled ArgumentException.
		// Shown in a popup first, then put in the tree and shown in place: hiding it hides it again.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Shown_In_Place_After_A_Popup_Show_Hides_Again(bool defaultStyle)
		{
			var after = new Border { Width = 50, Height = 20 };
			var panel = new StackPanel { Width = 480, Children = { after } };
			var page = new Grid { Children = { panel } };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			var dialog = NewDialog("Inside", defaultStyle);
			dialog.XamlRoot = page.XamlRoot;

			var popupTask = await ShowInPopupAndWaitOpened(dialog);
			dialog.Hide();
			await WaitForResult(popupTask);

			// The popup placement sets the dialog's Width and Height, as on WinUI.
			dialog.ClearValue(FrameworkElement.WidthProperty);
			dialog.ClearValue(FrameworkElement.HeightProperty);
			panel.Children.Insert(0, dialog);
			await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			await TestServices.WindowHelper.WaitForIdle();

			var showTask = await ShowAndWaitOpened(dialog);
			dialog.Hide();
			await WaitForResult(showTask);

			var layoutRoot = (FrameworkElement)FindByName(dialog, "LayoutRoot");
			await TestServices.WindowHelper.WaitFor(() => layoutRoot.Visibility == Visibility.Collapsed, message: "LayoutRoot stayed visible after the in-place hide");
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, after.TransformToVisual(panel).TransformPoint(default).Y);
		}
#endif

		// A click deferral from a show that ended doesn't act on the next show.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Old_Click_Deferral_Completes_During_The_Next_Show(bool inPlace)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			ContentDialogButtonClickDeferral deferral = null;
			var command = new CountingCommand();
			dialog.PrimaryButtonClick += (s, e) => deferral ??= e.GetDeferral();
			var first = await ShowAndWaitOpened(dialog, inPlace);
			dialog.PrimaryButtonCommand = command;
			Click(dialog, "PrimaryButton");
			Assert.IsNotNull(deferral);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(first));
			await TestServices.WindowHelper.WaitForIdle();

			var second = await ShowAndWaitOpened(dialog, inPlace);
			deferral.Complete();
			await Task.Delay(400);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsFalse(second.IsCompleted, "the old deferral closed the next show");
			Assert.AreEqual(0, command.Count);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(second));
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Clicked_Again_While_The_Click_Is_Deferred(bool inPlace)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			var clicks = 0;
			ContentDialogButtonClickDeferral deferral = null;
			dialog.PrimaryButtonClick += (s, e) =>
			{
				clicks++;
				deferral ??= e.GetDeferral();
			};
			var showTask = await ShowAndWaitOpened(dialog, inPlace);

			Click(dialog, "PrimaryButton");
			Click(dialog, "PrimaryButton");
			Assert.AreEqual(1, clicks);

			deferral.Complete();
			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(showTask));
			Assert.AreEqual(1, clicks);
		}

		// WinUI raises no Closing for a cancelled operation, so a handler can't keep the dialog open.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Operation_Cancelled_While_Closing_Is_Cancelled(bool inPlace)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			var closing = 0;
			var closed = 0;
			dialog.Closing += (s, e) =>
			{
				closing++;
				e.Cancel = true;
			};
			dialog.Closed += (s, e) => closed++;
			var opened = false;
			dialog.Opened += (s, e) => opened = true;
			var operation = dialog.ShowAsync(inPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup);
			await TestServices.WindowHelper.WaitFor(() => opened);
			await TestServices.WindowHelper.WaitForIdle();

			operation.Cancel();

			await TestServices.WindowHelper.WaitFor(() => closed > 0, message: "the dialog stayed open");
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, closing);
			Assert.AreEqual(1, closed);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Hidden_In_The_Same_Tick_As_Shown_Focus_Keeps_Its_State(bool inPlace)
		{
			var (page, dialog, before) = await SetupDialog(inPlace);
			before.Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(FocusState.Keyboard, before.FocusState);

			var showTask = dialog.ShowAsync(inPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup).AsTask();
			dialog.Hide();
			await WaitForResult(showTask);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));
			Assert.AreEqual(FocusState.Keyboard, before.FocusState);
		}

#if HAS_UNO
		// WinUI throws for a second in-place dialog under the same parent; Uno allows several dialogs at once.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_In_The_Same_Parent_As_Another()
		{
			var (_, host, first, _) = await SetupPage();
			var second = NewDialog("InsideSecond");
			host.Children.Add(second);
			await TestServices.WindowHelper.WaitFor(() => second.IsLoaded && second.LayoutRoot is not null);

			await ShowAndWaitOpened(first);
			await ShowAndWaitOpened(second);

			Assert.AreEqual("DialogShowing", GetDialogShowingState(first));
			Assert.AreEqual("DialogShowing", GetDialogShowingState(second));
		}

		// WinUI throws synchronously and leaves the open dialog unable to close; Uno faults the new task only.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_Twice()
		{
			var (_, _, dialog, _) = await SetupPage();

			var showTask = await ShowAndWaitOpened(dialog);
			var secondTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();

			await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => secondTask);

			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Back_Pressed()
		{
			var (_, _, dialog, _) = await SetupPage();
			var showTask = await ShowAndWaitOpened(dialog);

			Assert.IsTrue(await TestServices.Utilities.InjectBackButtonPress());
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));

			Assert.IsFalse(await TestServices.Utilities.InjectBackButtonPress());
		}

		// Needs injected keyboard input, which the native WinUI runs don't use.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Escape_Or_Enter_Pressed(bool defaultStyle)
		{
			var (_, host, dialog, _) = await SetupPage(defaultStyle: defaultStyle);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");

			var showTask = await ShowAndWaitOpened(dialog);
			PressKey(injector, VirtualKey.Escape);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));

			var withDefault = NewDialog(content: null, defaultStyle);
			withDefault.DefaultButton = ContentDialogButton.Primary;
			host.Children.Add(withDefault);
			await TestServices.WindowHelper.WaitFor(() => withDefault.IsLoaded && withDefault.LayoutRoot is not null);

			showTask = await ShowAndWaitOpened(withDefault);
			PressKey(injector, VirtualKey.Enter);
			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(showTask));
		}

		// Needs injected keyboard and pointer input, which the native WinUI runs don't use.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Layered_Input_Stays_In_The_Top_Layer()
		{
			var (page, _, _, _) = await SetupPage();
			var layers = new List<(Popup popup, Grid grid, MyContentDialog dialog, Task<ContentDialogResult> task)>();
			for (var i = 0; i < 2; i++)
			{
				layers.Add(await OpenLayer(page, i, layers));
			}

			var top = layers[1];
			await TestServices.WindowHelper.WaitFor(() => top.dialog.BackgroundElement.ActualHeight > 0);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");

			var visited = new List<string>();
			for (var i = 0; i < 6; i++)
			{
				PressKey(injector, VirtualKey.Tab);
				await TestServices.WindowHelper.WaitForIdle();
				visited.Add(Describe(FocusManager.GetFocusedElement(page.XamlRoot)));
			}

			CollectionAssert.AreEqual(
				new[] { "PrimaryButton", "CloseButton", "Inside1", "PrimaryButton", "CloseButton", "Inside1" },
				visited,
				string.Join(" -> ", visited));

			// A click on the covered dialog's button reaches neither it nor anything in the covered layer.
			var coveredClicks = 0;
			((Button)layers[0].dialog.Content).Click += (s, e) => coveredClicks++;
			var bounds = ((Button)layers[0].dialog.Content).TransformToVisual(null).TransformBounds(new Rect(0, 0, 10, 10));
			using (var mouse = injector.GetMouse())
			{
				mouse.MoveTo(bounds.X + 5, bounds.Y + 5);
				mouse.Press();
				mouse.Release();
			}
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, coveredClicks);

			// Escape closes the top dialog only.
			((Control)top.dialog.Content).Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();
			PressKey(injector, VirtualKey.Escape);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(top.task));
			Assert.IsFalse(layers[0].task.IsCompleted);
			Assert.AreEqual("DialogShowing", GetDialogShowingState(layers[0].dialog));
		}

		// A resize while the dialog waits in the tree must not size it for a popup.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.IOS)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Window_Resized_Before_Shown(bool defaultStyle)
		{
			if (!Uno.UI.Xaml.Controls.NativeWindowFactory.SupportsMultipleWindows)
			{
				Assert.Inconclusive("This test requires spawning a new window.");
			}

			var window = new Window();
			try
			{
				var dialog = NewDialog("Inside", defaultStyle);
				var host = new Grid { Width = 300, Height = 240, Children = { dialog } };
				var activated = false;
				window.Content = new Grid { Children = { host } };
				window.Activated += (s, e) => activated = true;
				window.Activate();
				await TestServices.WindowHelper.WaitFor(() => activated && dialog.LayoutRoot is not null);

				var appWindow = window.AppWindow;
				var resized = false;
				appWindow.Changed += (s, e) => resized |= e.DidSizeChange;
				appWindow.Resize(new Windows.Graphics.SizeInt32 { Width = appWindow.Size.Width - 10, Height = appWindow.Size.Height - 10 });
				await TestServices.WindowHelper.WaitFor(() => resized);
				await TestServices.WindowHelper.WaitForIdle();

				await ShowAndWaitOpened(dialog);

				Assert.AreEqual(host.ActualWidth, dialog.LayoutRoot.ActualWidth);
				Assert.AreEqual(host.ActualHeight, dialog.LayoutRoot.ActualHeight);
				AssertCenteredIn(dialog.BackgroundElement, host);
			}
			finally
			{
				window.Close();
			}
		}

		// A dialog shown in a popup before, waiting in the tree, isn't sized for a popup on a resize.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.IOS)]
		public async Task When_Window_Resized_After_A_Popup_Show()
		{
			if (!Uno.UI.Xaml.Controls.NativeWindowFactory.SupportsMultipleWindows)
			{
				Assert.Inconclusive("This test requires spawning a new window.");
			}

			var window = new Window();
			try
			{
				var dialog = NewDialog("Inside");
				var host = new Grid { Width = 300, Height = 240 };
				var root = new Grid { Children = { host } };
				var activated = false;
				window.Content = root;
				window.Activated += (s, e) => activated = true;
				window.Activate();
				await TestServices.WindowHelper.WaitFor(() => activated && root.IsLoaded);

				dialog.XamlRoot = root.XamlRoot;
				var popupTask = await ShowInPopupAndWaitOpened(dialog);
				dialog.Hide();
				await WaitForResult(popupTask);

				dialog.ClearValue(FrameworkElement.WidthProperty);
				dialog.ClearValue(FrameworkElement.HeightProperty);
				host.Children.Add(dialog);
				await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
				await TestServices.WindowHelper.WaitForIdle();

				var appWindow = window.AppWindow;
				var resized = false;
				appWindow.Changed += (s, e) => resized |= e.DidSizeChange;
				appWindow.Resize(new Windows.Graphics.SizeInt32 { Width = appWindow.Size.Width - 10, Height = appWindow.Size.Height - 10 });
				await TestServices.WindowHelper.WaitFor(() => resized);
				await TestServices.WindowHelper.WaitForIdle();

				Assert.IsTrue(double.IsNaN(dialog.Width) && double.IsNaN(dialog.Height), $"sized for a popup: {dialog.Width}x{dialog.Height}");
				Assert.AreEqual(0, dialog.ActualHeight);
			}
			finally
			{
				window.Close();
			}
		}

		// WinUI keeps such a dialog showing, with its back button listener, until something hides it.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Removed_From_The_Tree_While_Shown()
		{
			var (_, host, dialog, _) = await SetupPage();
			var events = new List<string>();
			dialog.Closing += (s, e) => events.Add("Closing:" + e.Result);
			dialog.Closed += (s, e) => events.Add("Closed:" + e.Result);
			var showTask = await ShowAndWaitOpened(dialog);

			host.Children.Remove(dialog);

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			CollectionAssert.AreEqual(new[] { "Closing:None", "Closed:None" }, events, string.Join(", ", events));
			Assert.IsFalse(await TestServices.Utilities.InjectBackButtonPress());
		}

		// WinUI refuses ShowAsync from Closed (its operation is still set then).
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Shown_Again_From_Closed()
		{
			var (_, _, dialog, _) = await SetupPage();
			Task<ContentDialogResult> second = null;
			void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
			{
				dialog.Closed -= OnClosed;
				second = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			}

			dialog.Closed += OnClosed;
			var first = await ShowAndWaitOpened(dialog);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(first));
			await TestServices.WindowHelper.WaitFor(() => GetDialogShowingState(dialog) == "DialogShowing" && dialog.LayoutRoot.Visibility == Visibility.Visible);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsNotNull(second);
			Assert.IsFalse(second.IsCompleted, $"the second show's task completed with the first show's result: {second.Status}");

			((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(dialog.PrimaryButton)).Invoke();
			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(second));
			await TestServices.WindowHelper.WaitFor(() => dialog.LayoutRoot.Visibility == Visibility.Collapsed);
		}

		// WinUI restores focus unconditionally, so there the lower dialog would take focus out of the top one.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(true, true)]
		[DataRow(true, false)]
		[DataRow(false, true)]
		public async Task When_Lower_Dialog_Hidden_First_Focus_Stays_In_The_Top_One(bool isLowerInPlace, bool isTopInPlace)
		{
			var page = new Grid { Width = 640, Height = 480 };
			var before = new Button { Content = "Before", VerticalAlignment = VerticalAlignment.Top };
			var hostA = new Grid { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Left };
			var hostB = new Grid { Width = 300, Height = 300, HorizontalAlignment = HorizontalAlignment.Right };
			var a = NewDialog("InsideA");
			var b = NewDialog("InsideB");
			hostA.Children.Add(a);
			hostB.Children.Add(b);
			page.Children.Add(new Button { Content = "First", VerticalAlignment = VerticalAlignment.Bottom });
			page.Children.Add(before);
			page.Children.Add(hostA);
			page.Children.Add(hostB);
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			before.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), before));

			var taskA = a.ShowAsync(isLowerInPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup).AsTask();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), a.Content));
			var taskB = b.ShowAsync(isTopInPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup).AsTask();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), b.Content));
			await TestServices.WindowHelper.WaitForIdle();

			a.Hide();
			await WaitForResult(taskA);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreSame(b.Content, FocusManager.GetFocusedElement(page.XamlRoot));
			Assert.IsFalse(taskB.IsCompleted);

			b.Hide();
			await WaitForResult(taskB);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));
		}

		// Neither a submenu's nor a TeachingTip's popup has a parent to find the dialog through.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow("SubMenu", true)]
		[DataRow("SubMenu", false)]
		[DataRow("TeachingTip", true)]
		[DataRow("TeachingTip", false)]
		public async Task When_Lower_Dialog_Closes_While_Focus_Is_In_A_Popup_Of_The_Top_One(string kind, bool isLowerInPlace)
		{
			var (page, host, top, before) = await SetupPage();
			var lower = NewDialog("InsideLower");
			lower.XamlRoot = page.XamlRoot;
			var target = (Button)top.Content;
			top.Content = null;
			var inTip = new Button { Content = "InTip" };
			var tip = new TeachingTip { Content = inTip };
			top.Content = new StackPanel { Children = { target, tip } };
			var item = new MenuFlyoutItem { Text = "Item" };
			var subMenu = new MenuFlyoutSubItem { Text = "SubMenu", Items = { item } };
			var menu = new MenuFlyout { Items = { subMenu } };
			if (isLowerInPlace)
			{
				host.Children.Insert(0, lower);
				await TestServices.WindowHelper.WaitFor(() => lower.LayoutRoot is not null);
			}

			var lowerTask = lower.ShowAsync(isLowerInPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup).AsTask();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), lower.Content));
			await TestServices.WindowHelper.WaitForIdle();
			var topTask = await ShowAndWaitOpened(top);
			try
			{
				Control inPopup;
				if (kind == "SubMenu")
				{
					menu.ShowAt(target);
					await TestServices.WindowHelper.WaitForLoaded(subMenu);
					subMenu.Open();
					inPopup = item;
				}
				else
				{
					tip.IsOpen = true;
					inPopup = inTip;
				}

				await TestServices.WindowHelper.WaitForLoaded(inPopup);
				inPopup.Focus(FocusState.Programmatic);
				await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), inPopup));

				lower.Hide();

				await WaitForResult(lowerTask);
				await TestServices.WindowHelper.WaitForIdle();
				var focused = FocusManager.GetFocusedElement(page.XamlRoot);
				Assert.AreSame(inPopup, focused, Describe(focused));
			}
			finally
			{
				menu.Hide();
				tip.IsOpen = false;
			}

			await TestServices.WindowHelper.WaitForIdle();
			top.Hide();
			await WaitForResult(topTask);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreSame(before, FocusManager.GetFocusedElement(page.XamlRoot));
		}

		// The dialog closes a tick after it left the tree, so focus the app has moved by then stays.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Removed_From_The_Tree_While_Shown_Focus(bool appMovesFocus)
		{
			var (page, host, dialog, before) = await SetupPage();
			var other = (Button)((StackPanel)page.Children[0]).Children[0];
			var showTask = await ShowAndWaitOpened(dialog);

			host.Children.Remove(dialog);
			if (appMovesFocus)
			{
				other.Focus(FocusState.Programmatic);
			}

			await WaitForResult(showTask);
			await TestServices.WindowHelper.WaitForIdle();
			var focused = FocusManager.GetFocusedElement(page.XamlRoot);
			Assert.AreSame(appMovesFocus ? other : before, focused, Describe(focused));
		}

		// The top dialog was opened from the lower one, which is in its hide transition when the top one closes.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Top_Dialog_Closes_While_The_Lower_One_Is_Hiding(bool isTopInPlace)
		{
			var (page, _, lower, before) = await SetupPage();
			var top = NewDialog("InsideTop");
			top.XamlRoot = page.XamlRoot;
			if (isTopInPlace)
			{
				((Grid)page.Children[1]).Children.Add(top);
				await TestServices.WindowHelper.WaitFor(() => top.LayoutRoot is not null);
			}

			var lowerTask = await ShowAndWaitOpened(lower);
			var topTask = top.ShowAsync(isTopInPlace ? ContentDialogPlacement.InPlace : ContentDialogPlacement.Popup).AsTask();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), top.Content));
			await TestServices.WindowHelper.WaitForIdle();

			lower.Hide();
			Assert.IsFalse(lowerTask.IsCompleted, "The lower dialog closed without a hide transition.");
			top.Hide();

			await WaitForResult(lowerTask);
			await WaitForResult(topTask);
			await TestServices.WindowHelper.WaitForIdle();
			var focused = FocusManager.GetFocusedElement(page.XamlRoot);
			Assert.AreSame(before, focused, Describe(focused));
		}

		// Focus stays in the hiding dialog when the element its record points at is disabled and the dialog it was in is open.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Dialog_Closes_While_Focus_Is_In_A_Hiding_Dialog()
		{
			var (page, _, inPlace, before) = await SetupPage();
			var popupDialog = NewDialog("InsidePopup");
			popupDialog.XamlRoot = page.XamlRoot;
			var popupTask = popupDialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), popupDialog.Content));
			await TestServices.WindowHelper.WaitForIdle();
			var inPlaceTask = await ShowAndWaitOpened(inPlace);
			((Control)popupDialog.Content).IsEnabled = false;

			inPlace.Hide();
			Assert.AreSame(inPlace.Content, FocusManager.GetFocusedElement(page.XamlRoot));
			popupDialog.Hide();

			await WaitForResult(inPlaceTask);
			await WaitForResult(popupTask);
			await TestServices.WindowHelper.WaitForIdle();
			var focused = FocusManager.GetFocusedElement(page.XamlRoot);
			Assert.AreSame(before, focused, Describe(focused));
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Escape_In_A_Dialog_Shown_In_Another_In_Place()
		{
			var inner = NewDialog("InsideInner");
			var outer = new MyContentDialog { Title = "Outer", Content = new Grid { Width = 300, Height = 250, Children = { inner } }, CloseButtonText = "Close", FullSizeDesired = true };
			_dialogs.Add(outer);
			var host = new Grid { Width = 600, Height = 600, Children = { outer } };
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitFor(() => outer.LayoutRoot is not null);

			var outerTask = await ShowAndWaitOpened(outer);
			await TestServices.WindowHelper.WaitFor(() => inner.LayoutRoot is not null);
			var innerTask = await ShowAndWaitOpened(inner);
			((Control)inner.Content).Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();

			PressKey(InputInjector.TryCreate(), VirtualKey.Escape);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(innerTask));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(outerTask.IsCompleted, "Escape in the inner dialog also closed the outer one");
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Escape_In_A_Dialog_Shown_In_A_Popup_Dialog()
		{
			var page = new Grid { Width = 600, Height = 600 };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);

			var inner = NewDialog("InsideInner");
			var outer = new MyContentDialog { Title = "Outer", Content = new Grid { Width = 300, Height = 250, Children = { inner } }, CloseButtonText = "Close", XamlRoot = page.XamlRoot };
			_dialogs.Add(outer);
			var outerTask = outer.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => inner.IsLoaded && inner.LayoutRoot is not null);
			var innerTask = await ShowAndWaitOpened(inner);
			((Control)inner.Content).Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();

			PressKey(InputInjector.TryCreate(), VirtualKey.Escape);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(innerTask));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(outerTask.IsCompleted, "Escape in the in-place dialog also closed the popup dialog around it");
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Escape_Closes_The_Dialog_The_Page_Does_Not_See_It()
		{
			var (_, host, dialog, _) = await SetupPage();
			var pageEscapes = 0;
			host.KeyDown += (s, e) =>
			{
				if (e.Key == VirtualKey.Escape)
				{
					pageEscapes++;
				}
			};

			var showTask = await ShowAndWaitOpened(dialog);
			((Control)dialog.Content).Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();

			PressKey(InputInjector.TryCreate(), VirtualKey.Escape);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			Assert.AreEqual(0, pageEscapes);
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Enter_In_A_Dialog_Shown_In_Another_In_Place()
		{
			var textBox = new TextBox { Width = 120 };
			var inner = new MyContentDialog { Title = "Inner", Content = textBox, PrimaryButtonText = "OK", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Primary };
			_dialogs.Add(inner);
			var outer = new MyContentDialog { Title = "Outer", Content = new Grid { Width = 300, Height = 250, Children = { inner } }, PrimaryButtonText = "OK", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Primary, FullSizeDesired = true };
			_dialogs.Add(outer);
			var host = new Grid { Width = 600, Height = 600, Children = { outer } };
			TestServices.WindowHelper.WindowContent = host;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitFor(() => outer.LayoutRoot is not null);

			var outerTask = await ShowAndWaitOpened(outer);
			await TestServices.WindowHelper.WaitFor(() => inner.LayoutRoot is not null);
			var innerTask = await ShowAndWaitOpened(inner);
			textBox.Focus(FocusState.Keyboard);
			await TestServices.WindowHelper.WaitForIdle();

			PressKey(InputInjector.TryCreate(), VirtualKey.Enter);
			Assert.AreEqual(ContentDialogResult.Primary, await WaitForResult(innerTask));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(outerTask.IsCompleted, "Enter in the inner dialog also clicked the outer dialog's default button");
		}

		// Uno raises Opened and Closed without DialogShowingStates; WinUI never does in place (the task doesn't complete).
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Template_Has_No_DialogShowingStates()
		{
			await CheckTemplateWithoutDialogShowingStates(CodeBuiltTemplate(withStates: false));
		}

		// A template loaded with XamlReader has no name scope of its own.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Template_Loaded_With_XamlReader_Has_No_DialogShowingStates()
		{
			await CheckTemplateWithoutDialogShowingStates((ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
				"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ContentDialog'>" +
				"<Border x:Name='Container'><Grid x:Name='LayoutRoot'>" +
				"<Border x:Name='BackgroundElement' Background='White' HorizontalAlignment='Center' VerticalAlignment='Center' MinWidth='100' MinHeight='50'>" +
				"<StackPanel><ContentPresenter x:Name='Content' Content='{TemplateBinding Content}' /><Button x:Name='CloseButton' Content='{TemplateBinding CloseButtonText}' /></StackPanel>" +
				"</Border></Grid></Border></ControlTemplate>"));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Removed_From_The_Tree_While_Closing_Is_Cancelled()
		{
			var (_, host, dialog, _) = await SetupPage();
			dialog.Closing += (s, e) => e.Cancel = true;
			var showTask = await ShowAndWaitOpened(dialog);

			host.Children.Remove(dialog);

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			Assert.IsFalse(await TestServices.Utilities.InjectBackButtonPress());
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Removed_From_The_Tree_During_The_Hide_Transition()
		{
			var (_, host, dialog, _) = await SetupPage();
			var closed = 0;
			dialog.Closed += (s, e) => closed++;
			var showTask = await ShowAndWaitOpened(dialog);

			dialog.Hide();
			host.Children.Remove(dialog);

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			host.Children.Add(dialog);
			await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Collapsed, dialog.LayoutRoot.Visibility);
			Assert.AreEqual(1, closed);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_The_Page_Leaves_While_Shown_And_Comes_Back(bool defaultStyle)
		{
			var inside = new Button { Content = "Inside" };
			var dialog = defaultStyle ? new ContentDialog() : new MyContentDialog();
			dialog.Title = "Dialog title";
			dialog.Content = inside;
			dialog.CloseButtonText = "Close";
			_dialogs.Add(dialog);
			var after = new Border { Width = 50, Height = 20 };
			var panel = new StackPanel { Width = 480, Children = { dialog, after } };
			var page = new Grid { Children = { panel } };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is not null);
			var closed = 0;
			dialog.Closed += (s, e) => closed++;
			var showTask = await ShowAndWaitOpened(dialog);

			page.Children.Remove(panel);
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			page.Children.Add(panel);
			await TestServices.WindowHelper.WaitForLoaded(after);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, closed);
			Assert.AreEqual(Visibility.Collapsed, ((UIElement)FindByName(dialog, "LayoutRoot")).Visibility);
			Assert.AreEqual(0, after.TransformToVisual(panel).TransformPoint(default).Y);
			Assert.IsFalse(inside.Focus(FocusState.Programmatic));

			// And it can be shown again.
			showTask = await ShowAndWaitOpened(dialog);
			Assert.IsTrue(inside.Focus(FocusState.Programmatic));
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Operation_Cancelled_From_Closed()
		{
			var (_, _, dialog, _) = await SetupPage();
			var opened = false;
			dialog.Opened += (s, e) => opened = true;
			var operation = dialog.ShowAsync(ContentDialogPlacement.InPlace);
			Exception exception = null;
			var closed = 0;
			dialog.Closed += (s, e) =>
			{
				closed++;
				try
				{
					operation.Cancel();
				}
				catch (Exception ex)
				{
					exception = ex;
				}
			};
			await TestServices.WindowHelper.WaitFor(() => opened);

			dialog.Hide();
			await TestServices.WindowHelper.WaitFor(() => closed > 0);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.IsNull(exception, exception?.ToString());
			Assert.AreEqual(1, closed);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Hidden_From_Opened_Without_A_Transition(bool withStates)
		{
			var (host, dialog) = await SetupPageWithoutTransitions(withStates);
			var events = new List<string>();
			dialog.Opened += (s, e) =>
			{
				events.Add("Opened");
				dialog.Hide();
			};
			dialog.Closed += (s, e) => events.Add("Closed");

			// Twice, the second time from the state the first one left behind.
			for (var i = 0; i < 2; i++)
			{
				var showTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
				Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsFalse(await TestServices.Utilities.InjectBackButtonPress());
			}

			CollectionAssert.AreEqual(new[] { "Opened", "Closed", "Opened", "Closed" }, events, string.Join(", ", events));
			Assert.AreEqual(double.NaN, ((FrameworkElement)FindByName(dialog, "LayoutRoot")).Width);
			Assert.AreEqual(0, dialog.ActualWidth);
		}

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Opened_Handler_Throws_Inside_ShowAsync(bool withStates)
		{
			var (host, dialog) = await SetupPageWithoutTransitions(withStates);
			var closed = 0;
			dialog.Closed += (s, e) => closed++;
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
			{
				// In a popup Opened is raised later, where an exception would end the app.
				if (!IsInOpenPopup(dialog))
				{
					throw new NotSupportedException();
				}
			}

			dialog.Opened += OnOpened;

			var failed = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			await Assert.ThrowsExactlyAsync<NotSupportedException>(() => WaitForResult(failed));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(await TestServices.Utilities.InjectBackButtonPress());
			Assert.AreEqual(0, dialog.ActualWidth);
			Assert.AreEqual(0, closed);

			dialog.Opened -= OnOpened;
			var showTask = await ShowAndWaitOpened(dialog);
			Assert.AreEqual(host.ActualWidth, dialog.ActualWidth);
			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			Assert.AreEqual(1, closed);
		}

		private async Task<(Grid host, ContentDialog dialog)> SetupPageWithoutTransitions(bool withStates, bool withSmoke = false)
		{
			var dialog = new ContentDialog { Content = new Button { Content = "Inside" }, CloseButtonText = "Close", Template = CodeBuiltTemplate(withStates, withSmoke) };
			_dialogs.Add(dialog);
			var host = new Grid { Width = 480, Height = 360, Children = { dialog } };
			TestServices.WindowHelper.WindowContent = new Grid { Children = { host } };
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is not null);
			return (host, dialog);
		}

		private async Task CheckTemplateWithoutDialogShowingStates(ControlTemplate template)
		{
			var dialog = new ContentDialog { Content = new Button { Content = "Inside" }, CloseButtonText = "Close", Template = template };
			_dialogs.Add(dialog);
			var host = new Grid { Width = 480, Height = 360, Children = { dialog } };
			var page = new Grid { Children = { host } };
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(host);
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is not null);
			var layoutRoot = (FrameworkElement)FindByName(dialog, "LayoutRoot");
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closing += (s, e) => events.Add("Closing");
			dialog.Closed += (s, e) => events.Add("Closed");

			var showTask = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreSame(host, VisualTreeHelper.GetParent(dialog));
			Assert.AreEqual(Visibility.Visible, layoutRoot.Visibility);

			dialog.Hide();
			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(showTask));
			CollectionAssert.AreEqual(new[] { "Opened", "Closing", "Closed" }, events, string.Join(", ", events));
			Assert.AreEqual(Visibility.Collapsed, layoutRoot.Visibility);

			// Layout goes on: an element added afterwards is laid out without forcing a layout pass.
			var probe = new Border { Width = 5, Height = 5 };
			page.Children.Add(probe);
			await TestServices.WindowHelper.WaitForLoaded(probe);

			// A popup show afterwards draws the dialog.
			host.Children.Remove(dialog);
			dialog.XamlRoot = page.XamlRoot;
			var popupTask = dialog.ShowAsync().AsTask();
			await TestServices.WindowHelper.WaitFor(() => IsInOpenPopup(dialog));
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(Visibility.Visible, layoutRoot.Visibility);
			Assert.IsTrue(((FrameworkElement)FindByName(dialog, "BackgroundElement")).ActualHeight > 0);
			dialog.Hide();
			await WaitForResult(popupTask);
		}

		private static ControlTemplate CodeBuiltTemplate(bool withStates, bool withSmoke = false)
			=> new ControlTemplate(null, (_, _) =>
			{
				var content = new ContentPresenter { Name = "Content" };
				content.SetBinding(ContentPresenter.ContentProperty, new Microsoft.UI.Xaml.Data.TemplateBinding(new PropertyPath("Content")));
				var closeButton = new Button { Name = "CloseButton" };
				closeButton.SetBinding(ContentControl.ContentProperty, new Microsoft.UI.Xaml.Data.TemplateBinding(new PropertyPath("CloseButtonText")));
				var background = new Border
				{
					Name = "BackgroundElement",
					Background = new SolidColorBrush(Microsoft.UI.Colors.White),
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					MinWidth = 100,
					MinHeight = 50,
					Child = new StackPanel { Children = { content, closeButton } },
				};
				var layoutRoot = new Grid { Name = "LayoutRoot", Children = { background } };
				var container = new Border { Name = "Container", Child = layoutRoot };

				var nameScope = new NameScope();
				foreach (var element in new FrameworkElement[] { container, layoutRoot, background, content, closeButton })
				{
					nameScope.RegisterName(element.Name, element);
				}

				if (withSmoke)
				{
					var smoke = new Border { Name = "SmokeLayerBackground", Background = new SolidColorBrush(Color(0x66, 0, 0, 0)) };
					layoutRoot.Children.Insert(0, smoke);
					nameScope.RegisterName(smoke.Name, smoke);
				}

				if (withStates)
				{
					// No transitions, so the state changes are raised inside ShowAsync and Hide.
					var states = new VisualStateGroup { Name = "DialogShowingStates", States = { new VisualState { Name = "DialogHidden" }, new VisualState { Name = "DialogShowing" } } };
					VisualStateManager.SetVisualStateGroups(container, new List<VisualStateGroup> { states });
					nameScope.RegisterName(states.Name, states);
				}

				NameScope.SetNameScope(container, nameScope);
				return container;
			});

		// Page accelerators don't run behind an open dialog, as if it were modal; the dialog's own still do.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow("in place")]
		[DataRow("in place, after the page reloaded")]
		[DataRow("popup")]
		public async Task When_Shown_Page_Accelerators_Do_Not_Run(string kind)
		{
			var inPlace = kind != "popup";
			var (page, host, dialog, _) = await SetupPage();
			if (!inPlace)
			{
				dialog = NewDialog(null);
				dialog.XamlRoot = page.XamlRoot;
			}

			var box = new TextBox();
			var second = new Button { Content = "Second" };
			dialog.Content = new StackPanel { Children = { box, second } };
			var onPage = 0;
			var inDialog = 0;
			var pageAccelerator = new KeyboardAccelerator { Key = VirtualKey.S, Modifiers = VirtualKeyModifiers.Control };
			pageAccelerator.Invoked += (s, e) =>
			{
				onPage++;
				e.Handled = true;
			};
			page.KeyboardAccelerators.Add(pageAccelerator);
			var dialogAccelerator = new KeyboardAccelerator { Key = VirtualKey.D, Modifiers = VirtualKeyModifiers.Control };
			dialogAccelerator.Invoked += (s, e) =>
			{
				inDialog++;
				e.Handled = true;
			};
			second.KeyboardAccelerators.Add(dialogAccelerator);
			if (kind == "in place, after the page reloaded")
			{
				page.Children.Remove(host);
				await TestServices.WindowHelper.WaitForIdle();
				page.Children.Add(host);
				await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			}

			await TestServices.WindowHelper.WaitForIdle();
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			PressKey(injector, VirtualKey.S, VirtualKey.Control);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(1, onPage, "without a dialog");

			var showTask = inPlace ? await ShowAndWaitOpened(dialog) : await ShowInPopupAndWaitOpened(dialog);
			Assert.AreSame(box, FocusManager.GetFocusedElement(page.XamlRoot));
			PressKey(injector, VirtualKey.S, VirtualKey.Control);
			await TestServices.WindowHelper.WaitForIdle();
			PressKey(injector, VirtualKey.D, VirtualKey.Control);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(1, onPage, "with the dialog open");
			Assert.AreEqual(1, inDialog, "the dialog's own accelerator");
			dialog.Hide();
			await WaitForResult(showTask);
		}

		// Closed shows the dialog again from a click handler that hid it: the click leaves the new show alone.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Click_Handler_Hides_And_Closed_Shows_Again()
		{
			var (page, _, _, _) = await SetupPage();
			var dialog = NewDialog("Inside");
			dialog.XamlRoot = page.XamlRoot;
			dialog.PrimaryButtonClick += (s, e) => s.Hide();
			Task<ContentDialogResult> second = null;
			dialog.Closed += (s, e) => second ??= dialog.ShowAsync().AsTask();
			var first = await ShowInPopupAndWaitOpened(dialog);

			Click(dialog, "PrimaryButton");

			Assert.AreEqual(ContentDialogResult.None, await WaitForResult(first));
			await Task.Delay(300);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsNotNull(second);
			Assert.IsFalse(second.IsCompleted, "the click closed the second show");
			dialog.Hide();
			await WaitForResult(second);
		}

		// The smoke layer collapsed for a failed in-place show comes back for a popup show.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Opened_Handler_Throws_Then_Shown_In_A_Popup()
		{
			var (host, dialog) = await SetupPageWithoutTransitions(withStates: true, withSmoke: true);
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
			{
				if (!IsInOpenPopup(dialog))
				{
					throw new NotSupportedException();
				}
			}

			dialog.Opened += OnOpened;
			var failed = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			await Assert.ThrowsExactlyAsync<NotSupportedException>(() => WaitForResult(failed));
			await TestServices.WindowHelper.WaitForIdle();

			host.Children.Remove(dialog);
			dialog.XamlRoot = host.XamlRoot;
			var popupTask = await ShowInPopupAndWaitOpened(dialog);
			Assert.AreEqual(Visibility.Visible, ((UIElement)FindByName(dialog, "SmokeLayerBackground")).Visibility);
			dialog.Hide();
			await WaitForResult(popupTask);
		}

		// A page usually sets its accelerators in XAML, before it loads. Those also run when the key didn't bubble through the page.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shown_Accelerators_Of_A_Loaded_Page_Do_Not_Run(bool inPlace)
		{
			var (page, dialog, before) = await SetupDialog(inPlace);
			var onPage = 0;
			page.KeyboardAccelerators.Add(NewAccelerator(VirtualKey.S, () => onPage++));
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			before.Focus(FocusState.Programmatic);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			PressKey(injector, VirtualKey.S, VirtualKey.Control);
			Assert.AreEqual(1, onPage, "without a dialog");

			dialog.XamlRoot = page.XamlRoot;
			await ShowAndWaitOpened(dialog, inPlace);
			PressKey(injector, VirtualKey.S, VirtualKey.Control);
			Assert.AreEqual(1, onPage, "with the dialog open");
		}

		// Keeping the page's accelerators from running must not take keys from the dialog itself.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shown_Accelerator_On_The_Dialog_Runs(bool inPlace)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			var invoked = 0;
			var raised = 0;
			dialog.KeyboardAccelerators.Add(NewAccelerator(VirtualKey.D, () => invoked++));
			dialog.ProcessKeyboardAccelerators += (s, e) => raised += e.Key == VirtualKey.F ? 1 : 0;
			await ShowAndWaitOpened(dialog, inPlace);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			PressKey(injector, VirtualKey.D, VirtualKey.Control);
			Assert.AreEqual(1, invoked);

			// Its ProcessKeyboardAccelerators isn't raised, as on WinUI, where the key is already handled by then.
			PressKey(injector, VirtualKey.F, VirtualKey.Control);
			Assert.AreEqual(0, raised, "ProcessKeyboardAccelerators of the dialog");
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shown_Arrow_Keys_Move_XY_Focus(bool inPlace)
		{
			var (page, dialog, _) = await SetupDialog(inPlace);
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			dialog.Content = new StackPanel { XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled, Children = { first, second } };
			await ShowAndWaitOpened(dialog, inPlace);
			first.Focus(FocusState.Keyboard);
			Assert.AreSame(first, FocusManager.GetFocusedElement(page.XamlRoot));

			PressKey(InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector"), VirtualKey.Down);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreSame(second, FocusManager.GetFocusedElement(page.XamlRoot));
		}

		// Handled goes back to the host: a browser would not reload on F5.
		[TestMethod]
		[RequiresFullWindow]
		[DataRow(VirtualKey.F5)]
		[DataRow(VirtualKey.A)]
		[DataRow(VirtualKey.Delete)]
		public async Task When_Shown_In_Popup_Unused_Key_Is_Not_Handled(VirtualKey key)
		{
			var (page, dialog, _) = await SetupDialog(inPlace: false);
			var keyDown = 0;
			dialog.KeyDown += (s, e) => keyDown++;
			await ShowAndWaitOpened(dialog, inPlace: false);

			var keyboard = Uno.UI.Xaml.Core.VisualTree.GetContentRootForElement(page).InputManager.Keyboard;
			var args = new Windows.UI.Core.KeyEventArgs("test", key, VirtualKeyModifiers.None, new Windows.UI.Core.CorePhysicalKeyStatus());
			keyboard.OnKeyTestingOnly(args, true);
			keyboard.OnKeyTestingOnly(new Windows.UI.Core.KeyEventArgs("test", key, VirtualKeyModifiers.None, new Windows.UI.Core.CorePhysicalKeyStatus()), false);
			Assert.AreEqual(1, keyDown, "KeyDown on the dialog");
			Assert.IsFalse(args.Handled);
		}

		// A dialog waiting in the content of another one takes no keys.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shown_Dialog_Contains_A_Waiting_Dialog_Accelerator_Runs(bool inPlace)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			var invoked = 0;
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			last.KeyboardAccelerators.Add(NewAccelerator(VirtualKey.D, () => invoked++));
			dialog.Content = new StackPanel { Children = { first, NewDialog(null), last } };
			await ShowAndWaitOpened(dialog, inPlace);

			PressKey(InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector"), VirtualKey.D, VirtualKey.Control);
			Assert.AreEqual(1, invoked);
		}

		// Nothing in these states changes the layout, so only the dialog itself can ask for the arrange that gives its space back.
		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Closed_Without_Layout_Change_Takes_No_Space()
		{
			var (_, dialog) = await SetupPageWithoutTransitions(withStates: true);
			var showTask = await ShowAndWaitOpened(dialog);
			Assert.IsTrue(dialog.ActualHeight > 0);

			dialog.Hide();
			await WaitForResult(showTask);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(0, dialog.ActualHeight);
			Assert.AreEqual(0, dialog.ActualWidth);
		}

		[TestMethod]
		[RequiresFullWindow]
		public async Task When_Parent_Leaves_And_Returns_Can_Be_Shown_At_Once()
		{
			var (page, host, dialog, _) = await SetupPage(defaultStyle: true);
			var closed = 0;
			dialog.Closed += (s, e) => closed++;
			await ShowAndWaitOpened(dialog);

			page.Children.Remove(host);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(1, closed, "closes without waiting for a transition");

			page.Children.Add(host);
			var second = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
			await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.IsFalse(second.IsFaulted, second.Exception?.ToString());
			Assert.AreEqual(1, closed);
		}

		// Escape and Enter are the dialog's before they are an accelerator on it, as on WinUI.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true, VirtualKey.Escape, ContentDialogResult.None)]
		[DataRow(false, VirtualKey.Escape, ContentDialogResult.None)]
		[DataRow(true, VirtualKey.Enter, ContentDialogResult.Primary)]
		[DataRow(false, VirtualKey.Enter, ContentDialogResult.Primary)]
		public async Task When_Shown_Accelerator_On_The_Dialog_Does_Not_Take_Its_Keys(bool inPlace, VirtualKey key, ContentDialogResult expected)
		{
			var (_, dialog, _) = await SetupDialog(inPlace);
			var invoked = 0;
			var accelerator = NewAccelerator(key, () => invoked++);
			accelerator.Modifiers = VirtualKeyModifiers.None;
			dialog.KeyboardAccelerators.Add(accelerator);
			dialog.Content = new TextBox();
			dialog.DefaultButton = ContentDialogButton.Primary;
			var showTask = await ShowAndWaitOpened(dialog, inPlace);

			PressKey(InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector"), key);
			Assert.AreEqual(expected, await WaitForResult(showTask));
			Assert.AreEqual(0, invoked);
		}

		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shown_Unused_Enter_Invokes_Accelerator_Once(bool inPlace)
		{
			var (page, dialog, _) = await SetupDialog(inPlace);
			var invoked = 0;
			var accelerator = new KeyboardAccelerator { Key = VirtualKey.Enter, Modifiers = VirtualKeyModifiers.Control };
			accelerator.Invoked += (s, e) => invoked++;
			dialog.KeyboardAccelerators.Add(accelerator);
			dialog.Content = new TextBox();

			// Set before the dialog loads, as from XAML.
			TestServices.WindowHelper.WindowContent = null;
			await TestServices.WindowHelper.WaitForIdle();
			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await ShowAndWaitOpened(dialog, inPlace);

			PressKey(InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector"), VirtualKey.Enter, VirtualKey.Control);
			Assert.AreEqual(1, invoked);
		}

		// The page allows arrow-key focus and has an arrow-key accelerator; neither may act while the dialog has focus.
		[TestMethod]
		[RequiresFullWindow]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Shown_In_Place_Arrow_Keys_Stay_In_The_Dialog(bool withShift)
		{
			var (page, dialog, _) = await SetupDialog(inPlace: true);
			page.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
			page.Children.Add(new Button { Content = "Below", VerticalAlignment = VerticalAlignment.Bottom });
			var onPage = 0;
			var accelerator = NewAccelerator(VirtualKey.Down, () => onPage++);
			accelerator.Modifiers = withShift ? VirtualKeyModifiers.Shift : VirtualKeyModifiers.None;
			page.KeyboardAccelerators.Add(accelerator);
			page.KeyDown += (s, e) => onPage += e.Key == VirtualKey.Down ? 1 : 0;
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			dialog.Content = new StackPanel { XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled, Children = { first, second } };
			await ShowAndWaitOpened(dialog, inPlace: true);
			first.Focus(FocusState.Keyboard);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			for (var i = 0; i < 4; i++)
			{
				if (withShift)
				{
					PressKey(injector, VirtualKey.Down, VirtualKey.Shift);
				}
				else
				{
					PressKey(injector, VirtualKey.Down);
				}

				await TestServices.WindowHelper.WaitForIdle();
				Assert.AreSame(second, FocusManager.GetFocusedElement(page.XamlRoot), $"after key {i + 1}");
			}

			Assert.AreEqual(0, onPage);
		}

		private static KeyboardAccelerator NewAccelerator(VirtualKey key, Action onInvoked)
		{
			var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
			accelerator.Invoked += (s, e) =>
			{
				onInvoked();
				e.Handled = true;
			};
			return accelerator;
		}

		private static void PressKey(InputInjector injector, VirtualKey key)
			=> injector.InjectKeyboardInput(new[]
			{
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)key },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)key, KeyOptions = InjectedInputKeyOptions.KeyUp },
			});

		private static void PressKey(InputInjector injector, VirtualKey key, VirtualKey modifier)
			=> injector.InjectKeyboardInput(new[]
			{
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)modifier },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)key },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)key, KeyOptions = InjectedInputKeyOptions.KeyUp },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)modifier, KeyOptions = InjectedInputKeyOptions.KeyUp },
			});
#endif

		[TestMethod]
		[RequiresFullWindow]
		[DataRow(2)]
		[DataRow(3)]
		public async Task When_Layered(int layerCount)
		{
			var (page, _, _, before) = await SetupPage();
			var layers = new List<(Popup popup, Grid grid, MyContentDialog dialog, Task<ContentDialogResult> task)>();
			for (var i = 0; i < layerCount; i++)
			{
				layers.Add(await OpenLayer(page, i, layers));
			}

			var top = layers[^1];
			await TestServices.WindowHelper.WaitFor(() => top.dialog.BackgroundElement.ActualHeight > 0);
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), top.dialog.Content));

			// Each dialog stays in its layer: one popup per layer, nothing else.
			Assert.AreEqual(layerCount, VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot).Count);
			foreach (var layer in layers)
			{
				Assert.AreSame(layer.grid, layer.dialog.Parent);
				Assert.AreEqual(layer.grid.ActualWidth, layer.dialog.ActualWidth);
				Assert.AreEqual(layer.grid.ActualHeight, layer.dialog.ActualHeight);
			}

			AssertCenteredIn(top.dialog.BackgroundElement, top.grid);

			// Nothing in the covered dialogs is hit.
			var primary = top.dialog.PrimaryButton;
			var center = primary.TransformToVisual(null).TransformPoint(new Point(primary.ActualWidth / 2, primary.ActualHeight / 2));
			for (var i = 0; i < layerCount - 1; i++)
			{
				var hits = VisualTreeHelper.FindElementsInHostCoordinates(center, layers[i].grid).ToList();
				Assert.IsFalse(hits.Any(e => IsDescendantOf(e, layers[i].dialog)), $"layer {i}: {string.Join(", ", hits.Select(Describe))}");
			}
#if !HAS_UNO
			// Uno's FindElementsInHostCoordinates doesn't look inside elements without a background, such as the dialog;
			// When_Layered_Input_Stays_In_The_Top_Layer checks hit-testing there with real input.
			Assert.IsTrue(VisualTreeHelper.FindElementsInHostCoordinates(center, top.grid).Contains(primary));
#endif

			// Tab stays in the top dialog.
			var visited = new List<string>();
			for (var i = 0; i < 6; i++)
			{
				FocusManager.TryMoveFocus(FocusNavigationDirection.Next, new FindNextElementOptions { SearchRoot = page.XamlRoot.Content });
				await TestServices.WindowHelper.WaitForIdle();
				visited.Add(Describe(FocusManager.GetFocusedElement(page.XamlRoot)));
			}
			var topInside = Describe(top.dialog.Content);
			CollectionAssert.AreEqual(
				new[] { "PrimaryButton", "CloseButton", topInside, "PrimaryButton", "CloseButton", topInside },
				visited,
				string.Join(" -> ", visited));

			// The layer follows a resize.
			top.grid.Width = 500;
			top.grid.Height = 400;
			await TestServices.WindowHelper.WaitFor(() => top.dialog.ActualWidth == 500 && top.dialog.ActualHeight == 400);
			AssertCenteredIn(top.dialog.BackgroundElement, top.grid);

			// Close top-down: a cancelled Closing first, then a busy (disabled) dialog, then the close.
			for (var i = layerCount - 1; i >= 0; i--)
			{
				var layer = layers[i];
				var cancel = true;
				layer.dialog.Closing += (s, e) => e.Cancel = cancel;
				((Control)layer.dialog.Content).Focus(FocusState.Programmatic);
				await TestServices.WindowHelper.WaitForIdle();

				layer.dialog.Hide();
				await TestServices.WindowHelper.WaitForIdle();
				Assert.IsFalse(layer.task.IsCompleted, $"layer {i} closed although Closing was cancelled");

				layer.dialog.IsEnabled = false;
				await TestServices.WindowHelper.WaitForIdle();
				var focusedWhileBusy = FocusManager.GetFocusedElement(page.XamlRoot) as DependencyObject;
				for (var j = 0; j < i; j++)
				{
					Assert.IsFalse(IsDescendantOf(focusedWhileBusy, layers[j].grid), $"focus moved into covered layer {j} while layer {i} was busy");
				}

				cancel = false;
				layer.dialog.Hide();
				Assert.AreEqual(ContentDialogResult.None, await WaitForResult(layer.task));

				var expected = i > 0 ? layers[i - 1].dialog.Content : before;
				Assert.AreSame(expected, FocusManager.GetFocusedElement(page.XamlRoot), $"focus after closing layer {i}");

				layer.popup.IsOpen = false;
				if (i > 0)
				{
					layers[i - 1].grid.IsHitTestVisible = true;
				}
				await TestServices.WindowHelper.WaitForIdle();
			}
		}

		private async Task<(Popup popup, Grid grid, MyContentDialog dialog, Task<ContentDialogResult> task)> OpenLayer(
			FrameworkElement page,
			int index,
			List<(Popup popup, Grid grid, MyContentDialog dialog, Task<ContentDialogResult> task)> below)
		{
			foreach (var layer in below)
			{
				layer.grid.IsHitTestVisible = false;
			}

			var size = page.XamlRoot.Size;
			var dialog = NewDialog("Inside" + index);
			var grid = new Grid
			{
				Width = size.Width,
				Height = size.Height,
				TabFocusNavigation = KeyboardNavigationMode.Cycle,
				Background = new SolidColorBrush(Color(0x99, 0x00, 0x00, 0x00)),
				Children = { dialog },
			};
			var popup = new Popup { Child = grid, XamlRoot = page.XamlRoot };
			_popups.Add(popup);

			// The dialog is shown in the same tick as its layer opens.
			popup.IsOpen = true;
			var task = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();

			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), dialog.Content));
			Assert.AreSame(grid, dialog.Parent, $"layer {index}: the dialog left its layer");

			return (popup, grid, dialog, task);
		}

		private async Task<(Grid page, Grid host, MyContentDialog dialog, Button before)> SetupPage(double hostHeight = 360, bool defaultStyle = false)
		{
			var other = new Button { Content = "Other" };
			var before = new Button { Content = "Before" };
			var dialog = NewDialog("Inside", defaultStyle);
			var host = new Grid { Width = 480, Height = hostHeight, Children = { dialog } };
			var page = new Grid
			{
				Width = 640,
				Height = 640,
				Children =
				{
					new StackPanel { VerticalAlignment = VerticalAlignment.Top, Orientation = Orientation.Horizontal, Children = { other, before } },
					host,
				},
			};

			TestServices.WindowHelper.WindowContent = page;
			await TestServices.WindowHelper.WaitForLoaded(page);
			await TestServices.WindowHelper.WaitFor(() => dialog.LayoutRoot is not null);

			before.Focus(FocusState.Programmatic);
			await TestServices.WindowHelper.WaitFor(() => ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), before));

			return (page, host, dialog, before);
		}

		// MyContentDialog gets the older Generic.xaml style unless defaultStyle asks for the Fluent one.
		private MyContentDialog NewDialog(string content, bool defaultStyle = false)
		{
			var dialog = new MyContentDialog
			{
				Title = "Dialog title",
				Content = content is null ? null : new Button { Content = content },
				PrimaryButtonText = "OK",
				CloseButtonText = "Close",
			};
			if (defaultStyle)
			{
				dialog.Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
			}

			_dialogs.Add(dialog);
			return dialog;
		}

		private async Task<(Grid page, MyContentDialog dialog, Button before)> SetupDialog(bool inPlace, bool defaultStyle = false)
		{
			var (page, _, dialog, before) = await SetupPage(defaultStyle: defaultStyle);
			if (!inPlace)
			{
				dialog = NewDialog("Inside", defaultStyle);
				dialog.XamlRoot = page.XamlRoot;
			}

			return (page, dialog, before);
		}

		private static Task<Task<ContentDialogResult>> ShowAndWaitOpened(ContentDialog dialog, bool inPlace)
			=> inPlace ? ShowAndWaitOpened(dialog) : ShowInPopupAndWaitOpened(dialog);

		private static async Task<Task<ContentDialogResult>> ShowInPopupAndWaitOpened(ContentDialog dialog)
		{
			var opened = false;
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => opened = true;
			dialog.Opened += OnOpened;
			try
			{
				var task = dialog.ShowAsync().AsTask();
				await TestServices.WindowHelper.WaitFor(() => opened || task.IsCompleted);
				Assert.IsFalse(task.IsCompleted, task.Exception?.ToString());

				// WinUI raises a popup dialog's Opened before the dialog is loaded.
				await TestServices.WindowHelper.WaitFor(() => dialog.IsLoaded);
				await TestServices.WindowHelper.WaitForIdle();
				return task;
			}
			finally
			{
				dialog.Opened -= OnOpened;
			}
		}

		// Setting the same template again applies it anew.
		private static async Task ReplaceTemplate(ContentDialog dialog)
		{
			var oldRoot = FindByName(dialog, "LayoutRoot");
			var template = dialog.Template;
			dialog.Template = null;
			dialog.Template = template;
			await TestServices.WindowHelper.WaitFor(() => FindByName(dialog, "LayoutRoot") is { } root && !ReferenceEquals(root, oldRoot), message: "the template was not replaced");
			await TestServices.WindowHelper.WaitForIdle();
		}

		private static void Click(ContentDialog dialog, string buttonName)
		{
			var button = FindByName(dialog, buttonName) as Button;
			Assert.IsNotNull(button, $"{buttonName} not found: {VisualTreeHelper.GetChildrenCount(dialog)} visual children, loaded {dialog.IsLoaded}, parent {VisualTreeHelper.GetParent(dialog)?.GetType().Name ?? "none"}, template {(dialog.Template is null ? "none" : "set")}");
			((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
		}

		private sealed class CountingCommand : System.Windows.Input.ICommand
		{
			event EventHandler System.Windows.Input.ICommand.CanExecuteChanged { add { } remove { } }

			public int Count { get; private set; }

			public bool CanExecute(object parameter) => true;

			public void Execute(object parameter) => Count++;
		}

		private static async Task<ContentDialogResult> WaitForResult(Task<ContentDialogResult> showTask)
		{
			await TestServices.WindowHelper.WaitFor(() => showTask.IsCompleted, timeoutMS: 3000, message: "ShowAsync never completed");
			return await showTask;
		}

		private static async Task<Task<ContentDialogResult>> ShowAndWaitOpened(ContentDialog dialog)
		{
			var opened = false;
			void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => opened = true;
			dialog.Opened += OnOpened;
			try
			{
				var parent = VisualTreeHelper.GetParent(dialog);
				var task = dialog.ShowAsync(ContentDialogPlacement.InPlace).AsTask();
				await TestServices.WindowHelper.WaitFor(() => opened || task.IsCompleted);
				Assert.IsFalse(task.IsFaulted, task.Exception?.ToString());
				await TestServices.WindowHelper.WaitForIdle();

				// Shown in place: still in its parent, not in a popup.
				Assert.AreSame(parent, VisualTreeHelper.GetParent(dialog));
				Assert.IsFalse(IsInOpenPopup(dialog));
				return task;
			}
			finally
			{
				dialog.Opened -= OnOpened;
			}
		}

		// WinUI opens a popup dialog's popup a tick after ShowAsync.
		private static bool IsInOpenPopup(ContentDialog dialog)
			=> VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot).Any(p => ReferenceEquals(p.Child, dialog));

		private static string GetDialogShowingState(MyContentDialog dialog)
			=> VisualStateManager.GetVisualStateGroups(dialog.Container)
				.FirstOrDefault(g => g.Name == "DialogShowingStates")?.CurrentState?.Name;

		private static DependencyObject FindByName(DependencyObject root, string name)
		{
			for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				if (child is FrameworkElement element && element.Name == name)
				{
					return child;
				}

				if (FindByName(child, name) is { } found)
				{
					return found;
				}
			}

			return null;
		}

		// WinUI takes the smoke layer out of an in-place dialog's template; Uno collapses it.
		private static void AssertNoSmokeInPlace(ContentDialog dialog)
		{
			var smoke = FindByName(dialog, "SmokeLayerBackground") as UIElement;
#if HAS_UNO
			Assert.IsNotNull(smoke);
			Assert.AreEqual(Visibility.Collapsed, smoke.Visibility);
#else
			Assert.IsTrue(smoke is null || smoke.Visibility == Visibility.Collapsed);
#endif
			Assert.IsNull(((Panel)FindByName(dialog, "LayoutRoot")).Background);
		}

		private static void AssertCenteredIn(FrameworkElement element, FrameworkElement container)
		{
			var bounds = element.TransformToVisual(container).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
			Assert.AreEqual(container.ActualWidth / 2, bounds.X + bounds.Width / 2, 1, $"horizontal center of {bounds} in {container.ActualWidth}x{container.ActualHeight}");
			Assert.AreEqual(container.ActualHeight / 2, bounds.Y + bounds.Height / 2, 1, $"vertical center of {bounds} in {container.ActualWidth}x{container.ActualHeight}");
		}

		private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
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

		private static string Describe(object element)
			=> element switch
			{
				Button { Content: string text } button when string.IsNullOrEmpty(button.Name) => text,
				FrameworkElement { Name: { Length: > 0 } name } => name,
				null => "null",
				_ => element.GetType().Name,
			};

		private static Windows.UI.Color Color(byte a, byte r, byte g, byte b) => Windows.UI.Color.FromArgb(a, r, g, b);
	}
}
