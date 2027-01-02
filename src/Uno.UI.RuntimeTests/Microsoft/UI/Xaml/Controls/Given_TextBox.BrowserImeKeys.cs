#if __SKIA__
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// The keys an IME takes while composing (to pick a candidate, commit or cancel) are the IME's, release included: the
/// control raises neither KeyDown nor KeyUp for them. A real IME can't be driven in the test browser, so these tests
/// dispatch synthetic events on the hidden native input, key and composition events in the order each browser engine
/// sends them.
/// </summary>
public partial class Given_TextBox
{
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Commits_With_Enter_Chromium()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		// Chromium: the committing key is sent as the IME's "Process" key while composing, and its release, after
		// compositionend, as a plain Enter.
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: false);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("日本", SUT.Text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	[DataRow(229)]
	[DataRow(13)]
	public async Task When_IME_Commits_With_Enter_WebKit(int releaseKeyCode)
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		// WebKit: compositionend first, then the committing key as Enter with keyCode 229, no longer composing.
		await CommitNihon(inputAfterEnd: false);
		DispatchImeKey("keydown", "Enter", "Enter", keyCode: 229, isComposing: false);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: releaseKeyCode, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("日本", SUT.Text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Commits_With_Enter_Gecko()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		// Gecko: as Chromium, but the commit's input event comes after compositionend.
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: true);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("日本", SUT.Text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Commits_With_Enter_AcceptsReturn()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = new TextBox { AcceptsReturn = true };
		await UITestHelper.Load(SUT);
		await FocusHiddenInput(SUT);
		var keys = TrackKeys(SUT);

		foreach (var webKit in new[] { false, true })
		{
			await ComposeNihon();
			if (webKit)
			{
				await CommitNihon(inputAfterEnd: false);
				DispatchImeKey("keydown", "Enter", "Enter", keyCode: 229, isComposing: false);
				DispatchImeKey("keyup", "Enter", "Enter", keyCode: 229, isComposing: false);
			}
			else
			{
				DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
				await CommitNihon(inputAfterEnd: false);
				DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("日本", SUT.Text, webKit ? "WebKit" : "Chromium");
			CollectionAssert.AreEqual(new string[0], keys, (webKit ? "WebKit: " : "Chromium: ") + string.Join(", ", keys));

			SUT.Text = "";
			SetHiddenInputValue("", caret: 0);
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Commits_With_Enter_RichEditBox()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = new RichEditBox { Width = 300 };
		await UITestHelper.Load(SUT);
		await FocusHiddenInput(SUT);
		var keys = TrackKeys(SUT);
		// The document's final paragraph mark, if it reports one.
		SUT.Document.GetText(TextGetOptions.None, out var emptyText);

		await ComposeNihon();
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: false);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		SUT.Document.GetText(TextGetOptions.None, out var text);
		Assert.AreEqual("日本" + emptyText, text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Cancels_With_Escape()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		DispatchImeKey("keydown", "Process", "Escape", keyCode: 229, isComposing: true);
		DispatchComposition("compositionupdate", "");
		SetHiddenInputValue("", caret: 0);
		DispatchCompositionInput("");
		DispatchComposition("compositionend", "");
		DispatchImeKey("keyup", "Escape", "Escape", keyCode: 27, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("", SUT.Text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	// Keys that move in the candidate list or edit the composition, the composition going on: their release comes
	// while composing. A Backspace that deletes the last composed character ends the composition before its release.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	[DataRow("ArrowDown", "ArrowDown", 40, false)]
	[DataRow(" ", "Space", 32, false)]
	[DataRow("Tab", "Tab", 9, false)]
	[DataRow("Backspace", "Backspace", 8, false)]
	[DataRow("Backspace", "Backspace", 8, true)]
	public async Task When_IME_Takes_Key_While_Composing(string key, string code, int keyCode, bool endsComposition)
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		DispatchComposition("compositionstart", "");
		await ComposePreedit("n");
		DispatchImeKey("keydown", "Process", code, keyCode: 229, isComposing: true);
		if (endsComposition)
		{
			await ComposePreedit("");
			DispatchComposition("compositionend", "");
			DispatchImeKey("keyup", key, code, keyCode, isComposing: false);
		}
		else
		{
			await ComposePreedit("に");
			DispatchImeKey("keyup", key, code, keyCode, isComposing: true);
			DispatchComposition("compositionend", "に");
		}
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(endsComposition ? "" : "に", SUT.Text);
		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	// A handler of the commit can move focus off the input before the key is released.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_IME_Key_Released_Off_The_Input()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: false);
		DispatchKeyUpOnDocument("Enter", code: "Enter", keyCode: 13);
		await WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new string[0], keys, string.Join(", ", keys));
	}

	// An Enter pressed after the commit is the TextBox's, also when the release of the committing key was lost, and when
	// the input keeps the next press from the page (the IME's key outside a composition, after the commit's release or,
	// when that was lost, after another key).
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	[DataRow(false, "Enter")]
	[DataRow(true, "Enter")]
	[DataRow(false, "Process")]
	[DataRow(true, "Process")]
	public async Task When_Enter_Pressed_After_IME_Commit(bool commitReleaseLost, string nextKeyOnPress)
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		await ComposeNihon();
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: false);
		if (!commitReleaseLost)
		{
			DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		}
		await WindowHelper.WaitForIdle();

		if (nextKeyOnPress == "Process")
		{
			if (commitReleaseLost)
			{
				DispatchKeyDown("Shift", code: "ShiftLeft", keyCode: 16);
				DispatchKeyUp("Shift", code: "ShiftLeft", keyCode: 16);
				await WindowHelper.WaitForIdle();
			}
			keys.Clear();
			DispatchKeyDown("Process", code: "Enter", keyCode: 229);
		}
		else
		{
			DispatchKeyDown("Enter", code: "Enter", keyCode: 13);
		}
		DispatchKeyUp("Enter", code: "Enter", keyCode: 13);
		await WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "down:Enter", "up:Enter" }, keys, string.Join(", ", keys));
	}

	// Korean: Enter after a syllable commits it as the IME's key while composing, then the browser sends the key again
	// as Enter (keyCode 13), which is an Enter for the TextBox. Gecko does so since Firefox 66 on macOS, with the commit's
	// input event after compositionend (https://bugzilla.mozilla.org/show_bug.cgi?id=1529467).
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	[DataRow("Chromium")]
	[DataRow("Gecko")]
	public async Task When_IME_Commits_Korean_Syllable_With_Enter(string engine)
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		DispatchComposition("compositionstart", "");
		await ComposePreedit("한");
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		DispatchComposition("compositionend", "한");
		if (engine == "Gecko")
		{
			DispatchCompositionInput("한", isComposing: false);
		}
		DispatchImeKey("keydown", "Enter", "Enter", keyCode: 13, isComposing: false);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("한", SUT.Text);
		CollectionAssert.AreEqual(new[] { "down:Enter", "up:Enter" }, keys, string.Join(", ", keys));
	}

	// The IME's key (keyCode 229) with no composition, or with another keydown since the last compositionend, is left to
	// the TextBox's other handling: a press of Enter, as without this rule. The keydown in between is a copy, which the
	// input keeps from the page, or a key pressed with the page focused. Nor is a composition another control had
	// before focus moved this one's, also when the replaced input ends it afterwards.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	[DataRow("Process", "")]
	[DataRow("Enter", "")]
	[DataRow("Process", "input")]
	[DataRow("Enter", "input")]
	[DataRow("Process", "page")]
	[DataRow("Process", "focus")]
	[DataRow("Process", "replaced")]
	public async Task When_IME_Key_Pressed_Without_Composition(string keyOnPress, string keyDownAfterComposition)
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		if (keyDownAfterComposition == "focus")
		{
			// A composition committed without a key (with the mouse), then focus moves to another TextBox.
			var first = new TextBox();
			var other = new TextBox();
			await UITestHelper.Load(new StackPanel { Children = { first, other } });
			await FocusHiddenInput(first);
			await ComposeNihon();
			await CommitNihon(inputAfterEnd: false);
			await WindowHelper.WaitForIdle();
			await FocusHiddenInput(other);
			keys = TrackKeys(other);
			keyDownAfterComposition = "";
		}
		else if (keyDownAfterComposition == "replaced")
		{
			// Focus moves mid-composition to a PasswordBox, which needs another kind of input: the input is replaced,
			// and the old one's compositionend comes after.
			var first = new TextBox();
			var other = new PasswordBox();
			await UITestHelper.Load(new StackPanel { Children = { first, other } });
			await FocusHiddenInput(first);
			await ComposeNihon();
			InvokeBrowserJs($"(function(){{ globalThis.__unoReplacedInput = {HiddenInput}; return ''; }})()");
			await FocusHiddenInput(other);
			Assert.AreEqual("false", InvokeBrowserJs($"(function(){{ return String(globalThis.__unoReplacedInput === {HiddenInput}); }})()"));
			InvokeBrowserJs("(function(){ const input = globalThis.__unoReplacedInput; delete globalThis.__unoReplacedInput; input.dispatchEvent(new CompositionEvent('compositionend', { data: 'nihon', bubbles: true })); return ''; })()");
			await WindowHelper.WaitForIdle();
			keys = TrackKeys(other);
			keyDownAfterComposition = "";
		}

		if (keyDownAfterComposition != "")
		{
			await ComposeNihon();
			DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
			await CommitNihon(inputAfterEnd: false);
			DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
			if (keyDownAfterComposition == "input")
			{
				InvokeBrowserJs($"(function(){{ {HiddenInput}.dispatchEvent(new KeyboardEvent('keydown', {{ key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true, bubbles: true, cancelable: true }})); return ''; }})()");
			}
			else
			{
				DispatchKeyDownOnDocument("Shift", code: "ShiftLeft", keyCode: 16);
				DispatchKeyUpOnDocument("Shift", code: "ShiftLeft", keyCode: 16);
			}
			await WindowHelper.WaitForIdle();
			keys.Clear();
		}

		DispatchImeKey("keydown", keyOnPress, "Enter", keyCode: 229, isComposing: false);
		DispatchImeKey("keyup", "Enter", "Enter", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "down:Enter", "up:Enter" }, keys, string.Join(", ", keys));
	}

	// The commit's release is lost and focus moves to a button: an Enter pressed there, which reaches the page and not the
	// input, is the button's, release included.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_Enter_Pressed_Off_The_Input_After_Lost_IME_Release()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var textBox = new TextBox();
		var button = new Button { Content = "Next" };
		var panel = new StackPanel { Children = { textBox, button } };
		await UITestHelper.Load(panel);
		await FocusHiddenInput(textBox);

		await ComposeNihon();
		DispatchImeKey("keydown", "Process", "Enter", keyCode: 229, isComposing: true);
		await CommitNihon(inputAfterEnd: false);
		await WindowHelper.WaitForIdle();

		button.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();
		var keys = TrackKeys(button);

		DispatchKeyDownOnDocument("Enter", code: "Enter", keyCode: 13);
		DispatchKeyUpOnDocument("Enter", code: "Enter", keyCode: 13);
		await WindowHelper.WaitForIdle();

		CollectionAssert.AreEqual(new[] { "down:Enter", "up:Enter" }, keys, string.Join(", ", keys));
	}

	// A soft keyboard's Enter has no code: it is still an Enter when it ends a composition.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24506")]
	public async Task When_Soft_Keyboard_Enter_Ends_Composition()
	{
		using var _ = UITestHelper.ResetWindowContent();

		var SUT = await LoadFocusedTextBox("");
		var keys = TrackKeys(SUT);

		DispatchComposition("compositionstart", "");
		await ComposePreedit("hello");
		DispatchImeKey("keydown", "Unidentified", "", keyCode: 229, isComposing: true);
		DispatchComposition("compositionend", "hello");
		DispatchImeKey("keyup", "Enter", "", keyCode: 13, isComposing: false);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("hello", SUT.Text);
		CollectionAssert.AreEqual(new[] { "down:Enter", "up:Enter" }, keys, string.Join(", ", keys));
	}

	// "nihon" composed in the input, as an IME applies it.
	private static async Task ComposeNihon()
	{
		DispatchComposition("compositionstart", "");
		await ComposePreedit("nihon");
	}

	// The IME commits "日本": the candidate applied as the last update, then compositionend. Gecko sends the input
	// event of that update after compositionend.
	private static async Task CommitNihon(bool inputAfterEnd)
	{
		DispatchComposition("compositionupdate", "日本");
		SetHiddenInputValue("日本", caret: 2);
		if (!inputAfterEnd)
		{
			DispatchCompositionInput("日本");
		}
		DispatchComposition("compositionend", "日本");
		if (inputAfterEnd)
		{
			DispatchCompositionInput("日本", isComposing: false);
		}
		await SettleInput();
	}

	private static async Task ComposePreedit(string preedit)
	{
		DispatchComposition("compositionupdate", preedit);
		SetHiddenInputValue(preedit, caret: preedit.Length);
		DispatchCompositionInput(preedit);
		await SettleInput();
	}

	// Lets .NET take in the input's text before the next event, as between a person's keystrokes. With threads, the
	// text reaches .NET later, and a burst of events with no pause can lose it.
	private static Task SettleInput() => WindowHelper.WaitForIdle();

	private static void DispatchCompositionInput(string data, bool isComposing = true)
		=> InvokeBrowserJs($"(function(){{ {HiddenInput}.dispatchEvent(new InputEvent('input', {{ inputType: 'insertCompositionText', data: {JsString(data)}, isComposing: {(isComposing ? "true" : "false")}, bubbles: true }})); return ''; }})()");

	private static void DispatchImeKey(string type, string key, string code, int keyCode, bool isComposing)
		=> InvokeBrowserJs($"(function(){{ {HiddenInput}.dispatchEvent(new KeyboardEvent('{type}', {{ key: {JsString(key)}, code: {JsString(code)}, keyCode: {keyCode}, isComposing: {(isComposing ? "true" : "false")}, bubbles: true, cancelable: true }})); return ''; }})()");

	// Records every key event the element sees, handled ones included, as "down:Key" and "up:Key".
	private static List<string> TrackKeys(UIElement element)
	{
		var keys = new List<string>();
		element.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => keys.Add("down:" + e.Key)), handledEventsToo: true);
		element.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((_, e) => keys.Add("up:" + e.Key)), handledEventsToo: true);
		return keys;
	}
}
#endif
