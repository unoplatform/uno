#if HAS_UNO
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Input;

[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_BrowserKeyboardInputSource
{
	// Verifies the full Web Skia keyboard ingress: OnNativeKeyboardEvent
	// (the [JSExport] entry-point JS calls into) raises KeyDown with the
	// VirtualKey produced by BrowserVirtualKeyHelper.FromCode. Regression
	// guard for OEM-row keys mapping to VirtualKey.None.
	[TestMethod]
	[DataRow("Equal", 0xBB)]
	[DataRow("Minus", 0xBD)]
	[DataRow("Comma", 0xBC)]
	[DataRow("Period", 0xBE)]
	[DataRow("Semicolon", 0xBA)]
	[DataRow("Quote", 0xDE)]
	[DataRow("BracketLeft", 0xDB)]
	[DataRow("BracketRight", 0xDD)]
	[DataRow("Backslash", 0xDC)]
	[DataRow("Backquote", 0xC0)]
	[DataRow("Slash", 0xBF)]
	[DataRow("KeyA", (int)VirtualKey.A)]
	[DataRow("Digit0", (int)VirtualKey.Number0)]
	[RunsOnUIThread]
	public void When_OnNativeKeyboardEvent_KeyDown_Has_Expected_VirtualKey(string code, int expectedVirtualKey)
	{
		var sourceType = Type.GetType("Uno.UI.Runtime.BrowserKeyboardInputSource, Uno.UI.Runtime.WebAssembly.Browser", throwOnError: false);
		Assert.IsNotNull(sourceType, "BrowserKeyboardInputSource type was not found in Uno.UI.Runtime.WebAssembly.Browser.");

		// GetUninitializedObject skips the ctor (which would re-attach JS DOM
		// listeners and pollute later tests). The auto-implemented KeyDown
		// event delegate field is still nullable-default, which is what we want.
		var instance = RuntimeHelpers.GetUninitializedObject(sourceType);

		KeyEventArgs? captured = null;
		var keyDownEvent = sourceType.GetEvent("KeyDown", BindingFlags.Public | BindingFlags.Instance);
		Assert.IsNotNull(keyDownEvent, "KeyDown event not found.");
		var handler = new TypedEventHandler<object, KeyEventArgs>((_, args) => captured = args);
		keyDownEvent.AddEventHandler(instance, handler);

		var onNative = sourceType.GetMethod("OnNativeKeyboardEvent", BindingFlags.NonPublic | BindingFlags.Static);
		Assert.IsNotNull(onNative, "OnNativeKeyboardEvent JSExport method not found.");

		// Signature: (object inputSource, bool down, bool ctrl, bool shift, bool alt, bool meta, string code, string key, bool repeat, bool inNativeElement)
		onNative.Invoke(null, new object[] { instance, true, false, false, false, false, code, string.Empty, false, false });

		Assert.IsNotNull(captured, "KeyDown event was not raised.");
		Assert.AreEqual(expectedVirtualKey, (int)captured!.VirtualKey,
			$"event.code='{code}' should map to VirtualKey 0x{expectedVirtualKey:X2}, got 0x{(int)captured.VirtualKey:X2}.");
	}

	// Soft keyboards send some keys without a physical code (Samsung Keyboard's arrows and Enter, say): the key names them.
	// A character key isn't the numpad key that types the same character.
	[TestMethod]
	[DataRow("Backspace", (int)VirtualKey.Back)]
	[DataRow("Delete", (int)VirtualKey.Delete)]
	[DataRow("ArrowLeft", (int)VirtualKey.Left)]
	[DataRow("Enter", (int)VirtualKey.Enter)]
	[DataRow("-", (int)VirtualKey.None)]
	[DataRow(".", (int)VirtualKey.None)]
	[RunsOnUIThread]
	public void When_OnNativeKeyboardEvent_Has_No_Code_Maps_The_Key(string key, int expectedVirtualKey)
	{
		var sourceType = Type.GetType("Uno.UI.Runtime.BrowserKeyboardInputSource, Uno.UI.Runtime.WebAssembly.Browser", throwOnError: false);
		Assert.IsNotNull(sourceType);

		var instance = RuntimeHelpers.GetUninitializedObject(sourceType);

		KeyEventArgs? captured = null;
		var keyDownEvent = sourceType.GetEvent("KeyDown", BindingFlags.Public | BindingFlags.Instance);
		var handler = new TypedEventHandler<object, KeyEventArgs>((_, args) => captured = args);
		keyDownEvent!.AddEventHandler(instance, handler);

		var onNative = sourceType.GetMethod("OnNativeKeyboardEvent", BindingFlags.NonPublic | BindingFlags.Static);
		onNative!.Invoke(null, new object[] { instance, true, false, false, false, false, string.Empty, key, false, false });

		Assert.IsNotNull(captured);
		Assert.AreEqual(expectedVirtualKey, (int)captured!.VirtualKey,
			$"key '{key}' without a code should map to VirtualKey 0x{expectedVirtualKey:X2}, got 0x{(int)captured.VirtualKey:X2}.");
	}

	[TestMethod]
	[RunsOnUIThread]
	public void When_OnNativeKeyboardEvent_ShiftEqual_Modifiers_Flow_Through()
	{
		var sourceType = Type.GetType("Uno.UI.Runtime.BrowserKeyboardInputSource, Uno.UI.Runtime.WebAssembly.Browser", throwOnError: false);
		Assert.IsNotNull(sourceType);

		var instance = RuntimeHelpers.GetUninitializedObject(sourceType);

		KeyEventArgs? captured = null;
		var keyDownEvent = sourceType.GetEvent("KeyDown", BindingFlags.Public | BindingFlags.Instance);
		var handler = new TypedEventHandler<object, KeyEventArgs>((_, args) => captured = args);
		keyDownEvent!.AddEventHandler(instance, handler);

		var onNative = sourceType.GetMethod("OnNativeKeyboardEvent", BindingFlags.NonPublic | BindingFlags.Static);
		// Shift+Equal — code is shift-independent (still "Equal"), modifier should propagate.
		onNative!.Invoke(null, new object[] { instance, true, false, true, false, false, "Equal", "+", false, false });

		Assert.IsNotNull(captured);
		Assert.AreEqual(0xBB, (int)captured!.VirtualKey);
		Assert.IsTrue((captured.KeyboardModifiers & VirtualKeyModifiers.Shift) == VirtualKeyModifiers.Shift,
			"Shift modifier should be set on KeyEventArgs.");
	}

	// Browsers clear Ctrl and Alt when AltGr types a character, so with both set the character must not be typed.
	[TestMethod]
	[DataRow(true, true, "abc", DisplayName = "Ctrl+Alt")]
	[DataRow(false, false, "zabc", DisplayName = "No modifiers")]
	[RunsOnUIThread]
	public async Task When_Key_Has_Ctrl_And_Alt_Then_Its_Character_Is_Not_Typed(bool ctrl, bool alt, string expectedText)
	{
		var textBox = new TextBox { Text = "abc", Width = 150 };
		await UITestHelper.Load(textBox);

		textBox.Focus(FocusState.Programmatic);
		textBox.Select(0, 0);
		await TestServices.WindowHelper.WaitForIdle();

		var init = $"{{ code: 'KeyZ', key: 'z', ctrlKey: {(ctrl ? "true" : "false")}, altKey: {(alt ? "true" : "false")}, bubbles: true, cancelable: true }}";
		WasmSemanticDomHelper.InvokeBrowserJs($"(function(){{ for (const type of ['keydown', 'keyup']) {{ (document.activeElement || document.body).dispatchEvent(new KeyboardEvent(type, {init})); }} return 'ok'; }})()");
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(expectedText, textBox.Text);
	}

	// Goes through the DOM listener, so the TypeScript part that forwards KeyboardEvent.repeat is covered too.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25270")]
	[RunsOnUIThread]
	public async Task When_Key_Auto_Repeats_Then_KeyStatus_Reports_WasKeyDown()
	{
		var button = new Button { Content = "Target" };
		await UITestHelper.Load(button);

		button.Focus(FocusState.Programmatic);
		await TestServices.WindowHelper.WaitForIdle();

		var downs = new List<CorePhysicalKeyStatus>();
		var ups = new List<CorePhysicalKeyStatus>();
		button.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => downs.Add(e.KeyStatus)), handledEventsToo: true);
		button.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((_, e) => ups.Add(e.KeyStatus)), handledEventsToo: true);

		static void Dispatch(string type, bool repeat)
			=> WasmSemanticDomHelper.InvokeBrowserJs(
				$"(function(){{document.dispatchEvent(new KeyboardEvent('{type}', {{ key: 's', code: 'KeyS', repeat: {(repeat ? "true" : "false")}, bubbles: true, cancelable: true }})); return 'ok';}})()");

		Dispatch("keydown", repeat: false);
		Dispatch("keydown", repeat: true);
		Dispatch("keydown", repeat: true);
		Dispatch("keyup", repeat: false);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(3, downs.Count);
		Assert.IsFalse(downs[0].WasKeyDown, "the first key down is a fresh press");
		Assert.IsTrue(downs[1].WasKeyDown, "an auto-repeat key down must report WasKeyDown");
		Assert.IsTrue(downs[2].WasKeyDown, "an auto-repeat key down must report WasKeyDown");
		CollectionAssert.AreEqual(new uint[] { 1, 1, 1 }, downs.ConvertAll(s => s.RepeatCount));
		Assert.AreEqual(1, ups.Count);
		Assert.AreEqual(1u, ups[0].RepeatCount);
		Assert.IsTrue(ups[0].WasKeyDown, "a key up must report WasKeyDown, like WM_KEYUP");
	}
}
#endif
