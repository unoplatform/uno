#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation
{
	/// <summary>
	/// Tab in a modal dialog with the browser accessibility layer on. The modal focus trap and the managed focus
	/// navigation both see the same keydown: only one of them may move focus, or the wrap skips the first control.
	/// Keys are dispatched as the browser delivers them: on the DOM-focused element, so capture and bubble listeners run.
	/// </summary>
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public class Given_WasmModalFocusTrap
	{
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
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Tab_From_Last_Control_Then_Focus_Wraps_To_First(bool accessibility)
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility, async () =>
			{
				await FocusAsync(dialog.Cancel, accessibility);

				var trace = await PressTabAsync(shift: false, dialog.Labels);

				AssertFocused(dialog.First, accessibility, "Tab from Cancel must wrap to the TextBox, the dialog's first control.", trace);
				AssertTrapCancelsBrowserTab(accessibility, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Shift_Tab_From_First_Control_Then_Focus_Wraps_To_Last(bool accessibility)
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility, async () =>
			{
				await FocusAsync(dialog.First, accessibility);

				var trace = await PressTabAsync(shift: true, dialog.Labels);

				AssertFocused(dialog.Cancel, accessibility, "Shift+Tab from the TextBox must wrap to Cancel, the dialog's last control.", trace);
				AssertTrapCancelsBrowserTab(accessibility, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Tab_Inside_Dialog_Then_Focus_Moves_Once()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(dialog.CheckBox1, accessibility: true);

				var trace = await PressTabAsync(shift: false, dialog.Labels);

				AssertFocused(dialog.CheckBox2, accessibility: true, "Tab from the first CheckBox must move to the second one.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Dialog_Has_Only_Two_Buttons_Then_Tab_Alternates()
		{
			var dialog = new FormDialog(withContent: false);
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(dialog.Cancel, accessibility: true);

				var trace = await PressTabAsync(shift: false, dialog.Labels);
				AssertFocused(dialog.Ok, accessibility: true, "Tab from Cancel must wrap to OK.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);

				trace = await PressTabAsync(shift: true, dialog.Labels);
				AssertFocused(dialog.Cancel, accessibility: true, "Shift+Tab from OK must wrap to Cancel.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Tab_Wraps_Then_KeyDown_Is_Raised_Once()
		{
			var dialog = new FormDialog();
			var keyDowns = new List<string>();
			var previewKeyDowns = new List<string>();
			dialog.Dialog.KeyDown += (s, e) =>
			{
				if (e.Key == VirtualKey.Tab)
				{
					keyDowns.Add(dialog.LabelOf(e.OriginalSource));
				}
			};
			dialog.Dialog.PreviewKeyDown += (s, e) =>
			{
				if (e.Key == VirtualKey.Tab)
				{
					previewKeyDowns.Add(dialog.LabelOf(e.OriginalSource));
				}
			};

			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(dialog.Cancel, accessibility: true);

				var trace = await PressTabAsync(shift: false, dialog.Labels);

				AssertFocused(dialog.First, accessibility: true, "Tab from Cancel must wrap to the TextBox.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
				Assert.AreEqual("Cancel", string.Join(",", previewKeyDowns), $"PreviewKeyDown for the wrapping Tab must be raised once, on Cancel. Trace: {trace}");
				Assert.AreEqual("Cancel", string.Join(",", keyDowns), $"KeyDown for the wrapping Tab must be raised once, on Cancel. Trace: {trace}");
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Wrapping_Tab_Is_Handled_Then_Focus_Stays()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				dialog.Cancel.KeyDown += (s, e) =>
				{
					if (e.Key == VirtualKey.Tab)
					{
						e.Handled = true;
					}
				};
				await FocusAsync(dialog.Cancel, accessibility: true);

				var trace = await PressTabAsync(shift: false, dialog.Labels);

				AssertFocused(dialog.Cancel, accessibility: true, "A Tab handled by the app must not move focus.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_First_Control_Is_SplitButton_Then_Tab_Wraps_Across_It()
		{
			var splitButton = new SplitButton { Content = "Split", Flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "Option" } } } };
			var dialog = new FormDialog(first: splitButton);
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(splitButton, accessibility: true);

				var trace = await PressTabAsync(shift: true, dialog.Labels);
				AssertFocused(dialog.Cancel, accessibility: true, "Shift+Tab from the SplitButton must wrap to Cancel.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);

				trace = await PressTabAsync(shift: false, dialog.Labels);
				AssertFocused(splitButton, accessibility: true, "Tab from Cancel must wrap to the SplitButton.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Semantic_Element_Is_Focused_Without_Key_Then_Xaml_Focus_Follows()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(dialog.CheckBox1, accessibility: true);

				// What a screen reader does when it moves to a node by itself: DOM focus, no key.
				InvokeBrowserJs($"(function(){{document.getElementById('{GetSemanticElementId(dialog.CheckBox2)}').focus(); return 'ok';}})()");
				await SettleAsync();

				AssertFocused(dialog.CheckBox2, accessibility: true, "DOM focus moved by assistive technology must move XAML focus.", trace: "");
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Flyout_Is_Open_Then_Tab_Wraps_Once()
		{
			await EnsureAccessibilityEnabledAsync();

			var first = new Button { Content = "First" };
			var second = new Button { Content = "Second" };
			var target = new Button { Content = "Target" };
			var flyout = new Flyout { Content = new StackPanel { Children = { first, second } } };
			var labels = new Dictionary<UIElement, string> { [first] = "First", [second] = "Second", [target] = "Target" };

			await UITestHelper.Load(new StackPanel { Children = { target } });
			flyout.ShowAt(target);
			try
			{
				await UITestHelper.WaitFor(() => first.IsLoaded && SemanticElementExists(first) && SemanticElementExists(second), timeoutMS: 5000,
					message: "Timed out waiting for the flyout's semantic elements.");

				await FocusAsync(second, accessibility: true);

				var trace = await PressTabAsync(shift: false, labels);

				AssertFocused(first, accessibility: true, "Tab from the flyout's last button must wrap to its first one.", trace);
			}
			finally
			{
				flyout.Hide();
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Tab_Does_Not_Reach_App_Then_Browser_Does_Not_Move_Focus()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				await FocusAsync(dialog.CheckBox1, accessibility: true);

				// An element that keeps the key (as a text input does during composition): managed code never sees this Tab,
				// so only the trap stands between it and the browser's own Tab navigation.
				InvokeBrowserJs("(function(){const a = document.activeElement; const stop = e => { if (e.key === 'Tab') { e.stopPropagation(); } }; a.addEventListener('keydown', stop); window.__unoStopTab = [a, stop]; return 'ok';})()");
				string trace;
				try
				{
					trace = await PressTabAsync(shift: false, dialog.Labels);
				}
				finally
				{
					InvokeBrowserJs("(function(){const x = window.__unoStopTab; if (x) { x[0].removeEventListener('keydown', x[1]); } window.__unoStopTab = null; return 'ok';})()");
				}

				AssertFocused(dialog.CheckBox1, accessibility: true, "A Tab that managed code never sees must not move focus.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Flyout_Opened_From_Dialog_Then_Shift_Tab_Stays_In_Flyout()
		{
			var first = new Button { Content = "Flyout first" };
			var last = new Button { Content = "Flyout last" };
			var flyout = new Flyout { Content = new StackPanel { Children = { first, last } } };
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				dialog.Labels[first] = "FlyoutFirst";
				dialog.Labels[last] = "FlyoutLast";
				flyout.ShowAt(dialog.CheckBox1);
				try
				{
					await UITestHelper.WaitFor(() => first.IsLoaded && SemanticElementExists(first) && SemanticElementExists(last), timeoutMS: 5000,
						message: "Timed out waiting for the flyout's semantic elements.");
					await FocusAsync(first, accessibility: true);

					var trace = await PressTabAsync(shift: true, dialog.Labels);

					AssertFocused(last, accessibility: true, "Shift+Tab from the flyout's first button must wrap to its last one.", trace);
					Assert.IsTrue(flyout.IsOpen, $"The flyout must stay open. Trace: {trace}");
					AssertTrapCancelsBrowserTab(accessibility: true, trace);
				}
				finally
				{
					flyout.Hide();
					await UITestHelper.WaitForIdle();
				}
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Control_Added_After_Dialog_Opened_Then_Shift_Tab_Moves_Back_Once()
		{
			var added = new Button { Content = "Added" };
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				dialog.Labels[added] = "Added";
				((StackPanel)dialog.Dialog.Content).Children.Add(added);
				await UITestHelper.WaitFor(() => added.IsLoaded && SemanticElementExists(added), timeoutMS: 5000,
					message: "Timed out waiting for the added button's semantic element.");
				await FocusAsync(added, accessibility: true);

				var trace = await PressTabAsync(shift: true, dialog.Labels);

				AssertFocused(dialog.CheckBox2, accessibility: true, "Shift+Tab from a button added after the dialog opened must move to the control before it.", trace);
				AssertTrapCancelsBrowserTab(accessibility: true, trace);
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("0,1")]
		[DataRow("1,0")]
		[DataRow("0,1,2")]
		[DataRow("1,0,2")]
		[DataRow("2,0,1")]
		[DataRow("2,1,0")]
		[DataRow("all")]
		public async Task When_Dialogs_Close_In_Any_Order_Then_No_Trap_Is_Left(string closeOrder)
		{
			await EnsureAccessibilityEnabledAsync();

			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener } });
			await UITestHelper.WaitFor(() => SemanticElementExists(opener), timeoutMS: 5000, message: "Timed out waiting for the opener's semantic element.");
			await FocusAsync(opener, accessibility: true);
			var openerState = BackgroundState(opener);
			string? openState = null;

			// "all": three dialogs hidden in one tick.
			var hideAll = closeOrder == "all";
			var order = hideAll ? new[] { 0, 1, 2 } : closeOrder.Split(',').Select(int.Parse).ToArray();
			var dialogs = order.Select((_, i) => new ContentDialog { Title = $"Dialog {i}", CloseButtonText = $"Close {i}", XamlRoot = TestServices.WindowHelper.XamlRoot }).ToArray();
			var showTasks = new List<Task>();
			try
			{
				foreach (var dialog in dialogs)
				{
					var opened = false;
					dialog.Opened += (s, e) => opened = true;
					showTasks.Add(dialog.ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => opened && ActiveTrapHandle() == HandleOf(dialog), timeoutMS: 5000, message: $"Timed out waiting for the trap of '{dialog.Title}'.");
					await SettleAsync();
				}

				openState = BackgroundState(opener);
				var open = dialogs.ToList();
				foreach (var index in order)
				{
					dialogs[index].Hide();
					open.Remove(dialogs[index]);
					if (hideAll)
					{
						continue;
					}

					await SettleAsync();

					if (open.Count > 0)
					{
						var top = open[^1];
						var step = $"after closing '{dialogs[index].Title}' (order {closeOrder})";
						Assert.AreEqual(HandleOf(top), ActiveTrapHandle(), $"The trap of '{top.Title}' must be the active one {step}.");
						Assert.AreEqual(openState, BackgroundState(opener), $"The background must keep the state it had with every dialog open while '{top.Title}' is still open, {step}.");
						var focused = FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot) as UIElement;
						Assert.IsTrue(IsInside(focused, top), $"XAML focus must be inside '{top.Title}' {step}, but is on {focused?.GetType().Name} '{(focused as ContentControl)?.Content}'.");
						Assert.IsTrue(GetActiveElementId().StartsWith(GetSemanticElementId(focused!), StringComparison.Ordinal), $"DOM focus must follow XAML focus {step}, but is on '{GetActiveElementId()}'.");
					}
				}

				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), $"No trap may be left once every dialog is closed (order {closeOrder}).");
				Assert.AreEqual(openerState, BackgroundState(opener), $"The background must be restored once every dialog is closed (order {closeOrder}).");
				AssertFocused(opener, accessibility: true, $"Focus must be back on the opener once every dialog is closed (order {closeOrder}).", trace: "");
				Assert.AreEqual("false", BrowserTabPrevented(), $"With no dialog open, nothing may cancel the browser's Tab navigation (order {closeOrder}).");
			}
			finally
			{
				foreach (var dialog in dialogs)
				{
					dialog.Hide();
				}

				await Task.WhenAll(showTasks);
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Dialog_Hidden_While_Opening_Then_No_Trap_Is_Left(bool showAgain)
		{
			await EnsureAccessibilityEnabledAsync();

			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener } });
			await UITestHelper.WaitFor(() => SemanticElementExists(opener), timeoutMS: 5000, message: "Timed out waiting for the opener's semantic element.");
			await FocusAsync(opener, accessibility: true);

			var dialog = new ContentDialog { Title = "Dialog", CloseButtonText = "Close", XamlRoot = TestServices.WindowHelper.XamlRoot };
			var events = new List<string>();
			dialog.Opened += (s, e) => events.Add("Opened");
			dialog.Closed += (s, e) => events.Add("Closed");
			var showTasks = new List<Task>();
			try
			{
				// Hidden in the same tick as ShowAsync, so the queued Opened event arrives after Closed.
				showTasks.Add(dialog.ShowAsync().AsTask());
				dialog.Hide();
				var sequence = "ShowAsync, Hide";
				if (showAgain)
				{
					showTasks.Add(dialog.ShowAsync().AsTask());
					sequence += ", ShowAsync";
				}

				await SettleAsync();
				var step = $"after {sequence} in one tick (events: {string.Join(", ", events)})";

				if (showAgain)
				{
					// Today the first showing's queued popup Closed event also hides the second showing.
					if (!showTasks[^1].IsCompleted)
					{
						Assert.AreEqual(HandleOf(dialog), ActiveTrapHandle(), $"The open dialog's trap must be the active one {step}.");
					}

					dialog.Hide();
					await SettleAsync();
					step += ", then Hide";
				}

				Assert.AreEqual(0L, ActiveTrapHandle(), $"No trap may be left {step}.");
				AssertFocused(opener, accessibility: true, $"Focus must be on the opener {step}.", trace: "");
				Assert.AreEqual("false", BrowserTabPrevented(), $"With no dialog open, nothing may cancel the browser's Tab navigation, {step}.");
			}
			finally
			{
				dialog.Hide();
				await Task.WhenAll(showTasks);
				await UITestHelper.WaitForIdle();
			}
		}

		/// <summary>
		/// The trap of a dialog closed below the top one hands its hidden elements to the trap above it. A real
		/// ContentDialog gets no semantic element of its own today, so its trap hides nothing: modal nodes are faked here.
		/// </summary>
		[TestMethod]
		[RunsOnUIThread]
		[DataRow("A,B", "A,B")]
		[DataRow("A,B", "B,A")]
		[DataRow("A,B,C", "A,B,C")]
		[DataRow("A,B,C", "A,C,B")]
		[DataRow("A,B,C", "B,A,C")]
		[DataRow("A,B,C", "C,A,B")]
		public async Task When_Modal_Traps_Close_In_Any_Order_Then_Background_Stays_Hidden_Until_Last(string openOrder, string closeOrder)
		{
			await EnsureAccessibilityEnabledAsync();
			await UITestHelper.Load(new Button { Content = "Page" });

			var open = openOrder.Split(',');
			var close = closeOrder.Split(',');
			static int HandleOfFake(string name) => 991001 + (name[0] - 'A');
			var js =
				"(function(){" +
				"const root = document.getElementById('uno-semantics-root');" +
				"const bg = document.createElement('div'); bg.id = 'uno-semantics-991000'; bg.setAttribute('tabindex', '0'); root.appendChild(bg);" +
				"const state = () => 'background[aria-hidden=' + bg.getAttribute('aria-hidden') + ' tabindex=' + bg.getAttribute('tabindex') + ']';" +
				"const log = [];" +
				"const modals = {};";
			foreach (var name in open)
			{
				js += $"modals['{name}'] = document.createElement('div'); modals['{name}'].id = 'uno-semantics-{HandleOfFake(name)}'; root.appendChild(modals['{name}']);" +
					$"Uno.UI.Runtime.FocusTrap.activateFocusTrap({HandleOfFake(name)}, 0, []);";
			}

			foreach (var name in close)
			{
				js += $"modals['{name}'].remove(); Uno.UI.Runtime.FocusTrap.deactivateFocusTrap({HandleOfFake(name)});" +
					$"log.push('closed {name}: ' + state() + ' trap=' + Uno.UI.Runtime.FocusTrap.getActiveTrapHandle());";
			}

			js += "bg.remove(); return log.join(' | ');})()";
			var log = InvokeBrowserJs(js);
			var steps = log.Split(" | ");

			for (var i = 0; i < close.Length - 1; i++)
			{
				StringAssert.Contains(steps[i], "background[aria-hidden=true tabindex=-1]", $"The background must stay hidden while a modal is still open (open {openOrder}, close {closeOrder}): {log}");
			}

			StringAssert.Contains(steps[^1], "background[aria-hidden=null tabindex=0] trap=0", $"The background must be as before once every modal is closed (open {openOrder}, close {closeOrder}): {log}");
		}

		private static long HandleOf(UIElement element) => (long)element.Visual.Handle;

		// Whether something cancels a Tab keydown on the page body (the probe runs after the document capture listeners).
		private static string BrowserTabPrevented()
			=> InvokeBrowserJs(
				"(function(){let p = 'none'; const probe = e => { p = String(e.defaultPrevented); };" +
				"document.addEventListener('keydown', probe, true);" +
				"document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', code: 'Tab', bubbles: true, cancelable: true }));" +
				"document.removeEventListener('keydown', probe, true); return p;})()");

		private static bool IsInside(DependencyObject? element, DependencyObject ancestor)
		{
			for (var current = element; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
			{
				if (current == ancestor)
				{
					return true;
				}
			}

			return false;
		}

		private static long ActiveTrapHandle()
			=> long.Parse(InvokeBrowserJs("(function(){return String(Uno.UI.Runtime.FocusTrap.getActiveTrapHandle());})()"), CultureInfo.InvariantCulture);

		private static string BackgroundState(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); return 'aria-hidden=' + e.getAttribute('aria-hidden') + ' tabindex=' + e.getAttribute('tabindex');}})()");

		private sealed class FormDialog
		{
			public FormDialog(bool withContent = true, Control? first = null)
			{
				Dialog = new ContentDialog
				{
					Title = "Dialog",
					PrimaryButtonText = "OK",
					CloseButtonText = "Cancel",
				};

				First = first ?? new TextBox { Header = "Name" };
				CheckBox1 = new CheckBox { Content = "First option" };
				CheckBox2 = new CheckBox { Content = "Second option" };
				if (withContent)
				{
					Dialog.Content = new StackPanel { Children = { First, CheckBox1, CheckBox2 } };
				}
			}

			public ContentDialog Dialog { get; }

			public Control First { get; }

			public CheckBox CheckBox1 { get; }

			public CheckBox CheckBox2 { get; }

			public Button Ok { get; private set; } = null!;

			public Button Cancel { get; private set; } = null!;

			public Dictionary<UIElement, string> Labels { get; } = new();

			public async Task ResolveButtonsAsync()
			{
				await UITestHelper.WaitFor(() => VisualTreeUtils.FindVisualChildByName(Dialog, "CloseButton") is Button { IsLoaded: true }, timeoutMS: 5000,
					message: "Timed out waiting for the dialog's buttons.");

				// Looked up in the command area: a SplitButton in the content has its own "PrimaryButton" template part.
				var commands = (FrameworkElement)VisualTreeUtils.FindVisualChildByName(Dialog, "CommandSpace");
				Ok = (Button)VisualTreeUtils.FindVisualChildByName(commands, "PrimaryButton");
				Cancel = (Button)VisualTreeUtils.FindVisualChildByName(commands, "CloseButton");

				Labels[First] = First is SplitButton ? "SplitButton" : "TextBox";
				Labels[CheckBox1] = "CheckBox1";
				Labels[CheckBox2] = "CheckBox2";
				Labels[Ok] = "OK";
				Labels[Cancel] = "Cancel";
			}

			public IEnumerable<UIElement> FocusableControls
				=> Dialog.Content is null ? new UIElement[] { Ok, Cancel } : new UIElement[] { First, CheckBox1, CheckBox2, Ok, Cancel };

			public string LabelOf(object? element)
			{
				for (var current = element as DependencyObject; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
				{
					if (current is UIElement uiElement && Labels.TryGetValue(uiElement, out var label))
					{
						return label;
					}
				}

				return element?.GetType().Name ?? "null";
			}
		}

		private static async Task RunInDialogAsync(FormDialog dialog, bool accessibility, Func<Task> test)
		{
			if (accessibility)
			{
				await EnsureAccessibilityEnabledAsync();
			}

			await UITestHelper.Load(new Button { Content = "Opener" });

			dialog.Dialog.XamlRoot = TestServices.WindowHelper.XamlRoot;
			var opened = false;
			dialog.Dialog.Opened += (s, e) => opened = true;
			var showTask = dialog.Dialog.ShowAsync();
			try
			{
				await UITestHelper.WaitFor(() => opened, timeoutMS: 5000, message: "Timed out waiting for the dialog to open.");
				await dialog.ResolveButtonsAsync();

				if (accessibility)
				{
					static bool IsTrapActive() => InvokeBrowserJs("(function(){return String(Uno.UI.Runtime.FocusTrap.isFocusTrapActive());})()") == "true";
					try
					{
						await UITestHelper.WaitFor(() => dialog.FocusableControls.All(SemanticElementExists) && IsTrapActive(), timeoutMS: 5000);
					}
					catch (AssertFailedException)
					{
						var missing = string.Join(", ", dialog.FocusableControls.Where(c => !SemanticElementExists(c)).Select(dialog.LabelOf));
						Assert.Fail($"The dialog's semantic elements and its focus trap did not appear. Missing elements: [{missing}], trap active: {IsTrapActive()}.");
					}
				}

				await UITestHelper.WaitForIdle();
				await test();
			}
			finally
			{
				dialog.Dialog.Hide();
				await showTask;
				await UITestHelper.WaitForIdle();
			}
		}

		private static async Task FocusAsync(Control control, bool accessibility)
		{
			Assert.IsTrue(control.Focus(FocusState.Keyboard), $"{control.GetType().Name} must accept the focus.");
			await SettleAsync();

			if (!accessibility)
			{
				// With the layer off, a Tab from an unfocused page is left to the browser, which focuses the enable button;
				// later Tabs go to managed code. A focused TextBox keeps DOM focus on its own input instead.
				InvokeBrowserJs("(function(){const b = document.getElementById('uno-enable-accessibility'); if (b && (!document.activeElement || document.activeElement === document.body)) { b.focus(); } return 'ok';})()");
			}
			else
			{
				var expected = GetSemanticElementId(control);
				await UITestHelper.WaitFor(() => GetActiveElementId().StartsWith(expected, StringComparison.Ordinal), timeoutMS: 2000,
					message: $"DOM focus should follow XAML focus to {expected}, but is on '{GetActiveElementId()}'.");
			}
		}

		/// <summary>
		/// Dispatches Tab on the DOM-focused element and returns a trace of what each listener saw and did, in order:
		/// listeners registered after the focus trap (document, capture) and after BrowserKeyboardInputSource
		/// (document, bubble) see the event right after them; focus changes in between belong to the one before.
		/// </summary>
		private static async Task<string> PressTabAsync(bool shift, IReadOnlyDictionary<UIElement, string> labels)
		{
			void OnGettingFocus(object? sender, GettingFocusEventArgs args)
			{
				var name = args.NewFocusedElement is UIElement element && labels.TryGetValue(element, out var label) ? label : args.NewFocusedElement?.GetType().Name;
				InvokeBrowserJs($"(function(){{if (window.__unoTabTrace) {{ window.__unoTabTrace.push('XAML focus -> {name}'); }} return 'ok';}})()");
			}

			FocusManager.GettingFocus += OnGettingFocus;
			try
			{
				var shiftKey = shift ? "true" : "false";
				InvokeBrowserJs(
					"(function(){" +
					"const log = window.__unoTabTrace = [];" +
					"const id = n => !n ? 'null' : (n.id || n.nodeName);" +
					"const listeners = window.__unoTabTraceListeners = [" +
					"[window, 'keydown', e => log.push('keydown ' + (e.shiftKey ? 'Shift+' : '') + e.key + ' at ' + id(e.target)), true]," +
					"[document, 'keydown', e => log.push('after the focus trap listener (document capture): defaultPrevented=' + e.defaultPrevented), true]," +
					"[document, 'keydown', e => log.push('after BrowserKeyboardInputSource (document bubble): defaultPrevented=' + e.defaultPrevented), false]," +
					"[document, 'focusin', e => log.push('focusin ' + id(e.target)), true]];" +
					"listeners.forEach(x => x[0].addEventListener(x[1], x[2], x[3]));" +
					"const target = document.activeElement || document.body;" +
					$"const init = {{ key: 'Tab', code: 'Tab', shiftKey: {shiftKey}, bubbles: true, cancelable: true }};" +
					"target.dispatchEvent(new KeyboardEvent('keydown', init));" +
					"target.dispatchEvent(new KeyboardEvent('keyup', init));" +
					"return 'ok';" +
					"})()");

				await SettleAsync();
			}
			finally
			{
				FocusManager.GettingFocus -= OnGettingFocus;
			}

			var trace = InvokeBrowserJs(
				"(function(){" +
				"(window.__unoTabTraceListeners || []).forEach(x => x[0].removeEventListener(x[1], x[2], x[3]));" +
				"const t = (window.__unoTabTrace || []).join(' | ');" +
				"window.__unoTabTrace = null; window.__unoTabTraceListeners = null;" +
				"return t;" +
				"})()");

			foreach (var pair in labels)
			{
				trace = trace.Replace(GetSemanticElementId(pair.Key), pair.Value, StringComparison.Ordinal);
			}

			Console.WriteLine($"[Given_WasmModalFocusTrap] {trace}");
			return trace;
		}

		/// <summary>
		/// Inside a dialog the trap must cancel the browser's own Tab navigation, whatever managed code does with the key:
		/// the probe right after the trap's listener (same node and phase, registered later) sees whether it did.
		/// </summary>
		private static void AssertTrapCancelsBrowserTab(bool accessibility, string trace)
		{
			if (accessibility)
			{
				StringAssert.Contains(trace, "after the focus trap listener (document capture): defaultPrevented=true", "The focus trap must cancel the browser's Tab navigation.");
			}
		}

		private static void AssertFocused(Control expected, bool accessibility, string message, string trace)
		{
			var focused = FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot);
			Assert.AreSame(expected, focused, $"{message} XAML focus is on {(focused as FrameworkElement)?.GetType().Name} '{(focused as ContentControl)?.Content}'. Trace: {trace}");

			if (accessibility)
			{
				var active = GetActiveElementId();
				Assert.IsTrue(active.StartsWith(GetSemanticElementId(expected), StringComparison.Ordinal), $"{message} DOM focus is on '{active}'. Trace: {trace}");
			}
		}

		// The threaded runtime queues browser events to managed code: let them all land before looking at focus.
		private static async Task SettleAsync()
		{
			for (var i = 0; i < 3; i++)
			{
				await Task.Delay(100);
				await UITestHelper.WaitForIdle();
			}
		}
	}
}
#endif
