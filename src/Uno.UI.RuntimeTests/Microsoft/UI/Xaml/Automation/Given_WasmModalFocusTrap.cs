#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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
				Assert.AreEqual("aria-hidden=true tabindex=-1", openState, $"The opener must be hidden behind the open dialogs (order {closeOrder}).");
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
		/// The trap of a dialog closed below the top one hands its hidden elements to the trap above it. The trap is
		/// driven directly with stand-in nodes here, so every order runs without dialog timing.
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

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("title")]
		[DataRow("content text")]
		[DataRow("no text")]
		[DataRow("empty title, content text")]
		[DataRow("empty title, no text")]
		[DataRow("content after blank lines")]
		public async Task When_Dialog_Opens_Then_Page_Behind_Is_Hidden(string nameSource)
		{
			var (dialog, name) = FormDialog.Named(nameSource);
			StartRecordingAnnouncements();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				AssertModal(dialog.FocusableControls.First(), name, "page", $"with the dialog open (named by {nameSource})");
				CollectionAssert.DoesNotContain(RecordedAnnouncements(), name, "Focus moving into the dialog reads its name: it must not be announced as well.");
				foreach (var control in dialog.FocusableControls)
				{
					Assert.AreEqual("0", InvokeBrowserJs($"(function(){{return document.getElementById('{GetSemanticElementId(control)}').closest('[aria-hidden=true]') ? '1' : '0';}})()"),
						$"{dialog.LabelOf(control)} must stay exposed in the open dialog.");
				}

				await Task.CompletedTask;
			});

			await SettleAsync();
			Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once the dialog is closed.");
			var changes = BackgroundChanges("page");
			Assert.AreEqual("", changes, $"The page must be exposed as before once the dialog is closed: {changes}");
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Dialog_Opens_Over_Dialog_Then_Both_Page_And_Lower_Dialog_Are_Hidden(bool closeTopFirst)
		{
			await EnsureAccessibilityEnabledAsync();

			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener } });
			await UITestHelper.WaitFor(() => SemanticElementExists(opener), timeoutMS: 5000, message: "Timed out waiting for the opener's semantic element.");
			await FocusAsync(opener, accessibility: true);
			SnapshotBackground("page");

			var buttons = new[] { new Button { Content = "Button A" }, new Button { Content = "Button B" } };
			var dialogs = new[]
			{
				new ContentDialog { Title = "Dialog A", Content = buttons[0], CloseButtonText = "Close A", XamlRoot = TestServices.WindowHelper.XamlRoot },
				new ContentDialog { Title = "Dialog B", Content = buttons[1], CloseButtonText = "Close B", XamlRoot = TestServices.WindowHelper.XamlRoot },
			};
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < dialogs.Length; i++)
				{
					var dialog = dialogs[i];
					var button = buttons[i];
					showTasks.Add(dialog.ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialog) && SemanticElementExists(button), timeoutMS: 5000, message: $"Timed out waiting for the trap of '{dialog.Title}'.");
					await SettleAsync();
				}

				AssertModal(buttons[1], "Dialog B", "page", "with Dialog B open over Dialog A");
				Assert.AreEqual("1", InvokeBrowserJs($"(function(){{return document.getElementById('{GetSemanticElementId(buttons[0])}').closest('[aria-hidden=true]') ? '1' : '0';}})()"),
					"Dialog A must be hidden behind Dialog B.");

				if (closeTopFirst)
				{
					dialogs[1].Hide();
					await SettleAsync();
					AssertModal(buttons[0], "Dialog A", "page", "after closing Dialog B");
				}
				else
				{
					dialogs[0].Hide();
					await SettleAsync();
					AssertModal(buttons[1], "Dialog B", "page", "after closing Dialog A below it");
				}

				dialogs[closeTopFirst ? 0 : 1].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once both dialogs are closed.");
				var changes = BackgroundChanges("page");
				Assert.AreEqual("", changes, $"The page must be exposed as before once both dialogs are closed: {changes}");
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
		public async Task When_Flyout_Opened_From_Dialog_Then_It_Is_Not_Hidden()
		{
			var first = new Button { Content = "Flyout first" };
			var flyout = new Flyout { Content = new StackPanel { Children = { first } } };
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				flyout.ShowAt(dialog.CheckBox1);
				try
				{
					await UITestHelper.WaitFor(() => first.IsLoaded && SemanticElementExists(first), timeoutMS: 5000, message: "Timed out waiting for the flyout's semantic element.");
					await SettleAsync();

					Assert.AreEqual("hidden=0 focusable=1", InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(first)}'); return 'hidden=' + (e.closest('[aria-hidden=true]') ? 1 : 0) + ' focusable=' + (e.tabIndex >= 0 ? 1 : 0);}})()"),
						"A flyout opened from the dialog must be exposed and focusable.");
					AssertModal(dialog.First, "Dialog", "page", "with a flyout open from the dialog");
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
		[DataRow(false, "title")]
		[DataRow(true, "title")]
		[DataRow(false, "content text")]
		[DataRow(true, "no text")]
		public async Task When_Accessibility_Enabled_While_Dialog_Is_Open_Then_Dialog_Is_Modal(bool beforeOpenedEvent, string nameSource)
		{
			DisableAccessibility();
			await UITestHelper.Load(new Button { Content = "Opener" });

			var (dialog, name) = FormDialog.Named(nameSource);
			dialog.Dialog.XamlRoot = TestServices.WindowHelper.XamlRoot;
			var events = new List<string>();
			dialog.Dialog.Opened += (s, e) => events.Add("Opened");
			var showTask = dialog.Dialog.ShowAsync();
			try
			{
				if (beforeOpenedEvent)
				{
					// In the same tick as ShowAsync, so the queued Opened event comes after accessibility is on.
					StartRecordingAnnouncements();
					EnableAccessibilityThroughDom();
					events.Add("Enabled");
				}

				await UITestHelper.WaitFor(() => events.Contains("Opened"), timeoutMS: 5000, message: "Timed out waiting for the dialog to open.");
				await dialog.ResolveButtonsAsync();
				if (!beforeOpenedEvent)
				{
					StartRecordingAnnouncements();
				}

				// Not the first control: the trap would focus that one if it moved focus.
				var focused = dialog.FocusableControls.Skip(1).OfType<Control>().First();
				Assert.IsTrue(focused.Focus(FocusState.Keyboard), $"{dialog.LabelOf(focused)} must accept the focus.");
				await SettleAsync();

				if (!beforeOpenedEvent)
				{
					EnableAccessibilityThroughDom();
					events.Add("Enabled");
				}

				var step = $"(events: {string.Join(", ", events)}; named by {nameSource})";
				await UITestHelper.WaitFor(() => dialog.FocusableControls.All(SemanticElementExists) && ActiveTrapHandle() == HandleOf(dialog.Dialog), timeoutMS: 5000,
					message: $"Timed out waiting for the dialog's semantic elements and its trap {step}.");
				await SettleAsync();

				SnapshotBackground("all");
				AssertModal(dialog.FocusableControls.First(), name, "all", step);
				Assert.AreSame(focused, FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot), $"Making the open dialog modal must not move focus {step}.");
				var announcements = RecordedAnnouncements();
				Assert.AreEqual(1, announcements.Count(a => a == name), $"Focus doesn't move into a dialog made modal late: its name must be announced once {step}. Announced: [{string.Join(" | ", announcements)}]");

				dialog.Dialog.Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), $"No trap may be left once the dialog is closed {step}.");
				Assert.AreEqual("", InvokeBrowserJs("(function(){return [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-][aria-hidden]')].map(e => e.id).join(',');})()"),
					$"No semantic element may stay hidden once the dialog is closed {step}.");
				Assert.AreEqual("false", BrowserTabPrevented(), $"With no dialog open, nothing may cancel the browser's Tab navigation {step}.");
			}
			finally
			{
				dialog.Dialog.Hide();
				await showTask;
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Content_Appears_Behind_Dialog_Then_It_Is_Hidden_Until_Close()
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var twin = new Button { Content = "Early button" };
			await LoadPageAsync(page, new Button { Content = "Opener" }, twin);

			var (lateText, lateButton) = (new TextBlock { Text = "Late text" }, new Button { Content = "Late button" });
			var dialog = new ContentDialog { Title = "Dialog", Content = new Button { Content = "Inside" }, CloseButtonText = "Close", XamlRoot = TestServices.WindowHelper.XamlRoot };
			var showTask = dialog.ShowAsync().AsTask();
			try
			{
				await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialog), timeoutMS: 5000, message: "Timed out waiting for the dialog's trap.");
				await SettleAsync();

				page.Children.Add(lateText);
				page.Children.Add(lateButton);
				await UITestHelper.WaitFor(() => SemanticElementExists(lateText) && SemanticElementExists(lateButton), timeoutMS: 5000, message: "Timed out waiting for the late content's nodes.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(lateText), "Text that appears in the page behind the dialog must be hidden.");
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(lateButton), "A button that appears in the page behind the dialog must be hidden and out of the tab order.");

				dialog.Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once the dialog is closed.");
				Assert.AreEqual("hidden=0", HiddenState(lateText).Split(' ')[0], "The late text must be exposed once the dialog is closed.");
				Assert.AreEqual(BackgroundState(twin), BackgroundState(lateButton), "The late button must end up as a button that was there before the dialog opened.");
			}
			finally
			{
				dialog.Hide();
				await showTask;
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Content_Appears_Behind_Two_Dialogs_Then_It_Is_Hidden_Until_Last_Closes(bool closeTopFirst)
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var twin = new Button { Content = "Early button" };
			await LoadPageAsync(page, new Button { Content = "Opener" }, twin);

			var lateButton = new Button { Content = "Late button" };
			var inLowerDialog = new Button { Content = "Late in A" };
			var contents = new[] { new StackPanel { Children = { new Button { Content = "Button A" } } }, new StackPanel { Children = { new Button { Content = "Button B" } } } };
			var dialogs = new[]
			{
				new ContentDialog { Title = "Dialog A", Content = contents[0], CloseButtonText = "Close A", XamlRoot = TestServices.WindowHelper.XamlRoot },
				new ContentDialog { Title = "Dialog B", Content = contents[1], CloseButtonText = "Close B", XamlRoot = TestServices.WindowHelper.XamlRoot },
			};
			var showTasks = new List<Task>();
			try
			{
				foreach (var dialog in dialogs)
				{
					showTasks.Add(dialog.ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialog), timeoutMS: 5000, message: $"Timed out waiting for the trap of '{dialog.Title}'.");
					await SettleAsync();
				}

				page.Children.Add(lateButton);
				contents[0].Children.Add(inLowerDialog);
				await UITestHelper.WaitFor(() => SemanticElementExists(lateButton) && SemanticElementExists(inLowerDialog), timeoutMS: 5000, message: "Timed out waiting for the late nodes.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(lateButton), "A button that appears in the page behind two dialogs must be hidden.");
				Assert.AreEqual("hidden=1", HiddenState(inLowerDialog).Split(' ')[0], "A button that appears in Dialog A behind Dialog B is hidden with Dialog A.");

				dialogs[closeTopFirst ? 1 : 0].Hide();
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(lateButton), $"The late button must stay hidden while {(closeTopFirst ? "Dialog A" : "Dialog B")} is open.");
				if (closeTopFirst)
				{
					Assert.AreEqual("hidden=0", HiddenState(inLowerDialog).Split(' ')[0], "The button added to Dialog A must be exposed once Dialog A is on top.");
				}

				dialogs[closeTopFirst ? 0 : 1].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once both dialogs are closed.");
				Assert.AreEqual(BackgroundState(twin), BackgroundState(lateButton), "The late button must end up as a button that was there before the dialogs opened.");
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
		public async Task When_Control_Appears_In_Open_Dialog_Then_It_Is_Exposed()
		{
			var dialog = new FormDialog();
			var late = new Button { Content = "Late inside" };
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				((StackPanel)dialog.Dialog.Content).Children.Add(late);
				await UITestHelper.WaitFor(() => SemanticElementExists(late), timeoutMS: 5000, message: "Timed out waiting for the late control's node.");
				await SettleAsync();

				Assert.AreEqual("hidden=0 tabbable=1", HiddenState(late), "A control that appears in the open dialog must be exposed and focusable.");
				AssertModal(dialog.First, "Dialog", "page", "with a control added to the dialog");
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Title_Or_Name_Changes_While_Open_Then_Label_Follows()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				var labels = new List<string>();
				async Task Record()
				{
					await SettleAsync();
					labels.Add(InvokeBrowserJs($"(function(){{const m = document.getElementById('{GetSemanticElementId(dialog.First)}').closest('[role=dialog]'); return String(m && m.getAttribute('aria-label'));}})()"));
				}

				dialog.Dialog.Title = "After";
				await Record();
				Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog.Dialog, "Named");
				await Record();
				dialog.Dialog.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
				await Record();
				dialog.Dialog.Title = null;
				await Record();

				Assert.AreEqual("After, Named, After, Popup", string.Join(", ", labels),
					"The dialog's label after: Title changed, Name set, Name cleared, Title cleared.");
				AssertModal(dialog.First, "Popup", "page", "after the title and name changes");
			});
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Top_Dialog_Disabled_While_Open_Then_Focus_Stays_Out_Of_Hidden_Content()
		{
			await EnsureAccessibilityEnabledAsync();
			var pageButton = new Button { Content = "Page button" };
			await LoadPageAsync(new StackPanel(), pageButton, new Button { Content = "Page button 2" });

			var (a1, b1, b2) = (new Button { Content = "Button A" }, new Button { Content = "Button B1" }, new Button { Content = "Button B2" });
			var dialogs = new[] { StackedDialog("Dialog A", a1), StackedDialog("Dialog B", new StackPanel { Children = { b1, b2 } }) };
			var labels = new Dictionary<UIElement, string> { [pageButton] = "page button", [a1] = "Button A", [b1] = "Button B1", [b2] = "Button B2" };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], a1, showTasks);
				await ShowStackedAsync(dialogs[1], b1, showTasks);
				labels[dialogs[0]._popup.PopupPanel] = "Dialog A node";
				labels[dialogs[1]._popup.PopupPanel] = "Dialog B node";
				await FocusAsync(b1, accessibility: true);
				SnapshotOutside("behind B", b1);

				var steps = new List<string>();
				dialogs[1].IsEnabled = false;
				await SettleAsync();
				steps.Add($"disabled: XAML {XamlFocus(labels)}, DOM {DomFocus(labels)}");
				await PressTabAsync(shift: false, labels);
				steps.Add($"Tab: XAML {XamlFocus(labels)}, DOM {DomFocus(labels)}");
				await PressTabAsync(shift: true, labels);
				steps.Add($"Shift+Tab: XAML {XamlFocus(labels)}, DOM {DomFocus(labels)}");
				var log = string.Join(" | ", steps);
				Console.WriteLine($"[Given_WasmModalFocusTrap] disabled top dialog: {log}");
				Assert.IsFalse(log.Contains("hidden=1", StringComparison.Ordinal), $"Browser focus must never land on content hidden behind Dialog B: {log}");

				dialogs[1].IsEnabled = true;
				Assert.IsTrue(b1.Focus(FocusState.Programmatic), "Button B1 must accept the focus once Dialog B is enabled again.");
				await SettleAsync();
				Assert.IsTrue(GetActiveElementId().StartsWith(GetSemanticElementId(b1), StringComparison.Ordinal), $"Browser focus must be back on Button B1, but is on {DomFocus(labels)} ({log}).");
				Assert.AreEqual(HandleOf(dialogs[1]), ActiveTrapHandle(), $"Dialog B's trap must still be the active one ({log}).");
				AssertModal(b1, "Dialog B", "behind B", $"after Dialog B was disabled and enabled again ({log})");
				var changes = BackgroundChanges("behind B");
				Assert.AreEqual("", changes, $"What is hidden behind Dialog B must not change: {changes} ({log})");
			}
			finally
			{
				dialogs[1].IsEnabled = true;
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Close_Is_Cancelled_Then_Modal_State_Is_Unchanged(bool overAnother)
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });
			SnapshotBackground("page");

			var lowerButton = new Button { Content = "Lower button" };
			var lower = StackedDialog("Lower", lowerButton);
			var inside = new Button { Content = "Inside" };
			var top = StackedDialog("Top", inside);
			var (allowClose, attempts) = (false, 0);
			top.Closing += (s, e) =>
			{
				attempts++;
				e.Cancel = !allowClose;
			};

			var showTasks = new List<Task>();
			try
			{
				if (overAnother)
				{
					await ShowStackedAsync(lower, lowerButton, showTasks);
				}

				await ShowStackedAsync(top, inside, showTasks);
				await FocusAsync(inside, accessibility: true);
				string State() => $"trap={(ActiveTrapHandle() == HandleOf(top) ? "top" : ActiveTrapHandle().ToString(CultureInfo.InvariantCulture))} {ModalState(inside, "page")} lower hidden={(overAnother && IsHidden(lowerButton) ? 1 : 0)} focus={GetActiveElementId()}";
				var open = State();
				StringAssert.Contains(open, "aria-modal=true label=Top background exposed=0/", $"The top dialog must be modal before any close: {open}");

				await PressKeyAsync("Escape");
				Assert.AreEqual(1, attempts, "Escape must try to close the dialog.");
				Assert.AreEqual(open, State(), "A close cancelled from Escape must leave the modal state as it was.");

				var commands = (FrameworkElement)VisualTreeUtils.FindVisualChildByName(top, "CommandSpace");
				var close = (Button)VisualTreeUtils.FindVisualChildByName(commands, "CloseButton");
				InvokeBrowserJs($"(function(){{document.getElementById('{GetSemanticElementId(close)}').click(); return 'ok';}})()");
				await SettleAsync();
				Assert.AreEqual(2, attempts, "Clicking the close button must try to close the dialog.");
				Assert.AreEqual(open, State(), "A close cancelled from the close button must leave the modal state as it was.");

				allowClose = true;
				top.Hide();
				await SettleAsync();
				if (overAnother)
				{
					Assert.AreEqual(HandleOf(lower), ActiveTrapHandle(), "The lower dialog's trap must be active once the top one is closed.");
					AssertModal(lowerButton, "Lower", "page", "once the top dialog is closed");
					lower.Hide();
					await SettleAsync();
				}

				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once every dialog is closed.");
				var changes = BackgroundChanges("page");
				Assert.AreEqual("", changes, $"The page must be exposed as before once every dialog is closed: {changes}");
			}
			finally
			{
				allowClose = true;
				await HideAllAsync(new[] { top, lower }, showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Dialog_Without_Focusable_Content_Is_Focused_Then_Focus_Stays_On_It()
		{
			await EnsureAccessibilityEnabledAsync();
			var opener = new Button { Content = "Opener" };
			await LoadPageAsync(new StackPanel(), opener, new Button { Content = "Early button" });

			var text = new TextBlock { Text = "Working" };
			var dialog = new ContentDialog { Title = "Busy", Content = text, IsTabStop = true, XamlRoot = TestServices.WindowHelper.XamlRoot };
			var labels = new Dictionary<UIElement, string> { [opener] = "opener" };
			var showTask = dialog.ShowAsync().AsTask();
			try
			{
				// Text in a dialog gets no node of its own (it names its container), so only the dialog's node is waited for.
				await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialog) && SemanticElementExists(dialog._popup.PopupPanel), timeoutMS: 5000, message: "Timed out waiting for the dialog's trap.");
				await SettleAsync();
				labels[dialog._popup.PopupPanel] = "dialog node";
				var steps = new List<string> { $"opened: XAML {XamlFocus(labels)}, DOM {DomFocus(labels)}" };

				Assert.IsTrue(dialog.Focus(FocusState.Programmatic), "The dialog must accept the focus.");
				await SettleAsync();
				var focused = DomFocus(labels);
				steps.Add($"focused: XAML {XamlFocus(labels)}, DOM {focused}");
				await PressTabAsync(shift: false, labels);
				var afterTab = DomFocus(labels);
				steps.Add($"Tab: XAML {XamlFocus(labels)}, DOM {afterTab}");
				var log = string.Join(" | ", steps);
				Console.WriteLine($"[Given_WasmModalFocusTrap] dialog without focusable content: {log}");

				// Managed Tab leaves the dialog for the page behind it (logged above): browser focus must not follow it there.
				Assert.IsFalse(log.Contains("hidden=1", StringComparison.Ordinal), $"Browser focus must never stay on content hidden behind the dialog: {log}");
				StringAssert.StartsWith(focused, "dialog node", $"The focused dialog must hold browser focus on its node: {log}");
				Assert.AreEqual(focused, afterTab, $"Tab must leave browser focus where it was: {log}");
			}
			finally
			{
				dialog.Hide();
				await showTask;
				await UITestHelper.WaitForIdle();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Stacked_Dialogs_Close_Top_First_With_Deferred_Focus_Then_Focus_Follows_The_Top()
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });
			SnapshotBackground("page");

			var buttons = new[] { new Button { Content = "Button A" }, new Button { Content = "Button B" }, new Button { Content = "Button C" } };
			var dialogs = new[] { StackedDialog("Dialog A", buttons[0]), StackedDialog("Dialog B", buttons[1]), StackedDialog("Dialog C", buttons[2]) };
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < dialogs.Length; i++)
				{
					await ShowStackedAsync(dialogs[i], buttons[i], showTasks);
				}

				await FocusAsync(buttons[2], accessibility: true);
				for (var i = dialogs.Length - 1; i > 0; i--)
				{
					var (closed, top, target) = (dialogs[i], dialogs[i - 1], buttons[i - 1]);
					closed.Hide();
					Assert.IsTrue(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => target.Focus(FocusState.Programmatic)), "The focus restore must be queued.");
					await SettleAsync();

					var step = $"after closing '{closed.Title}'";
					Assert.AreEqual(HandleOf(top), ActiveTrapHandle(), $"The trap of '{top.Title}' must be the active one {step}.");
					Assert.IsTrue(GetActiveElementId().StartsWith(GetSemanticElementId(target), StringComparison.Ordinal), $"Browser focus must be on '{target.Content}' {step}, but is on '{GetActiveElementId()}'.");
					AssertModal(target, (string)top.Title, "page", step);
					for (var j = 0; j < i - 1; j++)
					{
						Assert.IsTrue(IsHidden(buttons[j]), $"'{dialogs[j].Title}' must stay hidden {step}.");
					}
				}

				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once every dialog is closed.");
				var changes = BackgroundChanges("page");
				Assert.AreEqual("", changes, $"The page must be exposed as before once every dialog is closed: {changes}");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Top_Dialog_Is_Replaced_In_The_Same_Tick_Then_One_Trap_Replaces_It()
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });
			SnapshotBackground("page");

			var buttons = new[] { new Button { Content = "Button A" }, new Button { Content = "Button B" }, new Button { Content = "Button C" } };
			var dialogs = new[] { StackedDialog("Dialog A", buttons[0]), StackedDialog("Dialog B", buttons[1]), StackedDialog("Dialog C", buttons[2]) };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], buttons[0], showTasks);
				await ShowStackedAsync(dialogs[1], buttons[1], showTasks);

				dialogs[1].Hide();
				showTasks.Add(dialogs[2].ShowAsync().AsTask());
				await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialogs[2]) && SemanticElementExists(buttons[2]), timeoutMS: 5000, message: "Timed out waiting for the trap of 'Dialog C'.");
				await SettleAsync();
				AssertModal(buttons[2], "Dialog C", "page", "with Dialog C shown as Dialog B closed");
				Assert.IsTrue(IsHidden(buttons[0]), "Dialog A must be hidden behind Dialog C.");

				dialogs[2].Hide();
				await SettleAsync();
				Assert.AreEqual(HandleOf(dialogs[0]), ActiveTrapHandle(), "Dialog A's trap must be the active one once Dialog C is closed: Dialog B's must be gone.");
				AssertModal(buttons[0], "Dialog A", "page", "once Dialog C is closed");

				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once every dialog is closed.");
				var changes = BackgroundChanges("page");
				Assert.AreEqual("", changes, $"The page must be exposed as before once every dialog is closed: {changes}");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(2, true)]
		[DataRow(2, false)]
		[DataRow(3, true)]
		[DataRow(3, false)]
		public async Task When_Accessibility_Enabled_With_Dialogs_Open_Then_Each_Step_Matches_Opening_Them_With_It(int count, bool closeTopFirst)
		{
			DisableAccessibility();
			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener, new Button { Content = "Early button" } } });
			// Closing the dialogs gives focus back to it. Without it, that is a control of the shell, whose tabindex focus changes.
			Assert.IsTrue(opener.Focus(FocusState.Programmatic), "The opener must accept focus.");

			var insides = Enumerable.Range(0, count).Select(i => new Button { Content = $"Button {(char)('A' + i)}" }).ToArray();
			var dialogs = insides.Select((inside, i) => StackedDialog($"Dialog {(char)('A' + i)}", inside)).ToArray();
			var closeOrder = closeTopFirst ? Enumerable.Reverse(dialogs).ToArray() : dialogs;
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < count; i++)
				{
					var inside = insides[i];
					showTasks.Add(dialogs[i].ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => inside.IsLoaded, timeoutMS: 5000, message: $"Timed out waiting for '{dialogs[i].Title}' to open.");
				}

				await UITestHelper.WaitForIdle();
				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => insides.All(SemanticElementExists) && ActiveTrapHandle() == HandleOf(dialogs[^1]), timeoutMS: 5000,
					message: "Timed out waiting for the dialogs' semantic elements and the top dialog's trap.");
				await SettleAsync();
				var enabledLate = await RecordClosingStepsAsync(closeOrder);
				await Task.WhenAll(showTasks);
				showTasks.Clear();

				for (var i = 0; i < count; i++)
				{
					await ShowStackedAsync(dialogs[i], insides[i], showTasks);
				}

				var enabledBefore = await RecordClosingStepsAsync(closeOrder);

				for (var step = 0; step < enabledBefore.Count; step++)
				{
					var differences = SemanticStateDifferences(enabledBefore[step], enabledLate[step]);
					Assert.AreEqual("", differences,
						$"With {count} dialogs made modal when accessibility was enabled, {StepName(step)} the semantic elements must be as with the dialogs opened with accessibility on: {differences}");
				}
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}

			string StepName(int step) => step == 0 ? "with every dialog open" : $"after closing {string.Join(", then ", closeOrder.Take(step).Select(d => d.Title))}";
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Page_Button_Is_Enabled_Or_Disabled_Behind_Dialog_Then_Its_Tab_Order_Follows_On_Close(bool enabledAtOpen)
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var target = new Button { Content = "Target", IsEnabled = enabledAtOpen };
			var reference = new Button { Content = "Reference", IsEnabled = !enabledAtOpen };
			page.Children.Add(target);
			page.Children.Add(reference);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => SemanticElementExists(target) && SemanticElementExists(reference), timeoutMS: 5000, message: "Timed out waiting for the buttons' semantic elements.");

			var inside = new Button { Content = "Inside" };
			var dialog = StackedDialog("Dialog", inside);
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialog, inside, showTasks);
				target.IsEnabled = !enabledAtOpen;
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(target), "A page button enabled or disabled behind the dialog must stay hidden and out of the tab order.");

				dialog.Hide();
				await SettleAsync();
				Assert.AreEqual(BackgroundState(reference), BackgroundState(target), "Once the dialog is closed, the button must be as a button that always had its new state.");
			}
			finally
			{
				await HideAllAsync(new[] { dialog }, showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Page_Radio_Selection_Moves_Behind_Dialog_Then_The_Tab_Stop_Follows_On_Close()
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var (one, two) = (new RadioButton { Content = "One", GroupName = "Behind", IsChecked = true }, new RadioButton { Content = "Two", GroupName = "Behind" });
			page.Children.Add(one);
			page.Children.Add(two);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => SemanticElementExists(one) && SemanticElementExists(two), timeoutMS: 5000, message: "Timed out waiting for the radio buttons' semantic elements.");
			var (checkedState, uncheckedState) = (BackgroundState(one), BackgroundState(two));
			Assert.AreNotEqual(checkedState, uncheckedState, "Only the checked radio button of the group is a tab stop.");

			var inside = new Button { Content = "Inside" };
			var dialog = StackedDialog("Dialog", inside);
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialog, inside, showTasks);
				two.IsChecked = true;
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1 | aria-hidden=true tabindex=-1", $"{BackgroundState(one)} | {BackgroundState(two)}",
					"Both radio buttons must stay hidden and out of the tab order while the dialog is open.");

				dialog.Hide();
				await SettleAsync();
				Assert.AreEqual($"{uncheckedState} | {checkedState}", $"{BackgroundState(one)} | {BackgroundState(two)}",
					"Once the dialog is closed, the radio button checked behind it must be the group's tab stop.");
			}
			finally
			{
				await HideAllAsync(new[] { dialog }, showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Page_Button_Is_Removed_And_Added_Back_Behind_Dialog_Then_It_Ends_Up_In_Its_Current_State()
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var target = new Button { Content = "Target" };
			var reference = new Button { Content = "Reference", IsEnabled = false };
			page.Children.Add(target);
			page.Children.Add(reference);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => SemanticElementExists(target) && SemanticElementExists(reference), timeoutMS: 5000, message: "Timed out waiting for the buttons' semantic elements.");

			var inside = new Button { Content = "Inside" };
			var dialog = StackedDialog("Dialog", inside);
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialog, inside, showTasks);
				page.Children.Remove(target);
				await UITestHelper.WaitFor(() => !SemanticElementExists(target), timeoutMS: 5000, message: "Timed out waiting for the removed button's semantic element to go.");
				target.IsEnabled = false;
				page.Children.Add(target);
				await UITestHelper.WaitFor(() => SemanticElementExists(target), timeoutMS: 5000, message: "Timed out waiting for the button's semantic element to come back.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(target), "The button added back behind the dialog must be hidden and out of the tab order.");

				dialog.Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once the dialog is closed.");
				Assert.AreEqual(BackgroundState(reference), BackgroundState(target), "Once the dialog is closed, the button must be as a disabled button that was always there.");
			}
			finally
			{
				await HideAllAsync(new[] { dialog }, showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("focus")]
		[DataRow("enable")]
		public async Task When_Control_Appears_In_Lower_Dialog_Then_It_Is_No_Tab_Stop_Until_Exposed(string change)
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });

			var insideA = new Button { Content = "Button A" };
			var panelA = new StackPanel { Children = { insideA } };
			var insideB = new Button { Content = "Button B" };
			var dialogs = new[] { StackedDialog("Dialog A", panelA), StackedDialog("Dialog B", insideB) };
			var late = new Button { Content = "Late in A", IsEnabled = change != "enable" };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], insideA, showTasks);
				await ShowStackedAsync(dialogs[1], insideB, showTasks);

				panelA.Children.Add(late);
				await UITestHelper.WaitFor(() => SemanticElementExists(late), timeoutMS: 5000, message: "Timed out waiting for the late control's node.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(late), "A control that appears in Dialog A behind Dialog B must be hidden itself and out of the tab order.");

				if (change == "focus")
				{
					late.Focus(FocusState.Programmatic);
				}
				else
				{
					late.IsEnabled = true;
				}

				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(late), $"The control in Dialog A must stay out of the tab order when the app {(change == "focus" ? "focuses" : "enables")} it behind Dialog B.");

				dialogs[1].Hide();
				await SettleAsync();
				Assert.AreEqual("hidden=0 tabbable=1", HiddenState(late), "Once Dialog B is closed, the control in Dialog A must be exposed and a tab stop.");

				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once both dialogs are closed.");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Page_Button_Moves_Into_Lower_Dialog_Then_It_Is_Hidden_Until_That_Dialog_Is_On_Top()
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var target = new Button { Content = "Target" };
			page.Children.Add(target);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => SemanticElementExists(target), timeoutMS: 5000, message: "Timed out waiting for the button's semantic element.");

			var insideA = new Button { Content = "Button A" };
			var reference = new Button { Content = "Reference in A", IsEnabled = false };
			var panelA = new StackPanel { Children = { insideA, reference } };
			var insideB = new Button { Content = "Button B" };
			var dialogs = new[] { StackedDialog("Dialog A", panelA), StackedDialog("Dialog B", insideB) };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], insideA, showTasks);
				await ShowStackedAsync(dialogs[1], insideB, showTasks);

				page.Children.Remove(target);
				panelA.Children.Add(target);
				var sameDialog = $"(function(){{const t = document.getElementById('{GetSemanticElementId(target)}'); const a = document.getElementById('{GetSemanticElementId(insideA)}'); return t && a && t.closest('[role=dialog]') && t.closest('[role=dialog]') === a.closest('[role=dialog]') ? '1' : '0';}})()";
				await UITestHelper.WaitFor(() => InvokeBrowserJs(sameDialog) == "1", timeoutMS: 5000, message: "Timed out waiting for the button's node in Dialog A.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(target), "A page button moved into Dialog A behind Dialog B must be hidden itself and out of the tab order.");

				target.IsEnabled = false;
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(target), "The moved button must stay hidden when it is disabled behind Dialog B.");

				dialogs[1].Hide();
				await SettleAsync();
				Assert.AreEqual(BackgroundState(reference), BackgroundState(target), "Once Dialog B is closed, the moved button must be as a disabled button that was always in Dialog A.");

				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once both dialogs are closed.");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_List_Items_Are_Realized_Behind_Dialog_Then_They_Are_No_Tab_Stop_Until_Close()
		{
			await EnsureAccessibilityEnabledAsync();
			var items = new System.Collections.ObjectModel.ObservableCollection<string> { "Item 0", "Item 1" };
			var list = new ListView { ItemsSource = items, Height = 300 };
			await LoadPageAsync(new StackPanel { Children = { list } }, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => list.ContainerFromIndex(1) is ListViewItem item && SemanticElementExists(item), timeoutMS: 5000, message: "Timed out waiting for the list items' semantic elements.");

			var inside = new Button { Content = "Inside" };
			var dialog = StackedDialog("Dialog", inside);
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialog, inside, showTasks);
				items.Add("Item 2");
				items.Add("Item 3");
				await UITestHelper.WaitFor(() => list.ContainerFromIndex(3) is ListViewItem item && SemanticElementExists(item), timeoutMS: 5000, message: "Timed out waiting for the new items' semantic elements.");
				await SettleAsync();
				var (two, three) = ((ListViewItem)list.ContainerFromIndex(2), (ListViewItem)list.ContainerFromIndex(3));
				Assert.AreEqual("aria-hidden=true tabindex=-1 | aria-hidden=true tabindex=-1", $"{BackgroundState(two)} | {BackgroundState(three)}",
					"List items realized behind the dialog must be hidden themselves and out of the tab order.");

				three.Focus(FocusState.Programmatic);
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(three), "A list item focused behind the dialog must stay out of the tab order.");

				dialog.Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once the dialog is closed.");
				Assert.AreEqual("", InvokeBrowserJs("(function(){return [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-][aria-hidden]')].map(e => e.id).join(',');})()"),
					"No semantic element may stay hidden once the dialog is closed.");
				Assert.AreEqual("hidden=0 tabbable=1", HiddenState(three), "The item focused behind the dialog must be the list's tab stop once the dialog is closed.");
			}
			finally
			{
				await HideAllAsync(new[] { dialog }, showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("A,B,C")]
		public async Task When_Page_Button_Is_Disabled_Behind_Three_Dialogs_Then_It_Ends_Up_Disabled(string closeOrder)
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var target = new Button { Content = "Target" };
			var reference = new Button { Content = "Reference", IsEnabled = false };
			page.Children.Add(target);
			page.Children.Add(reference);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });
			await UITestHelper.WaitFor(() => SemanticElementExists(target) && SemanticElementExists(reference), timeoutMS: 5000, message: "Timed out waiting for the buttons' semantic elements.");

			var insides = Enumerable.Range(0, 3).Select(i => new Button { Content = $"Button {(char)('A' + i)}" }).ToArray();
			var dialogs = insides.Select((inside, i) => StackedDialog($"Dialog {(char)('A' + i)}", inside)).ToArray();
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < dialogs.Length; i++)
				{
					await ShowStackedAsync(dialogs[i], insides[i], showTasks);
				}

				target.IsEnabled = false;
				await SettleAsync();

				var order = closeOrder.Split(',').Select(name => dialogs[name[0] - 'A']).ToArray();
				for (var i = 0; i < order.Length - 1; i++)
				{
					order[i].Hide();
					await SettleAsync();
					Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(target), $"The button must stay hidden while a dialog is open, after closing {string.Join(", then ", order.Take(i + 1).Select(d => d.Title))}.");
				}

				order[^1].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once every dialog is closed.");
				Assert.AreEqual(BackgroundState(reference), BackgroundState(target), $"Closed in the order {closeOrder}, the button disabled behind three dialogs must end up as a button that was always disabled.");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow(1)]
		[DataRow(2)]
		public async Task When_Accessibility_Enabled_With_Flyout_Open_Over_Dialog_Then_Each_Step_Matches_Opening_Them_With_It(int count)
		{
			DisableAccessibility();
			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener, new Button { Content = "Early button" } } });
			// Closing the dialogs gives focus back to it. Without it, that is a control of the shell, whose tabindex focus changes.
			Assert.IsTrue(opener.Focus(FocusState.Programmatic), "The opener must accept focus.");

			var insides = Enumerable.Range(0, count).Select(i => new Button { Content = $"Button {(char)('A' + i)}" }).ToArray();
			var dialogs = insides.Select((inside, i) => StackedDialog($"Dialog {(char)('A' + i)}", inside)).ToArray();
			var first = new Button { Content = "Flyout first" };
			var flyout = new Flyout { Content = new StackPanel { Children = { first } } };
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < count; i++)
				{
					var inside = insides[i];
					showTasks.Add(dialogs[i].ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => inside.IsLoaded, timeoutMS: 5000, message: $"Timed out waiting for '{dialogs[i].Title}' to open.");
					await UITestHelper.WaitForIdle();
				}

				flyout.ShowAt(insides[^1]);
				await UITestHelper.WaitFor(() => first.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the flyout to open.");
				await UITestHelper.WaitForIdle();

				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => SemanticElementExists(first) && ActiveTrapHandle() == HandleOf(dialogs[^1]), timeoutMS: 5000,
					message: "Timed out waiting for the flyout's semantic elements and the top dialog's trap.");
				await SettleAsync();
				var enabledLate = await RecordStepsAsync();
				await Task.WhenAll(showTasks);
				showTasks.Clear();

				for (var i = 0; i < count; i++)
				{
					await ShowStackedAsync(dialogs[i], insides[i], showTasks);
				}

				flyout.ShowAt(insides[^1]);
				await UITestHelper.WaitFor(() => SemanticElementExists(first), timeoutMS: 5000, message: "Timed out waiting for the flyout's semantic elements.");
				await SettleAsync();
				var enabledBefore = await RecordStepsAsync();

				var steps = new[] { "with everything open", "after closing the flyout" }.Concat(Enumerable.Reverse(dialogs).Select(d => $"after closing '{d.Title}'")).ToArray();
				for (var step = 0; step < steps.Length; step++)
				{
					var differences = SemanticStateDifferences(enabledBefore[step], enabledLate[step]);
					Assert.AreEqual("", differences,
						$"With accessibility enabled while a flyout was open over the top of {count} dialog(s), {steps[step]} the semantic elements must be as with all opened with accessibility on: {differences}");
				}
			}
			finally
			{
				flyout.Hide();
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}

			async Task<List<Dictionary<string, string>>> RecordStepsAsync()
			{
				var states = new List<Dictionary<string, string>> { SemanticState() };
				flyout.Hide();
				await SettleAsync();
				states.Add(SemanticState());
				foreach (var dialog in Enumerable.Reverse(dialogs))
				{
					dialog.Hide();
					await SettleAsync();
					states.Add(SemanticState());
				}

				return states;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Accessibility_Enabled_With_Two_Dialogs_Open_Then_Only_The_Top_One_Is_Announced()
		{
			DisableAccessibility();
			await UITestHelper.Load(new Button { Content = "Opener" });

			var insides = new[] { new Button { Content = "Button A" }, new Button { Content = "Button B" } };
			var dialogs = insides.Select((inside, i) => StackedDialog($"Dialog {(char)('A' + i)}", inside)).ToArray();
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < dialogs.Length; i++)
				{
					var inside = insides[i];
					showTasks.Add(dialogs[i].ShowAsync().AsTask());
					await UITestHelper.WaitFor(() => inside.IsLoaded, timeoutMS: 5000, message: $"Timed out waiting for '{dialogs[i].Title}' to open.");
				}

				await UITestHelper.WaitForIdle();
				StartRecordingAnnouncements();
				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => insides.All(SemanticElementExists) && ActiveTrapHandle() == HandleOf(dialogs[1]), timeoutMS: 5000,
					message: "Timed out waiting for the dialogs' semantic elements and the top dialog's trap.");
				await SettleAsync();

				var announcements = RecordedAnnouncements();
				Assert.AreEqual("Dialog B", string.Join(" | ", announcements.Where(a => a.StartsWith("Dialog ", StringComparison.Ordinal))),
					$"Only the top dialog can be reached: it alone must be announced. Announced: [{string.Join(" | ", announcements)}]");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Control_Appears_In_Flyout_Of_Lower_Dialog_Then_It_Is_Exposed_With_The_Flyout()
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });

			var insideA = new Button { Content = "Button A" };
			var insideB = new Button { Content = "Button B" };
			var dialogs = new[] { StackedDialog("Dialog A", insideA), StackedDialog("Dialog B", insideB) };
			var early = new Button { Content = "Flyout early" };
			var panel = new StackPanel { Children = { early } };
			var flyout = new Flyout { Content = panel };
			var late = new Button { Content = "Flyout late" };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], insideA, showTasks);
				flyout.ShowAt(insideA);
				await UITestHelper.WaitFor(() => SemanticElementExists(early), timeoutMS: 5000, message: "Timed out waiting for the flyout's semantic elements.");
				await SettleAsync();
				await ShowStackedAsync(dialogs[1], insideB, showTasks);

				panel.Children.Add(late);
				await UITestHelper.WaitFor(() => SemanticElementExists(late), timeoutMS: 5000, message: "Timed out waiting for the late control's node.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(late), "A control added to a flyout of Dialog A behind Dialog B must be hidden itself and out of the tab order.");

				dialogs[1].Hide();
				await SettleAsync();
				Assert.IsTrue(flyout.IsOpen, "The flyout must still be open once Dialog B is closed.");
				Assert.AreEqual("hidden=0 tabbable=1 | hidden=0 tabbable=1", $"{HiddenState(early)} | {HiddenState(late)}",
					"Once Dialog B is closed, the control added to the flyout must be exposed and a tab stop, as the one that was there before.");

				flyout.Hide();
				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once both dialogs are closed.");
				Assert.AreEqual("", InvokeBrowserJs("(function(){return [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-][aria-hidden]')].map(e => e.id).join(',');})()"),
					"No semantic element may stay hidden once both dialogs are closed.");
			}
			finally
			{
				flyout.Hide();
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[DataRow("page")]
		[DataRow("lower dialog")]
		public async Task When_SplitButton_Is_Created_Behind_Dialog_Then_It_Has_No_Tab_Stop_Until_Close(string where)
		{
			await EnsureAccessibilityEnabledAsync();
			var page = new StackPanel();
			var pageReference = new SplitButton { Content = "Page reference" };
			page.Children.Add(pageReference);
			await LoadPageAsync(page, new Button { Content = "Opener" }, new Button { Content = "Early button" });

			var insideA = new Button { Content = "Button A" };
			var aReference = new SplitButton { Content = "A reference" };
			var panelA = new StackPanel { Children = { insideA, aReference } };
			var dialogs = where == "page"
				? new[] { StackedDialog("Dialog A", panelA) }
				: new[] { StackedDialog("Dialog A", panelA), StackedDialog("Dialog B", new Button { Content = "Button B" }) };
			var reference = where == "page" ? pageReference : aReference;
			var created = new SplitButton { Content = "Created" };
			var showTasks = new List<Task>();
			try
			{
				await ShowStackedAsync(dialogs[0], insideA, showTasks);
				if (dialogs.Length > 1)
				{
					await ShowStackedAsync(dialogs[1], (UIElement)dialogs[1].Content, showTasks);
				}

				(where == "page" ? page : panelA).Children.Add(created);
				await UITestHelper.WaitFor(() => SemanticElementExists(created), timeoutMS: 5000, message: "Timed out waiting for the split button's node.");
				await SettleAsync();
				Assert.AreEqual("primary:hidden=1,tabbable=0 secondary:hidden=1,tabbable=0", SplitButtonParts(created),
					$"A split button created behind the dialog ({where}) must have no tab stop while it is hidden.");

				dialogs[^1].Hide();
				await SettleAsync();
				var referenceParts = SplitButtonParts(reference);
				StringAssert.StartsWith(referenceParts, "primary:hidden=0,tabbable=1", "The reference split button must have its tab stop once the dialog is closed.");
				Assert.AreEqual(referenceParts, SplitButtonParts(created), "Once the dialog is closed, the split button created behind it must have the tab stops of one that was there before.");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Control_Appears_In_Middle_Of_Three_Dialogs_Then_It_Is_Exposed_Once_Its_Dialog_Is_On_Top()
		{
			await EnsureAccessibilityEnabledAsync();
			await LoadPageAsync(new StackPanel(), new Button { Content = "Opener" }, new Button { Content = "Early button" });

			var insides = Enumerable.Range(0, 3).Select(i => new Button { Content = $"Button {(char)('A' + i)}" }).ToArray();
			var earlyB = new Button { Content = "Early in B" };
			var panelB = new StackPanel { Children = { insides[1], earlyB } };
			var dialogs = new[] { StackedDialog("Dialog A", insides[0]), StackedDialog("Dialog B", panelB), StackedDialog("Dialog C", insides[2]) };
			var late = new Button { Content = "Late in B" };
			var showTasks = new List<Task>();
			try
			{
				for (var i = 0; i < dialogs.Length; i++)
				{
					await ShowStackedAsync(dialogs[i], insides[i], showTasks);
				}

				panelB.Children.Add(late);
				await UITestHelper.WaitFor(() => SemanticElementExists(late), timeoutMS: 5000, message: "Timed out waiting for the late control's node.");
				await SettleAsync();
				Assert.AreEqual("aria-hidden=true tabindex=-1", BackgroundState(late), "A control added to Dialog B behind Dialog C must be hidden itself and out of the tab order.");

				dialogs[2].Hide();
				await SettleAsync();
				Assert.AreEqual(BackgroundState(earlyB), BackgroundState(late), "Once Dialog C is closed, the control added to Dialog B must be as one that was there before.");
				Assert.AreEqual("hidden=0 tabbable=1", HiddenState(late), "Once Dialog C is closed, the control added to Dialog B must be exposed and a tab stop.");

				dialogs[1].Hide();
				dialogs[0].Hide();
				await SettleAsync();
				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once every dialog is closed.");
			}
			finally
			{
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Accessibility_Enabled_With_Flyout_Open_From_Lower_Dialog_Then_Each_Step_Matches_Opening_Them_With_It()
		{
			DisableAccessibility();
			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(new StackPanel { Children = { opener, new Button { Content = "Early button" } } });
			// Closing the dialogs gives focus back to it. Without it, that is a control of the shell, whose tabindex focus changes.
			Assert.IsTrue(opener.Focus(FocusState.Programmatic), "The opener must accept focus.");

			var insideA = new Button { Content = "Button A" };
			var insideB = new Button { Content = "Button B" };
			var dialogs = new[] { StackedDialog("Dialog A", insideA), StackedDialog("Dialog B", insideB) };
			var first = new Button { Content = "Flyout first" };
			var flyout = new Flyout { Content = new StackPanel { Children = { first } } };
			var showTasks = new List<Task>();
			try
			{
				showTasks.Add(dialogs[0].ShowAsync().AsTask());
				await UITestHelper.WaitFor(() => insideA.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for Dialog A to open.");
				await UITestHelper.WaitForIdle();
				flyout.ShowAt(insideA);
				await UITestHelper.WaitFor(() => first.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for the flyout to open.");
				await UITestHelper.WaitForIdle();
				showTasks.Add(dialogs[1].ShowAsync().AsTask());
				await UITestHelper.WaitFor(() => insideB.IsLoaded, timeoutMS: 5000, message: "Timed out waiting for Dialog B to open.");
				await UITestHelper.WaitForIdle();

				EnableAccessibilityThroughDom();
				await UITestHelper.WaitFor(() => SemanticElementExists(first) && SemanticElementExists(insideB) && ActiveTrapHandle() == HandleOf(dialogs[1]), timeoutMS: 5000,
					message: "Timed out waiting for the semantic elements and Dialog B's trap.");
				await SettleAsync();
				var enabledLate = await RecordStepsAsync();
				await Task.WhenAll(showTasks);
				showTasks.Clear();

				await ShowStackedAsync(dialogs[0], insideA, showTasks);
				flyout.ShowAt(insideA);
				await UITestHelper.WaitFor(() => SemanticElementExists(first), timeoutMS: 5000, message: "Timed out waiting for the flyout's semantic elements.");
				await SettleAsync();
				await ShowStackedAsync(dialogs[1], insideB, showTasks);
				var enabledBefore = await RecordStepsAsync();

				var steps = new[] { "with both dialogs and the flyout open", "after closing Dialog B", "after closing the flyout", "after closing Dialog A" };
				for (var step = 0; step < steps.Length; step++)
				{
					var differences = SemanticStateDifferences(enabledBefore[step], enabledLate[step]);
					Assert.AreEqual("", differences,
						$"With accessibility enabled while a flyout of Dialog A was open under Dialog B, {steps[step]} the semantic elements must be as with all of them opened with accessibility on: {differences}");
				}
			}
			finally
			{
				flyout.Hide();
				await HideAllAsync(Enumerable.Reverse(dialogs), showTasks);
			}

			async Task<List<Dictionary<string, string>>> RecordStepsAsync()
			{
				var states = new List<Dictionary<string, string>> { SemanticState() };
				dialogs[1].Hide();
				await SettleAsync();
				states.Add(SemanticState());
				flyout.Hide();
				await SettleAsync();
				states.Add(SemanticState());
				dialogs[0].Hide();
				await SettleAsync();
				states.Add(SemanticState());
				return states;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Accessibility_Disabled_While_Dialog_Is_Open_Then_No_Trap_Is_Left()
		{
			var dialog = new FormDialog();
			await RunInDialogAsync(dialog, accessibility: true, async () =>
			{
				DisableAccessibility();
				await SettleAsync();

				Assert.AreEqual(0L, ActiveTrapHandle(), "No trap may be left once accessibility is disabled.");
				Assert.AreEqual("false", BrowserTabPrevented(), "With accessibility off, nothing may cancel the browser's Tab navigation.");
			});
		}

		// Hides the dialogs in the given order, recording the semantic elements' state before and after each close.
		private static async Task<List<Dictionary<string, string>>> RecordClosingStepsAsync(IReadOnlyList<ContentDialog> closeOrder)
		{
			var steps = new List<Dictionary<string, string>> { SemanticState() };
			foreach (var dialog in closeOrder)
			{
				dialog.Hide();
				await SettleAsync();
				steps.Add(SemanticState());
			}

			return steps;
		}

		// What the modal traps set on every semantic element, by element id.
		private static Dictionary<string, string> SemanticState()
			=> InvokeBrowserJs(
				"(function(){return [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-]')]" +
				".map(e => e.id + '=aria-hidden ' + e.getAttribute('aria-hidden') + ', tabindex ' + e.getAttribute('tabindex') + ', inert ' + e.hasAttribute('inert')).join('\\n');})()")
				.Split('\n', StringSplitOptions.RemoveEmptyEntries)
				.Select(line => line.Split('=', 2))
				.ToDictionary(pair => pair[0], pair => pair[1]);

		private static string SemanticStateDifferences(Dictionary<string, string> expected, Dictionary<string, string> actual)
			=> string.Join("; ", expected.Keys.Union(actual.Keys)
				.Select(id => (Id: id, Expected: expected.GetValueOrDefault(id, "no element"), Actual: actual.GetValueOrDefault(id, "no element")))
				.Where(x => x.Expected != x.Actual)
				.Select(x => $"{x.Id}: {x.Expected} expected, {x.Actual} found"));

		// Records the text of every assertive announcement from now on.
		private static void StartRecordingAnnouncements()
			=> InvokeBrowserJs(
				"(function(){window.__unoAnnounced = []; window.__unoAnnouncer?.disconnect();" +
				"window.__unoAnnouncer = new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => {" +
				"const p = n.parentElement; if (p && p.classList.contains('uno-aria-live') && p.getAttribute('aria-live') === 'assertive') { window.__unoAnnounced.push(n.textContent); } })));" +
				"window.__unoAnnouncer.observe(document.body, { childList: true, subtree: true }); return 'ok';})()");

		private static string[] RecordedAnnouncements()
			=> InvokeBrowserJs("(function(){window.__unoAnnouncer?.disconnect(); return (window.__unoAnnounced || []).join('\\n');})()")
				.Split('\n', StringSplitOptions.RemoveEmptyEntries);

		/// <summary>
		/// Records the semantic elements that exist now, with their state: the background of the dialog opened next.
		/// </summary>
		private static void SnapshotBackground(string name)
			=> InvokeBrowserJs(
				"(function(){window.__unoBackgrounds = window.__unoBackgrounds || {};" +
				$"window.__unoBackgrounds['{name}'] = [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-]')]" +
				".map(e => ({ id: e.id, hidden: e.getAttribute('aria-hidden'), tabIndex: e.getAttribute('tabindex') })); return 'ok';})()");

		// The recorded elements still present whose state differs from the recording.
		private static string BackgroundChanges(string name)
			=> InvokeBrowserJs(
				$"(function(){{return (window.__unoBackgrounds['{name}'] || []).map(x => [x, document.getElementById(x.id)])" +
				".filter(([x, e]) => e && (e.getAttribute('aria-hidden') !== x.hidden || e.getAttribute('tabindex') !== x.tabIndex))" +
				".map(([x, e]) => x.id + ' ' + e.getAttribute('role') + ' \"' + e.getAttribute('aria-label') + '\": aria-hidden ' + x.hidden + '->' + e.getAttribute('aria-hidden') + ', tabindex ' + x.tabIndex + '->' + e.getAttribute('tabindex')).join('; ');})()");

		/// <summary>
		/// What assistive technology gets of an open dialog: the role="dialog" node holding the given control, and how
		/// many of the recorded background elements (outside that node and not its ancestors) are still exposed or focusable.
		/// </summary>
		private static void AssertModal(UIElement inside, string title, string background, string step)
			=> StringAssert.Matches(ModalState(inside, background), new Regex($"^aria-modal=true label={Regex.Escape(title)} background exposed=0/[1-9][0-9]* focusable=0 dialog hidden=0$"),
				$"The dialog must be a labelled modal and everything behind it hidden from assistive technology, {step}.");

		private static string ModalState(UIElement inside, string background)
			=> InvokeBrowserJs(
				"(function(){" +
				$"const c = document.getElementById('{GetSemanticElementId(inside)}');" +
				"if (!c) { return 'no node for the control'; }" +
				"const m = c.closest('[role=dialog]');" +
				"if (!m) { return 'no dialog node'; }" +
				"const hidden = e => !!e.closest('[aria-hidden=true]');" +
				$"const bg = (window.__unoBackgrounds['{background}'] || []).map(x => document.getElementById(x.id)).filter(e => e && e !== m && !m.contains(e) && !e.contains(m));" +
				"const own = [m, ...m.querySelectorAll('[id^=uno-semantics-]')];" +
				"return 'aria-modal=' + m.getAttribute('aria-modal') + ' label=' + m.getAttribute('aria-label')" +
				" + ' background exposed=' + bg.filter(e => !hidden(e)).length + '/' + bg.length" +
				" + ' focusable=' + bg.filter(e => e.tabIndex >= 0).length" +
				" + ' dialog hidden=' + own.filter(hidden).length;" +
				"})()");

		/// <summary>
		/// Records, like <see cref="SnapshotBackground"/>, the semantic elements outside the dialog node holding the control.
		/// </summary>
		private static void SnapshotOutside(string name, UIElement inside)
			=> InvokeBrowserJs(
				"(function(){window.__unoBackgrounds = window.__unoBackgrounds || {};" +
				$"const m = document.getElementById('{GetSemanticElementId(inside)}').closest('[role=dialog]');" +
				$"window.__unoBackgrounds['{name}'] = [...document.querySelectorAll('#uno-semantics-root [id^=uno-semantics-]')].filter(e => e !== m && !m.contains(e) && !e.contains(m))" +
				".map(e => ({ id: e.id, hidden: e.getAttribute('aria-hidden'), tabIndex: e.getAttribute('tabindex') })); return 'ok';})()");

		// Where browser focus is (labels for known nodes), and whether it is hidden from assistive technology.
		private static string DomFocus(IReadOnlyDictionary<UIElement, string> labels)
		{
			var state = InvokeBrowserJs("(function(){const a = document.activeElement; if (!a || a === document.body) { return 'body hidden=0'; } return (a.id || a.nodeName) + ' hidden=' + (a.closest('[aria-hidden=true]') ? 1 : 0);})()");
			foreach (var pair in labels.OrderByDescending(p => GetSemanticElementId(p.Key).Length))
			{
				state = state.Replace(GetSemanticElementId(pair.Key), pair.Value, StringComparison.Ordinal);
			}

			return state;
		}

		private static string XamlFocus(IReadOnlyDictionary<UIElement, string> labels)
			=> FocusManager.GetFocusedElement(TestServices.WindowHelper.XamlRoot) is { } focused
				? focused is UIElement element && labels.TryGetValue(element, out var label) ? label : focused.GetType().Name
				: "null";

		private static bool IsHidden(UIElement element)
			=> InvokeBrowserJs($"(function(){{return document.getElementById('{GetSemanticElementId(element)}').closest('[aria-hidden=true]') ? '1' : '0';}})()") == "1";

		private static async Task PressKeyAsync(string key)
		{
			InvokeBrowserJs($"(function(){{const t = document.activeElement || document.body; const init = {{ key: '{key}', code: '{key}', bubbles: true, cancelable: true }}; t.dispatchEvent(new KeyboardEvent('keydown', init)); t.dispatchEvent(new KeyboardEvent('keyup', init)); return 'ok';}})()");
			await SettleAsync();
		}

		private static async Task ShowStackedAsync(ContentDialog dialog, UIElement inside, List<Task> showTasks)
		{
			showTasks.Add(dialog.ShowAsync().AsTask());
			await UITestHelper.WaitFor(() => ActiveTrapHandle() == HandleOf(dialog) && SemanticElementExists(inside), timeoutMS: 5000, message: $"Timed out waiting for the trap of '{dialog.Title}'.");
			await SettleAsync();
		}

		private static async Task HideAllAsync(IEnumerable<ContentDialog> dialogs, List<Task> showTasks)
		{
			foreach (var dialog in dialogs)
			{
				dialog.Hide();
			}

			await Task.WhenAll(showTasks);
			await UITestHelper.WaitForIdle();
		}

		private static ContentDialog StackedDialog(string title, UIElement content)
			=> new() { Title = title, Content = content, CloseButtonText = "Close " + title, XamlRoot = TestServices.WindowHelper.XamlRoot };

		private static long HandleOf(UIElement element) => (long)element.Visual.Handle;

		// The twin is never focused: focus changes a node's tabindex, so it is the reference for a late button's state.
		private static async Task LoadPageAsync(StackPanel page, Button opener, Button twin)
		{
			page.Children.Add(opener);
			page.Children.Add(twin);
			await UITestHelper.Load(page);
			await UITestHelper.WaitFor(() => SemanticElementExists(opener) && SemanticElementExists(twin), timeoutMS: 5000, message: "Timed out waiting for the page's semantic elements.");
			await FocusAsync(opener, accessibility: true);
		}

		// Whether an element's node is hidden from assistive technology (itself or an ancestor) and in the tab order.
		private static string HiddenState(UIElement element)
			=> InvokeBrowserJs($"(function(){{const e = document.getElementById('{GetSemanticElementId(element)}'); return 'hidden=' + (e.closest('[aria-hidden=true]') ? 1 : 0) + ' tabbable=' + (e.tabIndex >= 0 ? 1 : 0);}})()");

		// A split button's two part nodes: hidden from assistive technology (themselves or an ancestor), and in the tab order.
		private static string SplitButtonParts(SplitButton splitButton)
			=> InvokeBrowserJs($"(function(){{const id = '{GetSemanticElementId(splitButton)}'; return ['primary', 'secondary'].map(p => {{ const e = document.getElementById(id + '-' + p); return e ? p + ':hidden=' + (e.closest('[aria-hidden=true]') ? 1 : 0) + ',tabbable=' + (e.tabIndex >= 0 ? 1 : 0) : p + ':none'; }}).join(' ');}})()");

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

			/// <summary>
			/// A dialog named by its title, by its text content (no title), or by nothing (no title, no text content),
			/// and the name it is expected to have: WinUI names the dialog's popup from the content's first line.
			/// </summary>
			public static (FormDialog Dialog, string Name) Named(string nameSource)
			{
				var textContent = nameSource.Contains("content", StringComparison.Ordinal);
				var dialog = new FormDialog(withContent: !textContent);
				if (nameSource == "title")
				{
					return (dialog, "Dialog");
				}

				// An empty title (from a binding, say) names nothing, like no title.
				dialog.Dialog.Title = nameSource.StartsWith("empty title", StringComparison.Ordinal) ? "" : null;
				if (textContent)
				{
					// Leading blank lines don't make the name: WinUI's rule would give "...".
					var blankLines = nameSource == "content after blank lines" ? "\n \r\n\t" : "";
					dialog.Dialog.Content = blankLines + "Delete the file?\nIt can't be restored.";
					return (dialog, "Delete the file?...");
				}

				return (dialog, "Popup");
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
				=> Dialog.Content is StackPanel ? new UIElement[] { First, CheckBox1, CheckBox2, Ok, Cancel } : new UIElement[] { Ok, Cancel };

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

			var opener = new Button { Content = "Opener" };
			await UITestHelper.Load(opener);
			if (accessibility)
			{
				await UITestHelper.WaitFor(() => SemanticElementExists(opener), timeoutMS: 5000, message: "Timed out waiting for the opener's semantic element.");

				// Focus gives a node tabindex=0: focus the opener first, as focus comes back to it on close.
				await FocusAsync(opener, accessibility: true);
				SnapshotBackground("page");
			}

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
