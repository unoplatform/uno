#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// The hidden "Enable accessibility" button while accessibility is off. A key press does one visible thing: a Tab moves
	/// XAML focus unless it leaves the page, and a key meant for the focused XAML control doesn't land on the button.
	/// Keys are dispatched as the browser delivers them; a synthetic key press never runs the browser's own Tab, so where
	/// that matters a test asserts whether it was cancelled and makes the browser's move itself.
	/// </summary>
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public class Given_WasmEnableAccessibilityButton
	{
		private const string ButtonId = "uno-enable-accessibility";

		[TestInitialize]
		public void RaiseFocusEvents() => RaiseFocusEventsInUnfocusedPage();

		[TestCleanup]
		public void DisableAccessibilityAfterTest()
		{
			StopRaisingFocusEvents();
			TestServices.WindowHelper.WindowContent = null;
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
		public async Task When_Tab_On_Enable_Button_Moves_Focus_Then_Button_Lets_Go()
		{
			DisableAccessibility();
			var dialog = new TestDialog();
			await dialog.ShowAsync(async () =>
			{
				Assert.IsTrue(dialog.Ok.Focus(FocusState.Keyboard), "OK must accept the focus.");
				await FocusEnableButtonInDomAsync();

				await PressTabAsync(shift: false);

				Assert.AreSame(dialog.Cancel, FocusedElement(), "Tab from the hidden button must move XAML focus from OK to Cancel.");
				Assert.AreNotEqual(ButtonId, GetActiveElementId(), "Once Tab moved XAML focus, DOM focus must leave the hidden button.");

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
			Assert.IsTrue(cancelled, "A Tab from the hidden button goes to the app.");
			Assert.AreSame(second, FocusedElement(), "Tab from the hidden button must move XAML focus.");
			Assert.AreNotEqual(ButtonId, GetActiveElementId(), "Once Tab moved XAML focus, DOM focus must leave the hidden button.");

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
			if (GetActiveElementId() != ButtonId)
			{
				// Without threads the browser's own Tab moves DOM focus out of the app; with threads it is always cancelled,
				// so the runtime moves DOM focus to the hidden button itself.
				Assert.IsFalse(cancelled, "Past the end of the app's tab order, the browser's own Tab must run, or focus can't leave the app.");
				await FocusEnableButtonInDomAsync();
			}

			cancelled = await PressTabAsync(shift);
			Assert.IsFalse(cancelled, $"From the hidden button, the next {(shift ? "Shift+Tab" : "Tab")} must leave the page: no keyboard trap.");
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
			Assert.AreEqual(ButtonId, GetActiveElementId(), "Past a last TextBox, DOM focus must move to the hidden button, or Tab can't leave the app.");
			// Its input lost DOM focus, so the TextBox lets go of XAML focus too: keys can't reach it unseen.
			Assert.AreNotSame(last, FocusedElement(), "The TextBox must not keep XAML focus once DOM focus left its input.");

			var cancelled = await PressTabAsync(shift: false);
			Assert.IsFalse(cancelled, "From the hidden button, the next Tab must leave the page: no keyboard trap.");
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
		private static async Task<bool> PressTabAsync(bool shift)
		{
			var cancelled = InvokeBrowserJs(
				"(function(){" +
				$"const init = {{ key: 'Tab', code: 'Tab', shiftKey: {(shift ? "true" : "false")}, bubbles: true, cancelable: true }};" +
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

		private sealed class TestDialog
		{
			private readonly ContentDialog _dialog = new()
			{
				Title = "Dialog",
				PrimaryButtonText = "OK",
				CloseButtonText = "Cancel",
			};

			private IAsyncOperation<ContentDialogResult>? _showOperation;

			public TestDialog()
			{
				_dialog.Content = new StackPanel { Children = { CheckBox1, new CheckBox { Content = "Second option" } } };
			}

			public CheckBox CheckBox1 { get; } = new() { Content = "First option" };

			public Button Ok { get; private set; } = null!;

			public Button Cancel { get; private set; } = null!;

			public bool IsClosed => _showOperation?.Status == AsyncStatus.Completed;

			public async Task ShowAsync(Func<Task> test)
			{
				await UITestHelper.Load(new Button { Content = "Opener" });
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
