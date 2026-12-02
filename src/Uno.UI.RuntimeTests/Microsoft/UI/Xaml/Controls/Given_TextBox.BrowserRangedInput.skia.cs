using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A keystroke travels between the TextBox and the browser's hidden input as an edit (written as one only into a
	// multi-line TextBox's textarea); the whole text crosses on the paths that need it (focus, an app's Text, paste, undo,
	// a composition, an edit the TextBox changed, a mismatch).
	public partial class Given_TextBox
	{
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Browser_Keystroke_Is_Written_As_An_Edit(bool acceptsReturn)
		{
			var text = acceptsReturn ? "first\rsecond \U0001F600\rthird" : "first second \U0001F600 third";
			var SUT = await LoadFocusedForRangedInput(text, acceptsReturn, caret: 5);
			if (acceptsReturn)
			{
				SkipWhereEditsAreNotWritten();
			}
			var scroll = GetDocumentScroll();
			InstallInputProbe();
			try
			{
				// The first keystroke after focus writes the whole text: the TextBox doesn't know yet what the input holds. A
				// single-line input takes every keystroke whole: Chrome lays it out the same either way.
				TypeKey(SUT, 'a');
				Assert.AreEqual("1|0|0|0", GetInputProbe(), "value writes|edits|whole reads|edit reads");

				TypeKey(SUT, 'b');
				if (acceptsReturn)
				{
					PressKey(SUT, VirtualKey.Enter, '\r');
					PressKey(SUT, VirtualKey.Back);
				}
				PressKey(SUT, VirtualKey.Delete);

				var expected = acceptsReturn ? "firstabsecond \U0001F600\rthird" : "firstabsecond \U0001F600 third";
				Assert.AreEqual(expected, SUT.Text);
				Assert.AreEqual(7, SUT.SelectionStart);
				Assert.AreEqual(acceptsReturn ? "1|4|0|0" : "3|0|0|0", GetInputProbe(), "value writes|edits|whole reads|edit reads");
				// A whole write puts the input's caret back once the browser reports the selection change.
				await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");
				Assert.AreEqual(scroll, GetDocumentScroll(), "writing an edit must not scroll the page");
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A TextChanging handler swaps an emoji for another with the same high surrogate: the edit written to the input must
		// carry the whole pair, or a lone surrogate reaches the browser.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Keystroke_Edit_Splits_Surrogate_Pair()
		{
			var SUT = await LoadFocusedForRangedInput("a\U0001F600b", acceptsReturn: true, caret: 4);
			SkipWhereEditsAreNotWritten();
			SUT.TextChanging += (_, _) =>
			{
				if (SUT.Text.Contains("\U0001F600x"))
				{
					SUT.Text = SUT.Text.Replace("\U0001F600x", "\U0001F603");
				}
			};
			InstallInputProbe();
			try
			{
				TypeKey(SUT, 'c');
				SUT.Select(3, 0);
				await WindowHelper.WaitForIdle();
				TypeKey(SUT, 'x');

				Assert.AreEqual("a\U0001F603bc", SUT.Text);
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.ValueWrites), "only the first keystroke writes the whole text");
				Assert.AreEqual("a\U0001F603bc", GetHiddenInputValue());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A soft keyboard's keystrokes, applied by the browser: the first after focus is read whole, the next ones as edits,
		// and the TextBox, taking them as they are, writes nothing back.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Soft_Keyboard_Edit_Is_Read_As_An_Edit()
		{
			var SUT = await LoadFocusedForRangedInput("one\rtwo", acceptsReturn: true, caret: 7);
			SkipWhereThreaded();
			InstallInputProbe();
			try
			{
				InvokeBrowserJs(SoftKeyboardInsert("x"));
				InvokeBrowserJs(SoftKeyboardInsert("\\n"));
				InvokeBrowserJs(SoftKeyboardInsert("\U0001F600"));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual("one\rtwox\r\U0001F600", SUT.Text);
				Assert.AreEqual(11, SUT.SelectionStart);
				Assert.AreEqual("0|0|1|2", GetInputProbe(), "value writes|edits|whole reads|edit reads");
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The TextBox keeps other text than the browser's edit (MaxLength, a TextChanging handler): the input gets the whole
		// text back, and the next keystroke is read as an edit again.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow("MaxLength", "abc", "abc")]
		[DataRow("TextChanging", "abcd", "ABCD")]
		public async Task When_Browser_Soft_Keyboard_Edit_Is_Changed_By_TextBox(string change, string typed, string kept)
		{
			var SUT = await LoadFocusedForRangedInput("ab", acceptsReturn: false, caret: 2);
			SkipWhereThreaded();
			if (change == "MaxLength")
			{
				SUT.MaxLength = 3;
			}
			else
			{
				SUT.TextChanging += (_, _) => SUT.Text = SUT.Text.ToUpperInvariant();
			}

			// Read whole: the TextBox then tells the input what it holds.
			InvokeBrowserJs(SoftKeyboardInsert("c"));
			await WindowHelper.WaitForIdle();
			InstallInputProbe();
			try
			{
				InvokeBrowserJs(SoftKeyboardInsert("d"));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(kept, SUT.Text);
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.ValueWrites), $"the input gets the TextBox's text back instead of '{typed}'");
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.EditReads));
				Assert.AreEqual(0, GetInputProbeCount(InputProbe.WholeReads));
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());

				SUT.Select(0, 0);
				await WindowHelper.WaitForIdle();
				InvokeBrowserJs(SoftKeyboardInsert("z"));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(2, GetInputProbeCount(InputProbe.EditReads), "the next keystroke is read as an edit again");
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// An app's Text, a paste and an undo write the whole text; keystrokes between them are edits.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Text_Paste_And_Undo_Write_Whole_Text()
		{
			var SUT = await LoadFocusedForRangedInput("hello", acceptsReturn: true, caret: 5);
			SkipWhereEditsAreNotWritten();
			TypeKey(SUT, '!');
			InstallInputProbe();
			try
			{
				TypeKey(SUT, '?');
				Assert.AreEqual("0|1|0|0", GetInputProbe(), "value writes|edits|whole reads|edit reads");

				SUT.Text = "changed";
				SUT.Select(7, 0);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.ValueWrites), "an app's Text is written whole");
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());

				TypeKey(SUT, 's');
				Assert.AreEqual(2, GetInputProbeCount(InputProbe.Edits));

				// A paste event on the input, whose listener pastes through the TextBox. Firefox hands a scripted paste event's
				// listener an empty DataTransfer: there the test makes the listener's own call instead.
				Assert.AreEqual("ok", InvokeBrowserJs("""
					(function() {
						const paste = target => {
							const d = new DataTransfer();
							d.setData('text/plain', 'zz');
							target.dispatchEvent(new ClipboardEvent('paste', { clipboardData: d, bubbles: true, cancelable: true }));
						};
						const probe = document.createElement('div');
						let seen = '';
						probe.addEventListener('paste', e => seen = e.clipboardData ? e.clipboardData.getData('text') : '');
						paste(probe);
						if (seen === 'zz') {
							paste(document.getElementById('uno-input'));
						} else {
							globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.onNativePaste('zz');
						}
						return 'ok';
					})()
					"""));
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("changedszz", SUT.Text);
				Assert.AreEqual(2, GetInputProbeCount(InputProbe.ValueWrites), "a paste is written whole");
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());

				SUT.Undo();
				await WindowHelper.WaitForIdle();
				Assert.AreNotEqual("changedszz", SUT.Text, "the undo takes the paste back");
				Assert.AreEqual(3, GetInputProbeCount(InputProbe.ValueWrites), "an undo is written whole");
				Assert.AreEqual(2, GetInputProbeCount(InputProbe.Edits));
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The input's value changed without an input event (the TextBox never heard of it): the next keystroke can't be an
		// edit of what the TextBox thinks the input holds, so the TextBox's whole text goes back.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Input_Changed_Unseen_Then_Keystroke_Writes_Whole_Text()
		{
			var SUT = await LoadFocusedForRangedInput("abc", acceptsReturn: true, caret: 3);
			SkipWhereInputIsOffscreen();
			TypeKey(SUT, 'd');
			// Same length, other text: only a comparison of the values notices.
			InvokeBrowserJs("(function(){const t=document.getElementById('uno-input');t.value='wxyz';t.setSelectionRange(4,4);return 'ok';})()");
			InstallInputProbe();
			try
			{
				TypeKey(SUT, 'e');

				Assert.AreEqual("abcde", SUT.Text);
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.ValueWrites));
				Assert.AreEqual(0, GetInputProbeCount(InputProbe.Edits));
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A composition is read whole, as the IME's events need; the keystroke after it is an edit again.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Composition_Is_Read_Whole()
		{
			var SUT = await LoadFocusedForRangedInput("ab", acceptsReturn: false, caret: 2);
			SkipWhereThreaded();
			InvokeBrowserJs(SoftKeyboardInsert("c"));
			await WindowHelper.WaitForIdle();
			InstallInputProbe();
			try
			{
				await ReplayOnHiddenInput(ImeStart() + ImeCompose(3, 3, "k", "abck", 4));
				await ReplayOnHiddenInput(ImeCompose(3, 4, "ka", "abcka", 5));
				await ReplayOnHiddenInput(ImeEnd("ka"));

				Assert.AreEqual("abcka", SUT.Text);
				Assert.AreEqual(0, GetInputProbeCount(InputProbe.EditReads), "a composition is read whole");
				Assert.IsTrue(GetInputProbeCount(InputProbe.WholeReads) > 0);

				// The first keystroke after it may be read whole, depending on whether the composition's end wrote the text.
				InvokeBrowserJs(SoftKeyboardInsert("z"));
				InvokeBrowserJs(SoftKeyboardInsert("y"));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual("abckazy", SUT.Text);
				Assert.IsTrue(GetInputProbeCount(InputProbe.EditReads) >= 1, "keystrokes after the composition are edits again");
				Assert.AreEqual(MirrorOf(SUT), GetHiddenInputValueAndCaret());
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A handler sets Text to something else and back while the TextBox applies the browser's keystroke: the input got the
		// other text, so the TextBox's text must go back to it, or the next keystroke would be read from the other text.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Soft_Keyboard_Edit_Handler_Sets_Text_Away_And_Back()
		{
			var SUT = await LoadFocusedForRangedInput("ab", acceptsReturn: true, caret: 2);
			SkipWhereThreaded();
			// Read whole: the TextBox then tells the input what it holds.
			InvokeBrowserJs(SoftKeyboardInsert("c"));
			await WindowHelper.WaitForIdle();
			var bounced = false;
			SUT.TextChanging += (_, _) =>
			{
				if (!bounced && SUT.Text == "abcx")
				{
					bounced = true;
					SUT.Text = "elsewhere";
					SUT.Text = "abcx";
				}
			};
			InstallInputProbe();
			try
			{
				InvokeBrowserJs(SoftKeyboardInsert("x"));
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(bounced);
				Assert.AreEqual("abcx", SUT.Text);
				Assert.AreEqual(1, GetInputProbeCount(InputProbe.EditReads));
				await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");

				InvokeBrowserJs(SoftKeyboardInsert("y"));
				await WindowHelper.WaitForIdle();

				Assert.AreEqual("abcxy", SUT.Text);
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The browser's editing is removed, throws, or refuses (an extension or a polyfill replacing it): the keystroke is
		// written whole, every time, and the TextBox never sees an exception.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow("throws")]
		[DataRow("refuses")]
		[DataRow("missing")]
		public async Task When_Browser_Editing_Fails_Keystroke_Writes_Whole_Text(string failure)
		{
			var SUT = await LoadFocusedForRangedInput("hello", acceptsReturn: true, caret: 5);
			SkipWhereInputIsOffscreen();
			TypeKey(SUT, '!');
			InstallInputProbe();
			var stub = failure switch
			{
				"throws" => "document.execCommand=function(){throw new Error('blocked');};",
				"refuses" => "document.execCommand=function(){return false;};",
				_ => "window.__unoExecCommand=Document.prototype.execCommand;delete document.execCommand;Document.prototype.execCommand=undefined;",
			};
			InvokeBrowserJs($"(function(){{{stub}return 'ok';}})()");
			try
			{
				TypeKey(SUT, 'a');
				TypeKey(SUT, 'b');

				Assert.AreEqual("hello!ab", SUT.Text);
				Assert.AreEqual(2, GetInputProbeCount(InputProbe.ValueWrites), "each keystroke is written whole");
				await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");
			}
			finally
			{
				InvokeBrowserJs("(function(){if(window.__unoExecCommand){Document.prototype.execCommand=window.__unoExecCommand;delete window.__unoExecCommand;}return 'ok';})()");
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// MaxLength refuses typed keys: nothing goes to the input and no undo step is left. The keys that go in are written as
		// before, and undo takes them back.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Browser_Keystroke_Refused_By_MaxLength_Then_Undo()
		{
			var SUT = await LoadFocusedForRangedInput("ab\rcd", acceptsReturn: true, caret: 5);
			SkipWhereEditsAreNotWritten();
			SUT.MaxLength = 5;
			InstallInputProbe();
			try
			{
				TypeKey(SUT, 'x');
				Assert.AreEqual("ab\rcd", SUT.Text);
				Assert.AreEqual("0|0|0|0", GetInputProbe(), "value writes|edits|whole reads|edit reads");

				// The first keystroke after focus writes the whole text, the next one an edit.
				PressKey(SUT, VirtualKey.Back);
				TypeKey(SUT, 'y');
				TypeKey(SUT, 'z');
				Assert.AreEqual("ab\rcy", SUT.Text);
				Assert.AreEqual("1|1|0|0", GetInputProbe(), "value writes|edits|whole reads|edit reads");
				await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");

				// Backspace and the key after it are one typing run.
				SUT.Undo();
				Assert.AreEqual("ab\rcd", SUT.Text);
				Assert.IsFalse(SUT.CanUndo, "the refused keys left no step of their own");
				await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");
			}
			finally
			{
				RemoveInputProbe();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The browser's own undo and redo, by both routes: an editing command (its Edit menu), which raises beforeinput first, and
		// a page's execCommand, which doesn't. The browser's history goes stale once the TextBox changes or refuses what was
		// typed: the TextBox steps through its own, and the browser can still redo after its undo.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow("plain", false, true)]
		[DataRow("TextChanging", false, true)]
		[DataRow("TextChanging", false, false)]
		[DataRow("TextChanging", true, true)]
		[DataRow("TextChanging", true, false)]
		[DataRow("MaxLength", false, true)]
		[DataRow("MaxLength", false, false)]
		public async Task When_Browser_Own_Undo_And_Redo_Follow_TextBox_History(string change, bool acceptsReturn, bool isEditingCommand)
		{
			var SUT = await LoadFocusedForRangedInput("", acceptsReturn, caret: 0);
			if (change == "MaxLength")
			{
				SUT.MaxLength = 3;
			}
			else if (change == "TextChanging")
			{
				SUT.TextChanging += (_, _) =>
				{
					var upper = SUT.Text.ToUpperInvariant();
					if (upper != SUT.Text)
					{
						var caret = SUT.SelectionStart;
						SUT.Text = upper;
						SUT.SelectionStart = caret;
					}
				};
			}

			try
			{
				await BrowserInsertText(SUT, acceptsReturn ? "a\\nb" : "ab");
				if (change == "MaxLength")
				{
					await BrowserInsertText(SUT, "cd");
				}

				var typed = acceptsReturn ? "a\rb" : "ab";
				typed = change == "TextChanging" ? typed.ToUpperInvariant() : typed;
				Assert.AreEqual(typed, SUT.Text);
				SkipWhereBrowserHasNothingToUndo();

				Assert.AreEqual("", await BrowserHistory(SUT, "undo", isEditingCommand));
				Assert.AreEqual(typed, await BrowserHistory(SUT, "redo", isEditingCommand));
				Assert.AreEqual("", await BrowserHistory(SUT, "undo", isEditingCommand));
				Assert.AreEqual(typed, await BrowserHistory(SUT, "redo", isEditingCommand));
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The browser's history has one step here and the TextBox's two: a key typed into a single-line TextBox writes the
		// input's value, which the browser doesn't record. Its undo and redo reach all of the TextBox's steps.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Browser_Own_Undo_And_Redo_Have_Fewer_Steps_Than_TextBox(bool isEditingCommand)
		{
			var SUT = await LoadFocusedForRangedInput("", acceptsReturn: false, caret: 0);
			try
			{
				TypeKey(SUT, 'a');
				TypeKey(SUT, 'b');
				await WindowHelper.WaitForIdle();
				SUT.Select(0, 0);
				await WindowHelper.WaitForIdle();
				await BrowserInsertText(SUT, "z");
				Assert.AreEqual("zab", SUT.Text);

				Assert.AreEqual("ab", await BrowserHistory(SUT, "undo", isEditingCommand));
				Assert.AreEqual("", await BrowserHistory(SUT, "undo", isEditingCommand));
				Assert.AreEqual("ab", await BrowserHistory(SUT, "redo", isEditingCommand));
				Assert.AreEqual("zab", await BrowserHistory(SUT, "redo", isEditingCommand));
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// An app's Text empties the TextBox's history, but not always the browser's, whose undo and redo then change nothing.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Browser_Own_Undo_And_Redo_Without_A_TextBox_Step(bool isEditingCommand)
		{
			var SUT = await LoadFocusedForRangedInput("", acceptsReturn: false, caret: 0);
			try
			{
				await BrowserInsertText(SUT, "ab");
				SUT.Text = "text";
				SUT.Select(2, 0);
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(SUT.CanUndo);

				Assert.AreEqual("text", await BrowserHistory(SUT, "undo", isEditingCommand));
				Assert.AreEqual("text", await BrowserHistory(SUT, "redo", isEditingCommand));
				Assert.AreEqual(2, SUT.SelectionStart);
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The two TextBoxes share the browser's input, and with it the browser's history: what was typed into the first one must
		// not come back in the second.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		[DataRow(true)]
		[DataRow(false)]
		public async Task When_Browser_Own_Undo_And_Redo_After_Focus_Moved_To_Another_TextBox(bool isEditingCommand)
		{
			DisableAccessibility();
			var first = new TextBox { Width = 200 };
			var second = new TextBox { Width = 200 };
			try
			{
				await UITestHelper.Load(new StackPanel { Children = { first, second } }, p => p.IsLoaded);
				first.Focus(FocusState.Programmatic);
				await WaitForMirror(first);
				await BrowserInsertText(first, "ab");
				second.Focus(FocusState.Programmatic);
				await WaitForMirror(second);

				Assert.AreEqual("", await BrowserHistory(second, "undo", isEditingCommand));
				Assert.AreEqual("", await BrowserHistory(second, "redo", isEditingCommand));
				await BrowserInsertText(second, "c");
				Assert.AreEqual("", await BrowserHistory(second, "undo", isEditingCommand));
				Assert.AreEqual("c", await BrowserHistory(second, "redo", isEditingCommand));
				Assert.AreEqual("ab", first.Text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// Chrome's undo ends an open composition without a compositionend. The steps after it must be the TextBox's too: the
		// browser's would replay the text an upper-casing handler replaced.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Own_Undo_Ends_Composition_Then_TextBox_History_Is_Followed()
		{
			var SUT = await LoadFocusedForRangedInput("", acceptsReturn: false, caret: 0);
			SUT.TextChanging += (_, _) =>
			{
				var upper = SUT.Text.ToUpperInvariant();
				if (upper != SUT.Text)
				{
					var caret = SUT.SelectionStart;
					SUT.Text = upper;
					SUT.SelectionStart = caret;
				}
			};
			var ended = 0;
			SUT.TextCompositionEnded += (_, _) => ended++;
			try
			{
				await BrowserInsertText(SUT, "ab");
				Assert.AreEqual("AB", SUT.Text);
				// The composition's text enters the browser's real history.
				await ReplayOnHiddenInput(ImeStart() + "t.dispatchEvent(new CompositionEvent('compositionupdate',{data:'k'}));document.execCommand('insertText',false,'k');");
				Assert.AreEqual("ABK", SUT.Text);

				Assert.AreEqual("", await BrowserHistory(SUT, "undo", isEditingCommand: false));
				Assert.AreEqual(1, ended, "the undo ended the composition");
				Assert.AreEqual("", await BrowserHistory(SUT, "undo", isEditingCommand: false));
				Assert.AreEqual("ABK", await BrowserHistory(SUT, "redo", isEditingCommand: false));
				Assert.AreEqual("ABK", await BrowserHistory(SUT, "redo", isEditingCommand: false));
				Assert.AreEqual(1, ended);
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// The same undo when a TextCompositionEnded handler moves focus: it must not reach the TextBox that got the focus.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Own_Undo_Ends_Composition_And_Handler_Moves_Focus()
		{
			DisableAccessibility();
			var first = new TextBox { Width = 200 };
			var second = new TextBox { Width = 200 };
			first.TextCompositionEnded += (_, _) => second.Focus(FocusState.Programmatic);
			try
			{
				await UITestHelper.Load(new StackPanel { Children = { first, second } }, p => p.IsLoaded);
				second.Focus(FocusState.Programmatic);
				await WaitForMirror(second);
				await BrowserInsertText(second, "c");
				first.Focus(FocusState.Programmatic);
				await WaitForMirror(first);
				await BrowserInsertText(first, "ab");
				await ReplayOnHiddenInput(ImeStart() + "t.dispatchEvent(new CompositionEvent('compositionupdate',{data:'k'}));document.execCommand('insertText',false,'k');");
				Assert.AreEqual("abk", first.Text);

				Assert.AreEqual("c", await BrowserHistory(second, "undo", isEditingCommand: false));
				Assert.AreSame(second, FocusManager.GetFocusedElement(second.XamlRoot));
				Assert.AreEqual("abk", first.Text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// Threaded, the UI thread takes the undo later than the browser raises it: a TextBox that got the focus in between must
		// keep its text.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Own_Undo_Is_Queued_And_Focus_Moves()
		{
			if (!Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled)
			{
				Assert.Inconclusive("Only threaded WebAssembly queues the undo.");
			}

			DisableAccessibility();
			var first = new TextBox { Width = 200 };
			var second = new TextBox { Width = 200 };
			try
			{
				await UITestHelper.Load(new StackPanel { Children = { first, second } }, p => p.IsLoaded);
				second.Focus(FocusState.Programmatic);
				await WaitForMirror(second);
				await BrowserInsertText(second, "c");
				first.Focus(FocusState.Programmatic);
				await WaitForMirror(first);
				await BrowserInsertText(first, "ab");

				// The UI thread is blocked while the browser undoes, and moves focus before it gets to the undo.
				InvokeBrowserJs("(function(){window.__unoUndone='';setTimeout(function(){window.__unoUndone=String(document.execCommand('undo'));},50);return 'ok';})()");
				System.Threading.Thread.Sleep(500);
				Assert.AreEqual("true", InvokeBrowserJs("(function(){return window.__unoUndone;})()"));
				second.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				await WaitForMirror(second);

				Assert.AreEqual("c", second.Text);
				Assert.AreEqual("ab", first.Text);
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A RichEditBox takes what the browser's undo and redo leave in the input, also when the undo ends a composition.
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Browser_Own_Undo_Ends_Composition_In_RichEditBox()
		{
			DisableAccessibility();
			var SUT = new RichEditBox { Width = 300 };
			string GetText()
			{
				SUT.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var text);
				return $"{text.TrimEnd('\r')},{GetHiddenInputValue()}";
			}
			try
			{
				await UITestHelper.Load(SUT);
				SUT.Focus(FocusState.Programmatic);
				await UITestHelper.WaitFor(() => GetHiddenInputValue() == "", timeoutMS: 3000, message: "the hidden input should exist");
				await ReplayOnHiddenInput("document.execCommand('insertText',false,'ab');");
				await ReplayOnHiddenInput(ImeStart() + "t.dispatchEvent(new CompositionEvent('compositionupdate',{data:'k'}));document.execCommand('insertText',false,'k');");
				await UITestHelper.WaitFor(() => GetText() == "abk,abk", timeoutMS: 3000, message: "the RichEditBox should have the composition");

				foreach (var (command, expected) in new[] { ("undo", "ab,ab"), ("redo", "abk,abk"), ("undo", "ab,ab") })
				{
					await ReplayOnHiddenInput($"document.execCommand('{command}');");
					await UITestHelper.WaitFor(() => GetText() == expected, timeoutMS: 3000, message: $"after {command}, the RichEditBox and the input have '{GetText()}'");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// Which engines write edits, from the user agent where userAgentData is missing (it exists only on HTTPS and localhost).
		[TestMethod]
		[RunsOnUIThread]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
		public void When_Browser_Engine_Is_Detected_For_Edit_Writes()
		{
			var table = new (string Name, string UserAgent, bool WritesEdits)[]
			{
				("Chrome, Windows", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36", true),
				("Edge, Windows", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0", true),
				("Opera, Windows", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 OPR/115.0.0.0", true),
				("Chrome, macOS", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36", true),
				("Chrome, Android", "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36", true),
				("Samsung Internet", "Mozilla/5.0 (Linux; Android 14; SM-S918B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/26.0 Chrome/122.0.0.0 Mobile Safari/537.36", true),
				("Chrome, iOS", "Mozilla/5.0 (iPhone; CPU iPhone OS 17_7 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/131.0.6778.73 Mobile/15E148 Safari/604.1", false),
				("Edge, iOS", "Mozilla/5.0 (iPhone; CPU iPhone OS 17_7 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 EdgiOS/131.0.2903.68 Mobile/15E148 Safari/605.1.15", false),
				("Safari, macOS", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15", false),
				("Safari, iPhone", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1", false),
				("Firefox, Windows", "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0", true),
				("Firefox, macOS", "Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:133.0) Gecko/20100101 Firefox/133.0", true),
				("Firefox, Android", "Mozilla/5.0 (Android 14; Mobile; rv:133.0) Gecko/133.0 Firefox/133.0", true),
				("Firefox, iOS", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) FxiOS/133.0 Mobile/15E148 Safari/605.1.15", false),
				// Hypothetical: real iOS browsers say CriOS/EdgiOS instead of Chrome/, but any iOS browser is WebKit.
				("iOS, with a Chrome/ token", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile/15E148 Safari/604.1", false),
			};
			foreach (var (name, userAgent, writesEdits) in table)
			{
				var actual = InvokeBrowserJs($"(function(){{return String(globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.writesEditsFor('{userAgent}', null));}})()");
				Assert.AreEqual(writesEdits ? "true" : "false", actual, name);
			}

			// Where userAgentData exists, its brands decide.
			Assert.AreEqual("true", InvokeBrowserJs("(function(){return String(globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.writesEditsFor('Firefox/1', ['Not_A Brand', 'Chromium', 'Google Chrome']));})()"));
			Assert.AreEqual("false", InvokeBrowserJs("(function(){return String(globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.writesEditsFor('Chrome/131.0', ['Not A(Brand']));})()"));
		}

		private enum InputProbe
		{
			ValueWrites = 0,
			Edits = 1,
			WholeReads = 2,
			EditReads = 3,
		}

		private static async Task<TextBox> LoadFocusedForRangedInput(string text, bool acceptsReturn, int caret)
		{
			// Accessibility types through per-element semantic inputs instead of the shared one under test.
			DisableAccessibility();

			// AcceptsReturn first: a single-line TextBox keeps only the first line of its Text.
			var SUT = new TextBox { Width = 300, AcceptsReturn = acceptsReturn, Text = text };
			await UITestHelper.Load(SUT);
			SUT.Focus(FocusState.Programmatic);
			SUT.Select(caret, 0);
			await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(SUT), timeoutMS: 3000, message: "the hidden input should mirror the TextBox");
			return SUT;
		}

		// The hidden input's value and caret for the TextBox's text and caret: a textarea breaks lines with \n.
		private static string MirrorOf(TextBox textBox) => $"{textBox.Text.Replace('\r', '\n')}|{textBox.SelectionStart}";

		private static string GetHiddenInputValueAndCaret()
			=> InvokeBrowserJs("(function(){const t=document.getElementById('uno-input');return t ? t.value + '|' + t.selectionStart : 'missing';})()");

		// Typed through the browser's editing, which records it in the browser's history.
		private static async Task BrowserInsertText(TextBox textBox, string text)
		{
			InvokeBrowserJs($"(function(){{return String(document.execCommand('insertText',false,'{text}'));}})()");
			await WaitForMirror(textBox);
		}

		// Runs the browser's own undo or redo and returns the TextBox's text. An editing command does nothing when the browser
		// has no such step, and raises a beforeinput event that can cancel it; execCommand then runs it on the real history.
		private static async Task<string> BrowserHistory(TextBox textBox, string command, bool isEditingCommand)
		{
			var inputType = command == "undo" ? "historyUndo" : "historyRedo";
			var guard = isEditingCommand
				? $"if(!document.queryCommandEnabled('{command}')||!document.getElementById('uno-input').dispatchEvent(new InputEvent('beforeinput',{{inputType:'{inputType}',bubbles:true,cancelable:true}}))){{return 'ok';}}"
				: "";
			InvokeBrowserJs($"(function(){{{guard}document.execCommand('{command}');return 'ok';}})()");
			await WaitForMirror(textBox);
			return textBox.Text;
		}

		private static async Task WaitForMirror(TextBox textBox)
		{
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitFor(() => GetHiddenInputValueAndCaret() == MirrorOf(textBox), timeoutMS: 3000, message: $"the hidden input should mirror the TextBox, it is '{GetHiddenInputValueAndCaret()}'");
		}

		// Firefox empties the input's history when the TextBox writes its value: there the browser has nothing to undo.
		private static void SkipWhereBrowserHasNothingToUndo()
		{
			if (InvokeBrowserJs("(function(){return String(document.queryCommandEnabled('undo'));})()") != "true")
			{
				Assert.Inconclusive("This browser has nothing to undo after the TextBox wrote the input's value.");
			}
		}

		private static string GetHiddenInputValue()
			=> InvokeBrowserJs("(function(){const t=document.getElementById('uno-input');return t ? t.value : 'missing';})()");

		// Edits are written only by the engines writesEditsFor names, and not to iOS's off-screen input (see applyEdit).
		private static void SkipWhereEditsAreNotWritten()
		{
			SkipWhereThreaded();
			SkipWhereInputIsOffscreen();
			if (InvokeBrowserJs("(function(){return String(globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension.writesEdits);})()") != "true")
			{
				Assert.Inconclusive("This engine takes every keystroke as the whole text (see writesEditsFor).");
			}
		}

		// Threaded, every call into .NET is queued, so no direction can wait for the TextBox's answer: keystrokes cross
		// whole both ways.
		private static void SkipWhereThreaded()
		{
			if (Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled)
			{
				Assert.Inconclusive("Threaded WebAssembly takes every keystroke as the whole text.");
			}
		}

		// iOS keeps the input off-screen and writes keystrokes whole (see applyEdit).
		private static void SkipWhereInputIsOffscreen()
		{
			if (InvokeBrowserJs("(function(){const t=document.getElementById('uno-input');return t ? (t.dataset.unoPlacement ?? '') : 'missing';})()") == "offscreen")
			{
				Assert.Inconclusive("The off-screen input of iOS takes every keystroke as the whole text.");
			}
		}

		private static string GetDocumentScroll()
			=> InvokeBrowserJs("(function(){const s=document.scrollingElement;return [window.scrollX,window.scrollY,s?s.scrollLeft:0,s?s.scrollTop:0,document.body.scrollLeft,document.body.scrollTop].join(',');})()");

		// A key typed into the TextBox itself, as a desktop keyboard's keydown reaches it.
		private static void TypeKey(TextBox textBox, char c)
			=> textBox.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(textBox, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));

		private static void PressKey(TextBox textBox, VirtualKey key, char? unicodeKey = null)
			=> textBox.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(textBox, key, VirtualKeyModifiers.None, unicodeKey: unicodeKey));

		// A soft keyboard's keystroke: the browser applies it at the caret, then raises input.
		private static string SoftKeyboardInsert(string data)
			=> $"(function(){{const t=document.getElementById('uno-input');t.setRangeText('{data}',t.selectionStart,t.selectionEnd,'end');t.dispatchEvent(new InputEvent('input',{{inputType:'insertText',data:'{data}'}}));return 'ok';}})()";

		// Counts what crosses between the hidden input and the TextBox: whole-value writes, edits written through the
		// browser's editing, whole-text reads and edit reads.
		private static void InstallInputProbe()
			=> Assert.AreEqual("ok", InvokeBrowserJs("""
				(function() {
					const t = document.getElementById('uno-input');
					const ex = globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension._exports;
					if (!t || !ex) {
						return 'missing';
					}
					const p = { counts: [0, 0, 0, 0], whole: ex.OnInputTextChanged, edit: ex.OnInputTextEdited };
					window.__unoInputProbe = p;
					const d = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(t), 'value');
					Object.defineProperty(t, 'value', { configurable: true, get() { return d.get.call(this); }, set(v) { p.counts[0]++; d.set.call(this, v); } });
					document.execCommand = function () { p.counts[1]++; return Document.prototype.execCommand.apply(this, arguments); };
					ex.OnInputTextChanged = function () { p.counts[2]++; return p.whole.apply(this, arguments); };
					if (p.edit) {
						ex.OnInputTextEdited = function () { p.counts[3]++; return p.edit.apply(this, arguments); };
					}
					return ex.OnInputTextChanged !== p.whole ? 'ok' : 'exports are read-only';
				})()
				"""));

		private static string GetInputProbe()
			=> InvokeBrowserJs("(function(){const p=window.__unoInputProbe;return p ? p.counts.join('|') : 'missing';})()");

		private static int GetInputProbeCount(InputProbe counter)
			=> int.Parse(GetInputProbe().Split('|')[(int)counter]);

		private static void RemoveInputProbe()
			=> InvokeBrowserJs("""
				(function() {
					const p = window.__unoInputProbe;
					if (!p) {
						return 'ok';
					}
					const t = document.getElementById('uno-input');
					if (t) {
						delete t.value;
					}
					delete document.execCommand;
					const ex = globalThis.Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension._exports;
					ex.OnInputTextChanged = p.whole;
					if (p.edit) {
						ex.OnInputTextEdited = p.edit;
					}
					delete window.__unoInputProbe;
					return 'ok';
				})()
				""");
	}
}
