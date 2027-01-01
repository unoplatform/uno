#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.NativeElementHosting;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Xaml.Core;
using Windows.Foundation;
using Windows.System;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// The "Enable accessibility" buttons at the start and the end of the app while accessibility is off, shown while they
	/// have focus. A key press does one visible thing: Tab moves XAML focus, or goes to a button at the app's edge, and a key
	/// meant for the focused XAML control doesn't land on a button.
	/// Keys are dispatched as the browser delivers them; a synthetic key press never runs the browser's own Tab, so where
	/// that matters a test asserts whether it was cancelled and makes the browser's move itself.
	/// </summary>
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public class Given_WasmEnableAccessibilityButton
	{
		private const string ButtonId = "uno-enable-accessibility";
		private const string EndStopId = "uno-enable-accessibility-end";
		private const string BeforeAppId = "uno-test-before-app";
		private const string AfterAppId = "uno-test-after-app";

		private readonly List<BrowserHtmlElement> _nativeElements = new();

		[TestInitialize]
		public void RaiseFocusEvents() => RaiseFocusEventsInUnfocusedPage();

		[TestCleanup]
		public async Task DisableAccessibilityAfterTest()
		{
			StopRaisingFocusEvents();
			InvokeBrowserJs("(function(){document.activeElement?.blur(); return 'ok';})()");
			TestServices.WindowHelper.WindowContent = null;
			await UITestHelper.WaitForIdle();

			// Only once nothing hosts them any more.
			_nativeElements.ForEach(native => native.Dispose());
			_nativeElements.Clear();
			DisableAccessibility();
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[DataRow("Enter")]
		[DataRow(" ")]
		public async Task When_Key_Pressed_With_Enable_Button_Focused_Then_Only_One_Action_Runs(string key)
		{
			var (action, keys) = await SetUpAsync();
			var clicks = 0;
			action.Click += (s, e) => clicks++;

			// As a browser delivers it: keydown and its auto-repeat at the focused element, keyup at whatever has focus by then.
			await PressAsync(("keydown", key, false), ("keydown", key, true), ("keyup", key, false));

			var enabled = !IsEnableButtonPresent();
			Assert.IsFalse(enabled && clicks > 0, $"One key press must not both turn accessibility on and click the focused XAML button (clicks={clicks}, accessibility enabled={enabled}).");
			Assert.IsTrue(enabled || clicks == 1, $"The key press must do something (clicks={clicks}, accessibility enabled={enabled}).");
			if (enabled)
			{
				var virtualKey = key == " " ? VirtualKey.Space : VirtualKey.Enter;
				Assert.AreEqual(0, keys.Count("KeyDown", virtualKey), "A key that turned accessibility on must not reach the app on its way down.");
				Assert.AreEqual(0, keys.Count("KeyUp", virtualKey), "A key that turned accessibility on must not reach the app on its way up.");
			}

			// The next key press belongs to the app again.
			await PressAsync(("keydown", "a", false), ("keyup", "a", false));
			Assert.AreEqual(1, keys.Count("KeyDown", VirtualKey.A), "The next key down must reach the app.");
			Assert.AreEqual(1, keys.Count("KeyUp", VirtualKey.A), "The next key up must reach the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		public async Task When_Other_Key_Pressed_With_Enable_Button_Focused_Then_It_Reaches_The_App()
		{
			var (_, keys) = await SetUpAsync();

			await PressAsync(("keydown", "a", false), ("keyup", "a", false));

			Assert.IsTrue(IsEnableButtonPresent(), "Only Enter and Space turn accessibility on.");
			Assert.AreEqual(1, keys.Count("KeyDown", VirtualKey.A), "The key down must reach the app.");
			Assert.AreEqual(1, keys.Count("KeyUp", VirtualKey.A), "The key up must reach the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_On_Unfocused_Page_Then_App_Moves_Focus(bool shift)
		{
			DisableAccessibility();
			var dialog = new TestDialog();
			await dialog.ShowAsync(async () =>
			{
				// DOM focus is on <body> after a click on the canvas, and whenever XAML focus leaves a TextBox for another control.
				await FocusWithDomOnBodyAsync(dialog.Cancel);

				var cancelled = await PressTabAsync(shift);

				Control expected = shift ? dialog.Ok : dialog.CheckBox1;
				Assert.AreSame(expected, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} from Cancel must move XAML focus to {(shift ? "OK" : "the first CheckBox")}.");
				Assert.IsTrue(cancelled, "The browser's own Tab must be cancelled, or it moves DOM focus to the hidden button.");
				Assert.IsTrue(IsEnableButtonPresent(), "A Tab must not turn accessibility on.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		public async Task When_Tab_On_Enable_Button_With_Dialog_Open_Then_Dialog_Keeps_Focus()
		{
			DisableAccessibility();
			var dialog = new TestDialog();
			await dialog.ShowAsync(async () =>
			{
				Assert.IsTrue(dialog.Ok.Focus(FocusState.Pointer), "OK must accept the focus.");
				await FocusEnableButtonInDomAsync();

				await PressTabAsync(shift: false);

				Assert.AreSame(dialog.Ok, FocusedElement(), "Tab from the button must go back to where focus is in the dialog.");
				Assert.AreEqual(FocusState.Keyboard, dialog.Ok.FocusState, "The control must show keyboard focus.");
				Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the button.");

				await PressTabAsync(shift: false);
				Assert.AreSame(dialog.Cancel, FocusedElement(), "The next Tab must move on inside the dialog.");

				await PressAsync(("keydown", "Enter", false), ("keyup", "Enter", false));

				Assert.IsTrue(dialog.IsClosed, "Enter on the visibly focused Cancel must close the dialog.");
				Assert.IsTrue(IsEnableButtonPresent(), "Enter meant for Cancel must not turn accessibility on.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		public async Task When_First_Tab_Of_Unused_Page_Then_Browser_Reaches_Enable_Button()
		{
			await ResetToUnusedPageAsync();
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			await UITestHelper.Load(new StackPanel { Children = { first, second } });
			await FocusWithDomOnBodyAsync(first, markPageUsed: false);

			var cancelled = await PressTabAsync(shift: false);
			Assert.IsFalse(cancelled, "The first Tab of an unused page belongs to the browser, which moves DOM focus to the hidden button.");
			Assert.AreSame(first, FocusedElement(), "The browser's Tab must not move XAML focus.");

			// The browser's move, which a synthetic key press doesn't make.
			await FocusEnableButtonInDomAsync();
			cancelled = await PressTabAsync(shift: false);
			Assert.IsTrue(cancelled, "A Tab from the button goes to the app.");
			Assert.IsTrue(IsInside(FocusedElement(), TestServices.WindowHelper.XamlRoot.Content!), "Tab from the button must go to the app's first control.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the button.");

			Assert.IsTrue(second.Focus(FocusState.Keyboard), "The control must accept the focus.");
			cancelled = await PressTabAsync(shift: true);
			Assert.IsTrue(cancelled, "Later Tabs from <body> go to the app.");
			Assert.AreSame(first, FocusedElement(), "Shift+Tab from <body> must move XAML focus back.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Accessibility_Turned_Off_Again_Then_First_Tab_Stays_In_App()
		{
			await EnsureAccessibilityEnabledAsync();
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, last } });
			await UITestHelper.WaitFor(IsEnableButtonPresent, timeoutMS: 5000, message: "The enable button must come back once accessibility is off.");
			await FocusWithDomOnBodyAsync(first, markPageUsed: false);

			Assert.IsTrue(await PressTabAsync(shift: false), "The page has had input: its first Tab isn't the browser's any more.");
			Assert.AreSame(last, FocusedElement(), "Tab must move focus in the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_App_Tab_Order_Ends_Then_Tab_Leaves_Through_Enable_Button(bool shift)
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, last } });
			var edge = shift ? first : last;
			await FocusWithDomOnBodyAsync(edge);

			var cancelled = await PressTabAsync(shift);
			Assert.AreSame(edge, FocusedElement(), "The app's tab order ends here: XAML focus must not move.");
			Assert.IsTrue(cancelled, "The browser's own Tab from <body> would start at the page's edge: the runtime moves DOM focus itself.");
			Assert.AreEqual(shift ? ButtonId : EndStopId, GetActiveElementId(), "DOM focus must be on the button on that side of the app.");

			cancelled = await PressTabAsync(shift);
			Assert.IsFalse(cancelled, $"From the button, the next {(shift ? "Shift+Tab" : "Tab")} must leave the page: no keyboard trap.");
			Assert.AreSame(edge, FocusedElement(), "Leaving the page must not move XAML focus.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Tab_Order_Ends_In_TextBox_Then_Tab_Leaves_Through_Enable_Button()
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new TextBox { Text = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, last } });
			Assert.IsTrue(last.Focus(FocusState.Keyboard), "The TextBox must accept the focus.");
			await UITestHelper.WaitFor(() => GetActiveElementTagName() is "INPUT" or "TEXTAREA", timeoutMS: 3000, message: "DOM focus must reach the TextBox's input.");

			// The TextBox's hidden input cancels the browser's Tab itself, so the runtime has to move DOM focus out of the app.
			await PressTabAsync(shift: false);
			Assert.AreEqual(EndStopId, GetActiveElementId(), "Past a last TextBox, DOM focus must move to the button, or Tab can't leave the app.");
			// Its input lost DOM focus, so the TextBox lets go of XAML focus too: keys can't reach it unseen.
			Assert.AreNotSame(last, FocusedElement(), "The TextBox must not keep XAML focus once DOM focus left its input.");

			var cancelled = await PressTabAsync(shift: false);
			Assert.IsFalse(cancelled, "From the button, the next Tab must leave the page: no keyboard trap.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[DataRow("Control", "ControlLeft")]
		[DataRow("Shift", "ShiftLeft")]
		[DataRow("Alt", "AltLeft")]
		[DataRow("Meta", "MetaLeft")]
		public async Task When_Modifier_Pressed_Alone_Then_First_Tab_Still_Reaches_Enable_Button(string key, string code)
		{
			await ResetToUnusedPageAsync();
			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			await UITestHelper.Load(new StackPanel { Children = { first, second } });
			await FocusWithDomOnBodyAsync(first, markPageUsed: false);

			// A screen reader user presses Ctrl to silence speech before tabbing: a modifier alone isn't use of the page.
			InvokeBrowserJs(
				"(function(){" +
				$"const init = {{ key: '{key}', code: '{code}', bubbles: true, cancelable: true }};" +
				"document.body.dispatchEvent(new KeyboardEvent('keydown', init));" +
				"document.body.dispatchEvent(new KeyboardEvent('keyup', init));" +
				"return 'ok';" +
				"})()");
			await UITestHelper.WaitForIdle();

			var cancelled = await PressTabAsync(shift: false);
			Assert.IsFalse(cancelled, $"After {key} alone, the first Tab of the page still belongs to the browser, which moves DOM focus to the hidden button.");
			Assert.AreSame(first, FocusedElement(), "The browser's Tab must not move XAML focus.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_Into_Page_Then_App_Gets_Focus(bool shift)
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var middle = new Button { Content = "Middle" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, middle, last } });
			await FocusWithDomOnBodyAsync(shift ? first : last);

			await LeaveAppAsync(shift);
			await ComeBackIntoPageAsync(shift);

			Control expected = shift ? last : first;
			Assert.AreSame(expected, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} coming back into the page must reach the app's {(shift ? "last" : "first")} control.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must not stay on a hidden tab stop once XAML focus is in the app.");

			var cancelled = await PressTabAsync(shift);
			Assert.IsTrue(cancelled, "The next Tab goes to the app.");
			Assert.AreSame(middle, FocusedElement(), "The next Tab must move on inside the app, not leave it again.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Tab_Leaves_And_Comes_Back_Twice_Then_App_Gets_Focus_Each_Time()
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, last } });
			await FocusWithDomOnBodyAsync(last);

			// Out past the end and back in with Tab.
			await LeaveAppAsync(shift: false);
			await ComeBackIntoPageAsync(shift: false);
			Assert.AreSame(first, FocusedElement(), "The first time back, Tab must reach the app's first control.");

			// Out past the start and back in with Shift+Tab.
			await LeaveAppAsync(shift: true);
			await ComeBackIntoPageAsync(shift: true);
			Assert.AreSame(last, FocusedElement(), "The second time back, Shift+Tab must reach the app's last control.");

			await LeaveAppAsync(shift: false);
			await ComeBackIntoPageAsync(shift: false);
			Assert.AreSame(first, FocusedElement(), "The third time back, Tab must reach the app's first control.");
			Assert.IsTrue(await PressTabAsync(shift: false), "The next Tab goes to the app.");
			Assert.AreSame(last, FocusedElement(), "The next Tab must move on inside the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Is_Between_Page_Content_Then_Tab_Passes_Through_Both_Ways()
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var middle = new Button { Content = "Middle" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, middle, last } });
			AddPageContentAroundApp();
			try
			{
				await FocusWithDomOnBodyAsync(last);

				// Forward out: past the app's last control to the button, then to the page content after the app.
				await PressTabPastAppEdgeAsync(shift: false);
				Assert.IsFalse(await PressTabAsync(shift: false), "From the button, Tab must leave the app.");
				await FocusPageContentAsync(beforeApp: false);

				// Shift+Tab on the page content after the app is the browser's, which brings focus back to the app's last control.
				Assert.IsFalse(await PressTabAsync(shift: true), "Shift+Tab on page content outside the app is the browser's.");
				Assert.AreSame(last, FocusedElement(), "Shift+Tab outside the app must not move XAML focus.");
				await FocusEnableButtonStopAsync(EndStopId);
				Assert.IsTrue(await PressTabAsync(shift: true), "Shift+Tab from the button is the app's.");
				Assert.AreSame(last, FocusedElement(), "Shift+Tab into the app from the content after it must reach its last control.");
				Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must not stay on the button once XAML focus is in the app.");
				Assert.IsTrue(await PressTabAsync(shift: true), "The next Shift+Tab goes to the app.");
				Assert.AreSame(middle, FocusedElement(), "The next Shift+Tab must move on inside the app.");
				await PressTabAsync(shift: true);
				Assert.AreSame(first, FocusedElement(), "Shift+Tab must reach the app's first control.");

				// Backward out: past the app's first control to the button, then to the page content before the app.
				await PressTabPastAppEdgeAsync(shift: true);
				Assert.IsFalse(await PressTabAsync(shift: true), "From the button, Shift+Tab must leave the app.");
				await FocusPageContentAsync(beforeApp: true);

				// Tab on the page content before the app is the browser's, which brings focus to the app's first control.
				Assert.IsFalse(await PressTabAsync(shift: false), "Tab on page content outside the app is the browser's.");
				await FocusEnableButtonStopAsync(ButtonId);
				Assert.IsTrue(await PressTabAsync(shift: false), "Tab from the button is the app's.");
				Assert.AreSame(first, FocusedElement(), "Tab into the app from the content before it must reach its first control.");
				Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must not stay on the button once XAML focus is in the app.");
				Assert.IsTrue(await PressTabAsync(shift: false), "The next Tab goes to the app.");
				Assert.AreSame(middle, FocusedElement(), "The next Tab must move on inside the app.");
			}
			finally
			{
				RemovePageContentAroundApp();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow("CheckBox", false)]
		[DataRow("TextBox", false)]
		[DataRow("TextBox", true)]
		public async Task When_Tab_Comes_Back_With_Dialog_Open_Then_Focus_Stays_In_Dialog(string focusedControl, bool shift)
		{
			DisableAccessibility();
			var textBox = new TextBox();
			var dialog = new TestDialog(textBox);
			await dialog.ShowAsync(async () =>
			{
				Control control = focusedControl == "TextBox" ? textBox : dialog.CheckBox1;
				Assert.IsTrue(control.Focus(FocusState.Keyboard), "The control in the dialog must accept the focus.");
				await UITestHelper.WaitForIdle();

				// A click on the browser's address bar. A TextBox loses XAML focus with its hidden input.
				await ClickBrowserUiAsync();
				await ComeBackIntoPageAsync(shift);

				Control expected = focusedControl == "CheckBox" ? dialog.CheckBox1 : shift ? dialog.Cancel : textBox;
				Assert.AreSame(expected, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} coming back into the page must keep focus in the dialog, not reach the page behind it.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_With_Two_Dialogs_Open_Then_Focus_Goes_Into_The_Top_One(bool shift)
		{
			DisableAccessibility();
			var lower = new TestDialog();
			var textBox = new TextBox();
			var upper = new TestDialog(textBox);
			await lower.ShowAsync(async () => await upper.ShowAsync(async () =>
			{
				Assert.IsTrue(textBox.Focus(FocusState.Keyboard), "The TextBox in the top dialog must accept the focus.");
				await UITestHelper.WaitForIdle();

				await ClickBrowserUiAsync();
				await ComeBackIntoPageAsync(shift);

				Control expected = shift ? upper.Cancel : textBox;
				Assert.AreSame(expected, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} coming back into the page must reach the top dialog, not the one below it or the page.");
			}, loadPage: false));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_With_Dialog_That_Is_Its_Only_Tab_Stop_Then_Dialog_Gets_Focus(bool shift)
		{
			DisableAccessibility();
			await UITestHelper.Load(new Button { Content = "Behind" });
			var dialog = new ContentDialog { Title = "Dialog", Content = new TextBlock { Text = "Message" }, IsTabStop = true, XamlRoot = TestServices.WindowHelper.XamlRoot };
			var showOperation = dialog.ShowAsync();
			try
			{
				await UITestHelper.WaitFor(() => dialog.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the dialog.");
				await UITestHelper.WaitForIdle();
				// Nothing focused, as after a TextBox lost focus to the browser.
				VisualTree.GetFocusManagerForElement(dialog)!.ClearFocus();
				await ClickBrowserUiAsync();
				await ComeBackIntoPageAsync(shift);

				Assert.AreSame(dialog, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} coming back into the page must reach the dialog, its only tab stop.");
			}
			finally
			{
				dialog.Hide();
				await showOperation;
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Tab_Comes_Back_With_Flyout_Open_Then_Focus_Goes_Into_It()
		{
			DisableAccessibility();
			var opener = new Button { Content = "Opener" };
			var textBox = new TextBox();
			var flyout = new Flyout { Content = new StackPanel { Children = { textBox, new Button { Content = "In flyout" } } } };
			await UITestHelper.Load(new StackPanel { Children = { opener, new Button { Content = "Behind" } } });
			AddPageContentAroundApp();
			try
			{
				flyout.ShowAt(opener);
				await UITestHelper.WaitFor(() => textBox.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the flyout.");
				Assert.IsTrue(textBox.Focus(FocusState.Keyboard), "The TextBox in the flyout must accept the focus.");
				await UITestHelper.WaitForIdle();

				// A click on page content outside the app: the window keeps focus, so the flyout stays open.
				await FocusPageContentAsync(beforeApp: true);
				Assert.IsTrue(flyout.IsOpen, "A click outside the app's canvas doesn't reach the app, so the flyout must stay open.");

				Assert.IsFalse(await PressTabAsync(shift: false), "Tab on page content outside the app is the browser's.");
				await EnterAppAsync(shift: false);

				Assert.AreSame(textBox, FocusedElement(), "Tab into the app with a flyout open must reach the flyout, not the page behind it.");
			}
			finally
			{
				flyout.Hide();
				RemovePageContentAroundApp();
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_With_Empty_Flyout_Over_Dialog_Then_Focus_Goes_Into_Dialog(bool shift)
		{
			DisableAccessibility();
			var dialog = new TestDialog();
			var flyout = new Flyout { Content = new TextBlock { Text = "Only text" } };
			await dialog.ShowAsync(async () =>
			{
				AddPageContentAroundApp();
				try
				{
					flyout.ShowAt(dialog.CheckBox1);
					await UITestHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 5000, message: "Timed out waiting for the flyout.");
					await UITestHelper.WaitForIdle();

					// Nothing focused, as after a TextBox lost focus to the browser.
					VisualTree.GetFocusManagerForElement(dialog.CheckBox1)!.ClearFocus();
					await FocusPageContentAsync(beforeApp: !shift);
					await EnterAppAsync(shift);

					Control expected = shift ? dialog.Cancel : dialog.CheckBox1;
					Assert.AreSame(expected, FocusedElement(), "The flyout has nothing to focus: Tab into the app must go on to the dialog under it, not to the page behind both.");

					await PressTabAsync(shift);
					Assert.IsTrue(IsInside(FocusedElement(), dialog.Dialog), "The next Tab must stay in the dialog.");
				}
				finally
				{
					flyout.Hide();
					RemovePageContentAroundApp();
					await UITestHelper.WaitForIdle();
				}
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Tab_Comes_Back_With_Light_Dismiss_TeachingTip_Open_Then_App_Gets_Focus()
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var target = new Button { Content = "Target" };
			var tip = new TeachingTip { Title = "Tip", Subtitle = "Only text", IsLightDismissEnabled = true, Target = target };
			await UITestHelper.Load(new StackPanel { Children = { first, target, tip } });
			AddPageContentAroundApp();
			try
			{
				tip.IsOpen = true;
				await UITestHelper.WaitFor(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot).Count >= 2, timeoutMS: 5000,
					message: "Timed out waiting for the TeachingTip and its light-dismiss layer.");
				await UITestHelper.WaitForIdle();

				// Nothing focused, as after a TextBox lost focus to the browser.
				VisualTree.GetFocusManagerForElement(first)!.ClearFocus();
				await FocusPageContentAsync(beforeApp: true);
				await EnterAppAsync(shift: false);

				Assert.IsTrue(tip.IsOpen, "The TeachingTip must stay open.");
				Assert.AreSame(first, FocusedElement(), "The TeachingTip's light-dismiss layer has nothing to focus: Tab into the app must go on, here to its first control.");
			}
			finally
			{
				tip.IsOpen = false;
				RemovePageContentAroundApp();
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_With_Dialog_Without_Tab_Stops_Then_Page_Behind_Stays_Unfocused(bool shift)
		{
			DisableAccessibility();
			var behind = new Button { Content = "Behind" };
			await UITestHelper.Load(behind);
			var dialog = new ContentDialog { Title = "Dialog", Content = new TextBlock { Text = "Message" }, XamlRoot = TestServices.WindowHelper.XamlRoot };
			var showOperation = dialog.ShowAsync();
			try
			{
				await UITestHelper.WaitFor(() => dialog.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the dialog.");
				await UITestHelper.WaitForIdle();
				VisualTree.GetFocusManagerForElement(dialog)!.ClearFocus();
				await ClickBrowserUiAsync();
				await ComeBackIntoPageAsync(shift);

				var focused = FocusedElement();
				Assert.IsTrue(focused is null || IsInside(focused, dialog),
					$"The dialog has nothing to focus, so nothing gets focus, as when it opened; never the page behind it. Focused: {focused}.");
			}
			finally
			{
				dialog.Hide();
				await showOperation;
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Comes_Back_With_MenuFlyout_Open_Then_Focus_Goes_To_An_Item(bool shift)
		{
			DisableAccessibility();
			var opener = new Button { Content = "Opener" };
			var firstItem = new MenuFlyoutItem { Text = "First item" };
			var lastItem = new MenuFlyoutItem { Text = "Last item" };
			var menu = new MenuFlyout { Items = { firstItem, lastItem } };
			await UITestHelper.Load(new StackPanel { Children = { opener, new Button { Content = "Behind" } } });
			AddPageContentAroundApp();
			try
			{
				menu.ShowAt(opener);
				await UITestHelper.WaitFor(() => lastItem.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the menu.");
				await UITestHelper.WaitForIdle();

				// Nothing focused, as after a TextBox lost focus to the browser.
				VisualTree.GetFocusManagerForElement(opener)!.ClearFocus();
				await FocusPageContentAsync(beforeApp: !shift);
				await EnterAppAsync(shift);

				Assert.AreSame(shift ? lastItem : firstItem, FocusedElement(), $"{(shift ? "Shift+Tab" : "Tab")} into the app with a menu open must reach its {(shift ? "last" : "first")} item.");
			}
			finally
			{
				menu.Hide();
				RemovePageContentAroundApp();
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(ButtonId, "outside")]
		[DataRow(ButtonId, "script")]
		[DataRow(ButtonId, "inside")]
		[DataRow(EndStopId, "outside")]
		[DataRow(EndStopId, "script")]
		[DataRow(EndStopId, "inside")]
		public async Task When_Enable_Button_Gets_Focus_Then_It_Keeps_It_And_Is_Visible(string id, string from)
		{
			DisableAccessibility();
			var textBox = new TextBox();
			await UITestHelper.Load(new StackPanel { Children = { new Button { Content = "First" }, textBox, new Button { Content = "Last" } } });
			AddPageContentAroundApp();
			try
			{
				Assert.AreEqual("hidden", GetVisibility(id), "Without focus, the button must not cover the app.");
				switch (from)
				{
					case "outside":
						// Tab from page content outside the app: before it to the first button, after it to the second.
						await FocusPageContentAsync(beforeApp: id == ButtonId);
						break;
					case "inside":
						Assert.IsTrue(textBox.Focus(FocusState.Keyboard), "The TextBox must accept the focus.");
						await UITestHelper.WaitFor(() => GetActiveElementId() == "uno-input", timeoutMS: 5000, message: "DOM focus must be on the TextBox's input.");
						break;
					default:
						Assert.AreEqual("BODY", GetActiveElementTagName(), "Nothing must be focused in the DOM.");
						break;
				}

				// Tab, or a script or a screen reader that moves focus with its cursor.
				await FocusEnableButtonStopAsync(id);

				Assert.AreEqual(id, GetActiveElementId(), "Focus must stay on the button, so it can be read and activated.");
				Assert.AreEqual("visible", GetVisibility(id), "A focused button must be visible: Enter goes to it.");
			}
			finally
			{
				RemovePageContentAroundApp();
				await UITestHelper.WaitForIdle();
			}

			// :focus doesn't match in a page without the system focus, so there the rule itself is checked.
			static string GetVisibility(string id) => InvokeBrowserJs(
				"(function(){" +
				$"const b = document.getElementById('{id}'); const r = b.getBoundingClientRect();" +
				"if (document.activeElement === b && !document.hasFocus()) {" +
				"return [...document.styleSheets].some(s => { try { return [...s.cssRules].some(c => c.selectorText && c.selectorText.includes('#' + b.id + ':focus')); } catch { return false; } }) ? 'visible' : 'hidden'; }" +
				"return r.width > 50 && r.height > 20 && document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2) === b ? 'visible' : 'hidden';" +
				"})()");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Tab_Pressed_With_End_Button_Focused_Then_Shift_Tab_Enters_App(bool shift)
		{
			DisableAccessibility();
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { new Button { Content = "First" }, last } });
			// Put there by a screen reader's cursor: focus stays on the button.
			await FocusEnableButtonStopAsync(EndStopId);
			Assert.AreEqual(EndStopId, GetActiveElementId(), "DOM focus must stay on the end button.");

			var cancelled = await PressTabAsync(shift);
			if (shift)
			{
				Assert.IsTrue(cancelled, "Shift+Tab on the end button is the app's.");
				Assert.AreSame(last, FocusedElement(), "Shift+Tab on the end button must go to the app's last control.");
				Assert.AreNotEqual(EndStopId, GetActiveElementId(), "DOM focus must leave the end button.");
			}
			else
			{
				Assert.IsFalse(cancelled, "Tab on the end button is the browser's: it leaves the page.");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(ButtonId)]
		[DataRow(EndStopId)]
		public async Task When_Control_Clicked_With_Enable_Button_Focused_Then_Keys_Go_To_The_Control(string id)
		{
			DisableAccessibility();
			var clicks = 0;
			var clicked = new Button { Content = "Clicked" };
			clicked.Click += (_, _) => clicks++;
			var next = new Button { Content = "Next" };
			await UITestHelper.Load(new StackPanel { Children = { new Button { Content = "First" }, clicked, next } });
			await FocusEnableButtonStopAsync(id);
			Assert.AreEqual(id, GetActiveElementId(), "The enable button must have the focus.");

			await ClickAsync(clicked);
			Assert.AreEqual(1, clicks, "The click must reach the control.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "The click must take the focus from the enable button.");

			await PressAsync(("keydown", "Enter", false), ("keyup", "Enter", false));
			Assert.AreEqual(2, clicks, "Enter must click the control that has the focus.");
			Assert.IsTrue(IsEnableButtonPresent(), "Enter must not turn accessibility on.");

			await PressTabAsync(shift: false);
			Assert.AreSame(next, FocusedElement(), "Tab must move on from the clicked control.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Shortcut_On_Tab_Runs_At_The_End_Of_The_App_Then_Focus_Stays()
		{
			DisableAccessibility();
			var other = new Button { Content = "Other" };
			var last = new Button { Content = "Last" };
			var invoked = 0;
			var accelerator = new KeyboardAccelerator { Key = VirtualKey.Tab, Modifiers = VirtualKeyModifiers.Control };
			accelerator.Invoked += (_, e) =>
			{
				invoked++;
				e.Handled = true;
			};

			// On the focused control it would handle the key before Tab gets to the end of the app.
			other.KeyboardAccelerators.Add(accelerator);
			await UITestHelper.Load(new StackPanel { Children = { other, last } });
			await FocusWithDomOnBodyAsync(last);

			await PressTabAsync(shift: false, ctrl: true);

			Assert.AreEqual(1, invoked, "Ctrl+Tab must run the shortcut.");
			Assert.AreSame(last, FocusedElement(), "XAML focus must stay on the control.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must not leave the app for the enable button.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(ButtonId, false)]
		[DataRow(EndStopId, true)]
		public async Task When_Ctrl_Tab_Pressed_On_Enable_Button_Then_App_Is_Not_Entered(string id, bool shift)
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, new Button { Content = "Middle" }, last } });
			await FocusEnableButtonStopAsync(id);

			await PressTabAsync(shift, ctrl: true);

			Assert.AreEqual(id, GetActiveElementId(), "Only Tab and Shift+Tab go from the button into the app.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Hosts_Native_Element_Then_End_Button_Stays_Last()
		{
			DisableAccessibility();

			// An app that hosts its first native element after it started.
			InvokeBrowserJs("(function(){window.unoTestHost = document.getElementById('uno-native-element-host'); window.unoTestHost?.remove(); return 'ok';})()");
			try
			{
				using var native = BrowserHtmlElement.CreateHtmlElement("input");

				Assert.AreEqual("true", InvokeBrowserJs($"(function(){{const host = document.getElementById('uno-native-element-host'); return String(!!(host.compareDocumentPosition(document.getElementById('{EndStopId}')) & Node.DOCUMENT_POSITION_FOLLOWING));}})()"),
					"The end button must come after the hosted elements, or Shift+Tab coming back into the page lands in them.");
			}
			finally
			{
				InvokeBrowserJs("(function(){if (window.unoTestHost) { document.getElementById('uno-native-element-host')?.replaceWith(window.unoTestHost); delete window.unoTestHost; } return 'ok';})()");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow("input")]
		[DataRow("div")]
		[DataRow("iframe")]
		public async Task When_Control_Hosts_Native_Element_Then_Tab_Goes_Through_It_Both_Ways(string kind)
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync(kind);
			var first = new Button { Content = "First" };
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, host, last } });
			await WaitForNativeElementAsync(native);
			await FocusWithDomOnBodyAsync(first);

			await PressTabAsync(shift: false);
			Assert.AreSame(host, FocusedElement(), "Tab must reach the control that hosts the native element.");
			await PressTabAsync(shift: false);
			Assert.IsTrue(HasNativeFocus(native, "first"), "The next Tab must go into the native element, to its first tab stop.");
			Assert.AreSame(host, FocusedElement(), "The control that hosts the native element keeps XAML focus.");
			if (kind != "iframe")
			{
				Assert.IsFalse(await PressTabAsync(shift: false), "Tab inside the native element is the browser's.");
			}

			await TabOutOfNativeElementAsync(native, forward: true);
			Assert.AreSame(last, FocusedElement(), "Tab past the native element must go on to the next control.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the native element.");

			await PressTabAsync(shift: true);
			Assert.IsTrue(HasNativeFocus(native, "last"), "Shift+Tab must go into the native element, to its last tab stop.");
			await TabOutOfNativeElementAsync(native, forward: false);
			Assert.AreSame(host, FocusedElement(), "Shift+Tab past the native element must reach the control that hosts it.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the native element.");
			await PressTabAsync(shift: true);
			Assert.AreSame(first, FocusedElement(), "Shift+Tab must go on to the previous control.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Native_Element_Has_No_Focusable_Host_Then_Tab_Reaches_It_In_Its_Place()
		{
			DisableAccessibility();
			var atStart = await CreateNativeElementAsync("input");
			var middle2 = await CreateNativeElementAsync("div");
			var middle1 = await CreateNativeElementAsync("input");
			var atEnd = await CreateNativeElementAsync("input");
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { HostLoose(atStart), first, HostLoose(middle1), HostLoose(middle2), last, HostLoose(atEnd) } });

			await FocusEnableButtonStopAsync(ButtonId);
			await PressTabAsync(shift: false);
			Assert.IsTrue(HasNativeFocus(atStart, "first"), "With no control before it, it must be the app's first tab stop.");
			await TabOutOfNativeElementAsync(atStart, forward: true);
			Assert.AreSame(first, FocusedElement(), "Tab must go on to the control after it.");
			await PressTabAsync(shift: false);
			Assert.IsTrue(HasNativeFocus(middle1, "first"), "It must come right after the control before it.");
			await TabOutOfNativeElementAsync(middle1, forward: true);
			Assert.IsTrue(HasNativeFocus(middle2, "first"), "The next native element comes after it.");
			await TabOutOfNativeElementAsync(middle2, forward: true);
			Assert.AreSame(last, FocusedElement(), "Tab must go on to the control after them.");
			await PressTabAsync(shift: false);
			Assert.IsTrue(HasNativeFocus(atEnd, "first"), "With no control after it, it must be the app's last tab stop.");
			await TabOutOfNativeElementAsync(atEnd, forward: true);
			Assert.AreEqual(EndStopId, GetActiveElementId(), "Past it, Tab must reach the end button.");

			await PressTabAsync(shift: true);
			Assert.IsTrue(HasNativeFocus(atEnd, "last"), "Shift+Tab from the end button must reach the app's last tab stop.");
			await TabOutOfNativeElementAsync(atEnd, forward: false);
			Assert.AreSame(last, FocusedElement(), "Shift+Tab must go on to the control before it.");
			await PressTabAsync(shift: true);
			Assert.IsTrue(HasNativeFocus(middle2, "last"), "Shift+Tab must reach the native element before the control.");
			await TabOutOfNativeElementAsync(middle2, forward: false);
			Assert.IsTrue(HasNativeFocus(middle1, "last"), "Shift+Tab must go on to the previous native element.");
			await TabOutOfNativeElementAsync(middle1, forward: false);
			Assert.AreSame(first, FocusedElement(), "Shift+Tab must go on to the control before them.");
			await PressTabAsync(shift: true);
			Assert.IsTrue(HasNativeFocus(atStart, "last"), "Shift+Tab must reach the app's first tab stop.");
			await TabOutOfNativeElementAsync(atStart, forward: false);
			Assert.AreEqual(ButtonId, GetActiveElementId(), "Past it, Shift+Tab must reach the start button.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow("dialog")]
		[DataRow("flyout")]
		[DataRow("cycle")]
		public async Task When_Native_Element_Has_No_Focusable_Host_Where_Tab_Cycles_Then_Tab_Goes_Through_It(string scope)
		{
			DisableAccessibility();
			var atStart = await CreateNativeElementAsync("input");
			var middle = await CreateNativeElementAsync("input");
			var atEnd = await CreateNativeElementAsync("input");
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			var content = new StackPanel { Children = { HostLoose(atStart), first, HostLoose(middle), last, HostLoose(atEnd) } };
			await LoadInScopeAsync(scope, content, first, async () =>
			{
				await FocusWithDomOnBodyAsync(first);
				await PressTabAsync(shift: false);
				Assert.IsTrue(HasNativeFocus(middle, "first"), "Tab must reach the native element after the control.");
				await TabOutOfNativeElementAsync(middle, forward: true);
				Assert.AreSame(last, FocusedElement(), "Tab must go on to the next control.");
				await PressTabAsync(shift: false);
				Assert.IsTrue(HasNativeFocus(atEnd, "first"), "Tab must reach the last native element.");
				await TabOutOfNativeElementAsync(atEnd, forward: true);
				Assert.IsTrue(HasNativeFocus(atStart, "first"), "Tab must cycle to the first tab stop, a native element.");
				await TabOutOfNativeElementAsync(atStart, forward: true);
				Assert.AreSame(first, FocusedElement(), "Tab must go on to the first control.");

				await PressTabAsync(shift: true);
				Assert.IsTrue(HasNativeFocus(atStart, "last"), "Shift+Tab must reach the native element before the control.");
				await TabOutOfNativeElementAsync(atStart, forward: false);
				Assert.IsTrue(HasNativeFocus(atEnd, "last"), "Shift+Tab must cycle to the last tab stop, a native element.");
				await TabOutOfNativeElementAsync(atEnd, forward: false);
				Assert.AreSame(last, FocusedElement(), "Shift+Tab must go on to the last control.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Native_Elements_Are_Around_Controls_Where_Tab_Cycles_Then_Tab_Stays_In_The_Cycle()
		{
			DisableAccessibility();
			var before = await CreateNativeElementAsync("input");
			var after = await CreateNativeElementAsync("input");
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			var cycle = new StackPanel { TabFocusNavigation = KeyboardNavigationMode.Cycle, Children = { first, last } };
			await UITestHelper.Load(new StackPanel { Children = { HostLoose(before), cycle, HostLoose(after) } });
			await FocusWithDomOnBodyAsync(last);

			await PressTabAsync(shift: false);
			Assert.AreEqual("BODY", GetActiveElementTagName(), "Tab must not go to the native element after the cycle.");
			Assert.AreSame(first, FocusedElement(), "Tab must cycle to the first control.");

			await PressTabAsync(shift: true);
			Assert.AreEqual("BODY", GetActiveElementTagName(), "Shift+Tab must not go to the native element before the cycle.");
			Assert.AreSame(last, FocusedElement(), "Shift+Tab must cycle to the last control.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow("dialog", false)]
		[DataRow("dialog", true)]
		[DataRow("flyout", false)]
		[DataRow("flyout", true)]
		public async Task When_Native_Element_Is_The_Only_Tab_Stop_Of_A_Popup_Then_Tab_Stays_In_It(string scope, bool shift)
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("div");
			var host = HostLoose(native);
			await LoadInScopeAsync(scope, host, host, async () =>
			{
				InvokeBrowserJs("(function(){document.activeElement?.blur(); window.dispatchEvent(new PointerEvent('pointerdown')); return 'ok';})()");
				await PressTabAsync(shift);
				Assert.IsTrue(HasNativeFocus(native, shift ? "last" : "first"), "Tab must reach the native element right after the popup opened.");

				await FocusEnableButtonStopAsync(shift ? EndStopId : ButtonId);
				await PressTabAsync(shift);
				Assert.IsTrue(HasNativeFocus(native, shift ? "last" : "first"), "Coming into the app must reach the native element.");
				await TabOutOfNativeElementAsync(native, forward: !shift);
				Assert.IsTrue(HasNativeFocus(native, shift ? "last" : "first"), "Past its last tab stop, Tab must start over in it.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Host_Is_The_Only_Tab_Stop_Where_Tab_Cycles_Then_Shift_Tab_Goes_Back_Into_Its_Content()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("div");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			await UITestHelper.Load(new StackPanel
			{
				Children = { new Button { Content = "Outside" }, new StackPanel { TabFocusNavigation = KeyboardNavigationMode.Cycle, Children = { host } } },
			});
			await WaitForNativeElementAsync(native);
			await FocusWithDomOnBodyAsync(host);

			await PressTabAsync(shift: true);
			Assert.IsTrue(HasNativeFocus(native, "last"), "Shift+Tab must cycle to the last tab stop in the hosted content.");
			await TabOutOfNativeElementAsync(native, forward: false);
			Assert.AreSame(host, FocusedElement(), "Shift+Tab must go on to the host.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the native element.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Handles_Tab_On_The_Host_Then_Hosted_Content_Is_Not_Entered()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("input");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			var handled = 0;
			host.KeyDown += (_, e) =>
			{
				if (e.Key == VirtualKey.Tab)
				{
					handled++;
					e.Handled = true;
				}
			};
			await UITestHelper.Load(new StackPanel { Children = { host, new Button { Content = "Last" } } });
			await FocusWithDomOnBodyAsync(host);

			await PressTabAsync(shift: false);

			Assert.AreEqual(1, handled, "The app must see the Tab before focus moves.");
			Assert.AreSame(host, FocusedElement(), "XAML focus must stay where the app kept it.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must not go into the hosted content.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Native_Element_Without_Focusable_Host_Is_Scrolled_Out_Then_Tab_Brings_It_Into_View()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("input");
			var first = new Button { Content = "First" };
			var scrollViewer = new ScrollViewer { Height = 110, Content = new StackPanel { Children = { first, new Border { Height = 300 }, HostLoose(native), new Border { Height = 300 }, new Button { Content = "Last" } } } };
			await UITestHelper.Load(scrollViewer);
			await FocusWithDomOnBodyAsync(first);

			await PressTabAsync(shift: false);

			Assert.IsTrue(HasNativeFocus(native, "first"), "Tab must reach the native element.");
			await UITestHelper.WaitFor(() => scrollViewer.VerticalOffset > 200, timeoutMS: 3000, message: "Focus must not go to an element that can't be seen.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Cancels_Shift_Tab_On_The_Host_Then_Hosted_Content_Is_Not_Entered()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("input");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			var cancellations = 0;
			host.LosingFocus += (_, e) => e.Cancel = e.NewFocusedElement is not null && ++cancellations > 0;
			await UITestHelper.Load(new StackPanel { Children = { new Button { Content = "First" }, host } });
			await WaitForNativeElementAsync(native);
			await FocusWithDomOnBodyAsync(host);

			await PressTabAsync(shift: true);

			Assert.AreEqual(1, cancellations, "The app must have cancelled the focus change.");
			Assert.AreSame(host, FocusedElement(), "XAML focus must stay where the app kept it.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "The hosted content comes after the control: Shift+Tab must not go into it.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(true, false)]
		[DataRow(true, true)]
		[DataRow(false, false)]
		[DataRow(false, true)]
		public async Task When_Dialog_Opens_With_Focus_In_Hosted_Content_Then_Tab_Goes_Into_The_Dialog(bool focusableHost, bool shift)
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("input");
			var host = new ContentControl { Width = 200, Height = 50, Content = native, IsTabStop = focusableHost };
			await UITestHelper.Load(new StackPanel { Children = { new Button { Content = "Before" }, host, new Button { Content = "After" } } });
			await WaitForNativeElementAsync(native);
			native.ExecuteJavascript("element.focus()");
			await UITestHelper.WaitForIdle();

			var dialog = new TestDialog();
			await dialog.ShowAsync(async () =>
			{
				Assert.IsTrue(HasNativeFocus(native, "first"), "The dialog must open with DOM focus in the hosted content behind it.");

				await TabOutOfNativeElementAsync(native, forward: !shift);

				Assert.IsTrue(IsInside(FocusedElement(), dialog.Dialog), $"Tab must go on in the dialog, not on the page behind it. Focused: {FocusedElement()}.");
				Assert.AreEqual("BODY", GetActiveElementTagName(), "DOM focus must leave the hosted content behind the dialog.");
			}, loadPage: false);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Tab_Pressed_Inside_Hosted_Content_Then_App_Sees_It(bool handle)
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("textarea");
			var editor = new ContentControl { Width = 200, Height = 50, Content = native };
			var tabs = 0;
			editor.KeyDown += (_, e) =>
			{
				if (e.Key == VirtualKey.Tab)
				{
					tabs++;
					e.Handled = handle;
				}
			};
			await UITestHelper.Load(new StackPanel { Children = { editor, new Button { Content = "Last" } } });
			await FocusWithDomOnBodyAsync(editor);
			native.ExecuteJavascript("element.focus()");
			await UITestHelper.WaitForIdle();

			var cancelled = await PressTabAsync(shift: false);

			Assert.AreEqual(1, tabs, "The control that hosts the content must see the Tab, such as an editor that indents with it.");
			// With threads the app answers after the key event, too late to cancel the browser's Tab.
			Assert.AreEqual(handle && !IsThreaded(), cancelled, "The browser's Tab must be cancelled only if the app handled the key.");
			Assert.AreSame(editor, FocusedElement(), "XAML must not move focus for a Tab inside hosted content.");
			Assert.IsTrue(HasNativeFocus(native, "first"), "Only the browser moves focus inside hosted content.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Ctrl_Tab_Pressed_On_The_Host_Then_Hosted_Content_Is_Not_Entered()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("input");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			await UITestHelper.Load(new StackPanel { Children = { host, new Button { Content = "Last" } } });
			await FocusWithDomOnBodyAsync(host);

			await PressTabAsync(shift: false, ctrl: true);

			Assert.IsFalse(HasNativeFocus(native, "first"), "Only Tab and Shift+Tab go into hosted content.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Hosted_Content_Has_Positive_TabIndex_Then_Tab_Stops_Around_It_Follow()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("div");
			native.SetHtmlContent("<input data-stop='first' tabindex='2'><button data-stop='last'>1</button>");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			await UITestHelper.Load(new StackPanel { Children = { host, new Button { Content = "Last" } } });
			await FocusWithDomOnBodyAsync(host);
			await PressTabAsync(shift: false);
			Assert.IsTrue(HasNativeFocus(native, "first"), "Tab must go into the hosted content.");

			// The browser visits positive values in order, page-wide: a tab stop with another value wouldn't be next.
			const string guards = "return element.previousElementSibling.tabIndex + ',' + element.nextElementSibling.tabIndex;";
			Assert.AreEqual("2,2", native.ExecuteJavascript(guards), "The tab stops around the content must have the focused element's tabindex.");
			native.ExecuteJavascript("element.querySelector('[data-stop=last]').focus()");
			Assert.AreEqual("0,0", native.ExecuteJavascript(guards), "They must follow the focus inside the content.");
			native.ExecuteJavascript("element.querySelector('[data-stop=first]').focus(); document.activeElement.blur()");
			Assert.AreEqual("0,0", native.ExecuteJavascript(guards), "Without the focus in the content, they must not come before the rest of the page.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Hosted_Content_Has_No_Tab_Stop_Then_Tab_Goes_Past_It()
		{
			DisableAccessibility();
			var native = await CreateNativeElementAsync("div");
			native.SetHtmlContent("<span>text</span><input disabled><button hidden>hidden</button>");
			var host = new ContentControl { Width = 200, Height = 50, Content = native };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { host, last } });
			await FocusWithDomOnBodyAsync(host);

			await PressTabAsync(shift: false);
			Assert.AreSame(last, FocusedElement(), "With nothing to focus in the native element, Tab must go on to the next control.");
			await PressTabAsync(shift: true);
			Assert.AreSame(host, FocusedElement(), "Shift+Tab must reach the control again.");
			Assert.AreEqual("BODY", GetActiveElementTagName(), "Nothing in the native element may take DOM focus.");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		[DataRow("GettingFocus", false)]
		[DataRow("GettingFocus", true)]
		[DataRow("LosingFocus", false)]
		[DataRow("LosingFocus", true)]
		public async Task When_App_Cancels_Focus_Change_Then_Tab_Stays_In_App(string cancelledIn, bool shift)
		{
			DisableAccessibility();
			var first = new Button { Content = "First" };
			var last = new Button { Content = "Last" };
			await UITestHelper.Load(new StackPanel { Children = { first, last } });
			var (from, to) = shift ? (last, first) : (first, last);
			await FocusWithDomOnBodyAsync(from);
			var cancellations = 0;
			void OnGettingFocus(UIElement sender, GettingFocusEventArgs args) => args.Cancel = ++cancellations > 0;
			void OnLosingFocus(UIElement sender, LosingFocusEventArgs args) => args.Cancel = ++cancellations > 0;
			if (cancelledIn == "GettingFocus")
			{
				to.GettingFocus += OnGettingFocus;
			}
			else
			{
				from.LosingFocus += OnLosingFocus;
			}

			try
			{
				await PressTabAsync(shift);

				Assert.AreEqual(1, cancellations, "The app must have cancelled the focus change.");
				Assert.AreSame(from, FocusedElement(), "A cancelled focus change must leave XAML focus where it is.");
				Assert.AreEqual("BODY", GetActiveElementTagName(), "The app's tab order hasn't ended: DOM focus must not go to a button.");
			}
			finally
			{
				to.GettingFocus -= OnGettingFocus;
				from.LosingFocus -= OnLosingFocus;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_App_Keeps_Focus_In_TextBox_Then_Tab_Leaves_Its_Input_Focused()
		{
			DisableAccessibility();
			var textBox = new TextBox();
			await UITestHelper.Load(new StackPanel { Children = { textBox, new Button { Content = "Last" } } });
			Assert.IsTrue(textBox.Focus(FocusState.Keyboard), "The TextBox must accept the focus.");
			await UITestHelper.WaitFor(() => GetActiveElementId() == "uno-input", timeoutMS: 5000, message: "DOM focus must be on the TextBox's input.");
			void OnLosingFocus(UIElement sender, LosingFocusEventArgs args) => args.Cancel = true;
			textBox.LosingFocus += OnLosingFocus;
			try
			{
				await PressTabAsync(shift: false);

				Assert.AreSame(textBox, FocusedElement(), "The TextBox must keep XAML focus.");
				Assert.AreEqual("uno-input", GetActiveElementId(), "The TextBox's input must keep DOM focus, or typing no longer reaches it.");
			}
			finally
			{
				textBox.LosingFocus -= OnLosingFocus;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[RequiresFullWindow]
		public async Task When_Tab_Comes_Back_With_Dialog_Open_Then_Enter_Turns_Accessibility_On()
		{
			DisableAccessibility();
			var textBox = new TextBox();
			var dialog = new TestDialog(textBox);
			await dialog.ShowAsync(async () =>
			{
				Assert.IsTrue(textBox.Focus(FocusState.Keyboard), "The TextBox in the dialog must accept the focus.");
				await UITestHelper.WaitForIdle();

				// Tab cycles in the dialog, so the way to a button is through the browser's own UI.
				await ClickBrowserUiAsync();
				await FocusEnableButtonStopAsync(ButtonId);
				await PressAsync(("keydown", "Enter", false), ("keyup", "Enter", false));

				await UITestHelper.WaitFor(() => !IsEnableButtonPresent(), timeoutMS: 5000, message: "Enter on the button must turn accessibility on.");
				Assert.IsFalse(dialog.IsClosed, "Enter on the button must not reach the dialog.");
			});
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27728")]
		[RunsOnUIThread]
		[DataRow(ButtonId, "Enter")]
		[DataRow(ButtonId, " ")]
		[DataRow(ButtonId, "click")]
		[DataRow(EndStopId, "Enter")]
		[DataRow(EndStopId, " ")]
		[DataRow(EndStopId, "click")]
		public async Task When_Enable_Button_Activated_Then_Accessibility_Turns_On(string id, string how)
		{
			DisableAccessibility();
			await UITestHelper.Load(new Button { Content = "Action" });
			var attributes = InvokeBrowserJs($"(function(){{const b = document.getElementById('{id}'); if (!b) {{ return 'missing'; }} return [b.getAttribute('role'), b.getAttribute('aria-label'), b.getAttribute('aria-hidden'), b.tabIndex].join('|');}})()");
			Assert.AreEqual("button|Enable accessibility||0", attributes, "Both enable buttons must be buttons that screen readers can find: role, label, no aria-hidden, a tab stop.");

			if (how == "click")
			{
				InvokeBrowserJs($"(function(){{document.getElementById('{id}').click(); return 'ok';}})()");
			}
			else
			{
				// Focused by a screen reader's cursor, then the key in a later task.
				await FocusEnableButtonStopAsync(id);
				Assert.AreEqual(id, GetActiveElementId(), "The button must keep the focus.");
				await PressAsync(("keydown", how, false), ("keyup", how, false));
			}

			await UITestHelper.WaitFor(() => !IsEnableButtonPresent(), timeoutMS: 5000, message: "Activating an enable button must turn accessibility on.");
			Assert.AreEqual("0", InvokeBrowserJs($"(function(){{return document.getElementById('{EndStopId}') ? '1' : '0';}})()"), "Turning accessibility on must remove both enable buttons.");
		}

		private static async Task<(Button Action, KeyLog Keys)> SetUpAsync()
		{
			DisableAccessibility();
			var action = new Button { Content = "Action" };
			await UITestHelper.Load(new StackPanel { Children = { action } });

			if (!IsEnableButtonPresent())
			{
				Assert.Inconclusive("The app enables accessibility by itself: there is no enable button.");
			}

			// Where a keyboard user ends up: the browser's Tab put DOM focus on the button, later Tabs moved XAML focus.
			Assert.IsTrue(action.Focus(FocusState.Keyboard), "The button must accept the focus.");
			InvokeBrowserJs($"(function(){{document.getElementById('{ButtonId}').focus(); return 'ok';}})()");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(ButtonId, GetActiveElementId(), "DOM focus must be on the enable button.");
			Assert.AreSame(action, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot), "XAML focus must be on the action button.");

			var keys = new KeyLog();
			var root = TestServices.WindowHelper.XamlRoot.Content ?? throw new AssertFailedException("The window has no content.");
			root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((s, e) => keys.Add("KeyDown", e.Key)), handledEventsToo: true);
			root.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((s, e) => keys.Add("KeyUp", e.Key)), handledEventsToo: true);
			return (action, keys);
		}

		private static async Task PressAsync(params (string Type, string Key, bool Repeat)[] events)
		{
			foreach (var (type, key, repeat) in events)
			{
				var code = key switch { " " => "Space", "Enter" => "Enter", _ => "Key" + key.ToUpperInvariant() };
				InvokeBrowserJs(
					"(function(){" +
					$"const init = {{ key: '{key}', code: '{code}', repeat: {(repeat ? "true" : "false")}, bubbles: true, cancelable: true }};" +
					$"(document.activeElement || document.body).dispatchEvent(new KeyboardEvent('{type}', init));" +
					"return 'ok';" +
					"})()");
			}

			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		/// <summary>Presses Tab as the browser delivers it and returns whether its keydown was cancelled.</summary>
		private static async Task<bool> PressTabAsync(bool shift, bool ctrl = false)
		{
			var cancelled = InvokeBrowserJs(
				"(function(){" +
				$"const init = {{ key: 'Tab', code: 'Tab', shiftKey: {(shift ? "true" : "false")}, ctrlKey: {(ctrl ? "true" : "false")}, bubbles: true, cancelable: true }};" +
				"const down = new KeyboardEvent('keydown', init);" +
				"(document.activeElement || document.body).dispatchEvent(down);" +
				"(document.activeElement || document.body).dispatchEvent(new KeyboardEvent('keyup', init));" +
				"return down.defaultPrevented ? '1' : '0';" +
				"})()") == "1";

			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}

			return cancelled;
		}

		/// <summary>A mouse click as the browser delivers it, on the app's canvas.</summary>
		private static async Task ClickAsync(FrameworkElement element)
		{
			var center = element.TransformToVisual(null).TransformPoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
			InvokeBrowserJs(FormattableString.Invariant(
				$"(function(){{const at = {{ clientX: {center.X}, clientY: {center.Y}, pointerId: 1, pointerType: 'mouse', isPrimary: true, bubbles: true, cancelable: true }};") +
				"const target = document.elementFromPoint(at.clientX, at.clientY);" +
				"for (const [type, button, buttons] of [['pointermove', -1, 0], ['pointerdown', 0, 1], ['pointerup', 0, 0]]) {" +
				"target.dispatchEvent(new PointerEvent(type, { ...at, button, buttons })); }" +
				"return 'ok';})()");
			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		private static async Task FocusWithDomOnBodyAsync(Control control, bool markPageUsed = true)
		{
			Assert.IsTrue(control.Focus(FocusState.Keyboard), "The control must accept the focus.");
			await UITestHelper.WaitForIdle();
			InvokeBrowserJs("(function(){if (document.activeElement && document.activeElement !== document.body) { document.activeElement.blur(); } return 'ok';})()");
			if (markPageUsed)
			{
				// Any pointer or key input makes the page used; a pointerdown aimed at the window reaches no app listener.
				InvokeBrowserJs("(function(){window.dispatchEvent(new PointerEvent('pointerdown')); return 'ok';})()");
			}

			await UITestHelper.WaitForIdle();
			Assert.AreEqual("BODY", InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.tagName : '';})()"), "DOM focus must be on <body>.");
			Assert.AreSame(control, FocusedElement(), "XAML focus must be on the control.");
		}

		/// <summary>From the app's first or last control, Tab goes to the button on that side: the way out of the app.</summary>
		private static async Task PressTabPastAppEdgeAsync(bool shift)
		{
			var edge = FocusedElement();
			await PressTabAsync(shift);
			Assert.AreSame(edge, FocusedElement(), "The app's tab order ends here: XAML focus must not move.");
			Assert.AreEqual(shift ? ButtonId : EndStopId, GetActiveElementId(), "DOM focus must be on the button on that side of the app.");
		}

		/// <summary>Tab goes past the app's edge, then on out of the page to the browser's own UI.</summary>
		private static async Task LeaveAppAsync(bool shift)
		{
			await PressTabPastAppEdgeAsync(shift);
			var cancelled = await PressTabAsync(shift);
			Assert.IsFalse(cancelled, $"From the button, the next {(shift ? "Shift+Tab" : "Tab")} must leave the page.");
			await MoveFocusToBrowserUiAsync();
		}

		/// <summary>Tab moves focus on to the browser's own UI: the focused element is blurred, then the window.</summary>
		private static async Task MoveFocusToBrowserUiAsync()
			=> await RunBrowserFocusChangeAsync("if (document.activeElement && document.activeElement !== document.body) { document.activeElement.blur(); } window.dispatchEvent(new FocusEvent('blur'));");

		/// <summary>
		/// A click on the browser's own UI, such as its address bar: the focused element gets a blur event, then the window,
		/// and it stays the document's active element. The app lets go of a TextBox's hidden input then (with threads, later).
		/// </summary>
		private static async Task ClickBrowserUiAsync()
			=> await RunBrowserFocusChangeAsync("const active = document.activeElement; if (active && active !== document.body) { active.dispatchEvent(new FocusEvent('blur')); } window.dispatchEvent(new FocusEvent('blur'));");

		private static async Task RunBrowserFocusChangeAsync(string script)
		{
			InvokeBrowserJs("(function(){" + script + " return 'ok';})()");
			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		/// <summary>
		/// Tab from the browser's own UI brings focus back to the page's first tab stop, Shift+Tab to its last one: the enable
		/// button on that side of the app. The next one goes on into the app.
		/// </summary>
		private static async Task ComeBackIntoPageAsync(bool shift)
		{
			InvokeBrowserJs("(function(){window.dispatchEvent(new FocusEvent('focus')); return 'ok';})()");
			await EnterAppAsync(shift);
		}

		private static async Task EnterAppAsync(bool shift)
		{
			var id = shift ? EndStopId : ButtonId;
			await FocusEnableButtonStopAsync(id);
			Assert.AreEqual(id, GetActiveElementId(), "Tab into the page must stop on the button, the keyboard's way to turn accessibility on.");
			Assert.IsTrue(await PressTabAsync(shift), "The next Tab goes on into the app.");
			Assert.AreNotEqual(id, GetActiveElementId(), "DOM focus must leave the button once Tab went into the app.");
		}

		/// <summary>The browser's Tab move to an enable button, which a synthetic key press doesn't make.</summary>
		private static async Task FocusEnableButtonStopAsync(string id)
		{
			var result = InvokeBrowserJs($"(function(){{const stop = document.getElementById('{id}'); if (!stop) {{ return 'missing'; }} stop.focus(); return 'ok';}})()");
			Assert.AreEqual("ok", result, $"The app must have a tab stop '{id}' for Tab to come back into it.");
			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		/// <summary>A page that hosts the app between other focusable content.</summary>
		private static void AddPageContentAroundApp()
			=> InvokeBrowserJs(
				"(function(){" +
				"const app = document.getElementById('uno-body');" +
				$"const before = document.createElement('button'); before.id = '{BeforeAppId}'; before.textContent = 'Before';" +
				$"const after = document.createElement('button'); after.id = '{AfterAppId}'; after.textContent = 'After';" +
				"app.parentElement.insertBefore(before, app);" +
				"app.parentElement.insertBefore(after, app.nextSibling);" +
				"return 'ok';" +
				"})()");

		private static void RemovePageContentAroundApp()
			=> InvokeBrowserJs($"(function(){{document.getElementById('{BeforeAppId}')?.remove(); document.getElementById('{AfterAppId}')?.remove(); return 'ok';}})()");

		private static async Task FocusPageContentAsync(bool beforeApp)
		{
			var id = beforeApp ? BeforeAppId : AfterAppId;
			InvokeBrowserJs($"(function(){{document.getElementById('{id}').focus(); return 'ok';}})()");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(id, GetActiveElementId(), "DOM focus must be on the page content outside the app.");
		}

		private async Task<BrowserHtmlElement> CreateNativeElementAsync(string kind)
		{
			var native = BrowserHtmlElement.CreateHtmlElement(kind);
			_nativeElements.Add(native);
			switch (kind)
			{
				case "div":
					native.SetHtmlContent("<button data-stop='first'>1</button><button disabled>2</button><button data-stop='last'>3</button>");
					break;
				case "iframe":
					native.SetHtmlAttribute("srcdoc", "<button data-stop='first'>1</button><button data-stop='last'>2</button>");
					break;
			}

			await UITestHelper.WaitForIdle();
			return native;
		}

		private static ContentControl HostLoose(BrowserHtmlElement native) => new() { Width = 200, Height = 50, Content = native, IsTabStop = false };

		/// <summary>Runs a test with the content where Tab cycles: in a dialog or a flyout, or in a panel on the page.</summary>
		private static async Task LoadInScopeAsync(string scope, UIElement content, FrameworkElement loaded, Func<Task> test)
		{
			var opener = new Button { Content = "Opener" };
			var page = new StackPanel { Children = { opener } };
			if (scope == "cycle")
			{
				page.Children.Add(new StackPanel { TabFocusNavigation = KeyboardNavigationMode.Cycle, Children = { content } });
			}

			await UITestHelper.Load(page);
			var dialog = scope == "dialog" ? new ContentDialog { Content = content, XamlRoot = opener.XamlRoot } : null;
			var flyout = scope == "flyout" ? new Flyout { Content = content } : null;
			var showOperation = dialog?.ShowAsync();
			flyout?.ShowAt(opener);
			try
			{
				await UITestHelper.WaitFor(() => loaded.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the content.");
				await UITestHelper.WaitForIdle();

				await test();
			}
			finally
			{
				flyout?.Hide();
				dialog?.Hide();
				if (showOperation is not null)
				{
					await showOperation;
				}

				await UITestHelper.WaitForIdle();
			}
		}

		private static bool IsThreaded()
			=> InvokeBrowserJs("(function(){return String(globalThis.Uno.UI.Runtime.WebAssemblyThreading.isThreadingEnabled());})()") == "true";

		// An iframe's document loads asynchronously.
		private static async Task WaitForNativeElementAsync(BrowserHtmlElement native)
			=> await UITestHelper.WaitFor(() => native.ExecuteJavascript("return String(element.tagName !== 'IFRAME' || !!element.contentDocument?.querySelector('[data-stop=last]'))") == "true", timeoutMS: 5000, message: "The iframe's document must load.");

		/// <summary>Whether DOM focus is on the native element's first (or last) tab stop; an input is its own only one.</summary>
		private static bool HasNativeFocus(BrowserHtmlElement native, string stop)
			=> native.ExecuteJavascript(
				"const active = element.tagName === 'IFRAME' ? (document.activeElement === element ? element.contentDocument.activeElement : null) : document.activeElement;" +
				$"return String(active === element || active?.getAttribute('data-stop') === '{stop}');") == "true";

		/// <summary>The browser's own Tab past the native element's last tab stop, or Shift+Tab past its first one, reaches the element next to it.</summary>
		private static async Task TabOutOfNativeElementAsync(BrowserHtmlElement native, bool forward)
		{
			native.ExecuteJavascript($"element.{(forward ? "nextElementSibling" : "previousElementSibling")}.focus()");
			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}

		private static async Task FocusEnableButtonInDomAsync()
		{
			InvokeBrowserJs($"(function(){{document.getElementById('{ButtonId}').focus(); return 'ok';}})()");
			await UITestHelper.WaitForIdle();
			Assert.AreEqual(ButtonId, GetActiveElementId(), "DOM focus must be on the hidden button.");
		}

		/// <summary>Brings the enable button back, on a page that counts as having had no input yet.</summary>
		private static async Task ResetToUnusedPageAsync()
		{
			await EnsureAccessibilityEnabledAsync();
			DisableAccessibility();
			await UITestHelper.WaitFor(IsEnableButtonPresent, timeoutMS: 5000, message: "The enable button must come back once accessibility is off.");
			InvokeBrowserJs("(function(){globalThis.Uno.UI.Runtime.Accessibility.watchForFirstInput(); return 'ok';})()");
		}

		private static string GetActiveElementTagName()
			=> InvokeBrowserJs("(function(){return document.activeElement ? document.activeElement.tagName : '';})()");

		private static object? FocusedElement() => FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot);

		private static bool IsInside(object? element, DependencyObject ancestor)
		{
			for (var current = element as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent)
			{
				if (ReferenceEquals(current, ancestor))
				{
					return true;
				}
			}

			return false;
		}

		private sealed class TestDialog
		{
			private readonly ContentDialog _dialog = new()
			{
				Title = "Dialog",
				PrimaryButtonText = "OK",
				CloseButtonText = "Cancel",
			};

			private IAsyncOperation<ContentDialogResult>? _showOperation;

			public TestDialog(params UIElement[] content)
			{
				var panel = new StackPanel();
				foreach (var element in content)
				{
					panel.Children.Add(element);
				}

				panel.Children.Add(CheckBox1);
				panel.Children.Add(new CheckBox { Content = "Second option" });
				_dialog.Content = panel;
			}

			public ContentDialog Dialog => _dialog;

			public CheckBox CheckBox1 { get; } = new() { Content = "First option" };

			public Button Ok { get; private set; } = null!;

			public Button Cancel { get; private set; } = null!;

			public bool IsClosed => _showOperation?.Status == AsyncStatus.Completed;

			public async Task ShowAsync(Func<Task> test, bool loadPage = true)
			{
				if (loadPage)
				{
					await UITestHelper.Load(new Button { Content = "Opener" });
				}

				_dialog.XamlRoot = TestServices.WindowHelper.XamlRoot;
				_showOperation = _dialog.ShowAsync();
				try
				{
					await UITestHelper.WaitFor(() => VisualTreeUtils.FindVisualChildByName(_dialog, "CloseButton") is Button { IsLoaded: true }, timeoutMS: 5000,
						message: "Timed out waiting for the dialog's buttons.");
					var commands = (FrameworkElement)VisualTreeUtils.FindVisualChildByName(_dialog, "CommandSpace");
					Ok = (Button)VisualTreeUtils.FindVisualChildByName(commands, "PrimaryButton");
					Cancel = (Button)VisualTreeUtils.FindVisualChildByName(commands, "CloseButton");
					await UITestHelper.WaitForIdle();

					await test();
				}
				finally
				{
					_dialog.Hide();
					await _showOperation;
					await UITestHelper.WaitForIdle();
				}
			}
		}

		private static bool IsEnableButtonPresent()
			=> InvokeBrowserJs($"(function(){{return document.getElementById('{ButtonId}') ? '1' : '0';}})()") == "1";

		private sealed class KeyLog
		{
			private readonly List<(string Kind, VirtualKey Key)> _entries = new();

			public void Add(string kind, VirtualKey key) => _entries.Add((kind, key));

			public int Count(string kind, VirtualKey key) => _entries.FindAll(entry => entry.Kind == kind && entry.Key == key).Count;
		}
	}
}
#endif
