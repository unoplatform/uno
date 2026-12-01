#nullable enable
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	// Each key is pressed with the caret at the end of "abc" (or at its start) through the macOS host's real path: an
	// NSEvent AppKit builds from the keyboard layout, sent through NSApp, interpreted by the input context (the key
	// bindings alone for a PasswordBox, which has no input method session), then the managed key processing. Letters
	// and Return reach the TextBox through KeyDown here: a synthesized key press doesn't go through the input method.
	// Cmd+X and Cmd+V are left out, as they would change the pasteboard.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23644")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	[DataRow("TextBox", "a", (ushort)0, 0UL, false, "abca", false)]
	[DataRow("TextBox", "Backspace", (ushort)51, 0UL, false, "ab", false)]
	[DataRow("TextBox", "Backspace at the start", (ushort)51, 0UL, true, "abc", false)]
	[DataRow("TextBox", "Forward Delete", (ushort)117, MacKeys.Fn, true, "bc", false)]
	[DataRow("TextBox", "Left", (ushort)123, MacKeys.Arrow, false, "abc", false)]
	[DataRow("TextBox", "Left at the start", (ushort)123, MacKeys.Arrow, true, "abc", false)]
	[DataRow("TextBox", "Right", (ushort)124, MacKeys.Arrow, false, "abc", false)]
	[DataRow("TextBox", "Up", (ushort)126, MacKeys.Arrow, false, "abc", false)]
	[DataRow("TextBox", "Down", (ushort)125, MacKeys.Arrow, false, "abc", false)]
	[DataRow("TextBox", "Shift+Left", (ushort)123, MacKeys.Arrow | MacKeys.Shift, false, "abc", false)]
	[DataRow("TextBox", "Option+Left", (ushort)123, MacKeys.Arrow | MacKeys.Option, false, "abc", false)]
	[DataRow("TextBox", "Cmd+Left", (ushort)123, MacKeys.Arrow | MacKeys.Command, false, "abc", false)]
	[DataRow("TextBox", "Home", (ushort)115, MacKeys.Fn, false, "abc", false)]
	[DataRow("TextBox", "End", (ushort)119, MacKeys.Fn, true, "abc", false)]
	[DataRow("TextBox", "Page Up", (ushort)116, MacKeys.Fn, false, "abc", false)]
	[DataRow("TextBox", "Cmd+A", (ushort)0, MacKeys.Command, false, "abc", false)]
	[DataRow("TextBox", "Cmd+C", (ushort)8, MacKeys.Command, false, "abc", false)]
	[DataRow("TextBox", "Cmd+Z", (ushort)6, MacKeys.Command, false, "abc", false)]
	[DataRow("TextBox", "Shift+Cmd+Z", (ushort)6, MacKeys.Command | MacKeys.Shift, false, "abc", false)]
	[DataRow("TextBox", "Cmd+B", (ushort)11, MacKeys.Command, false, "abc", false)]
	[DataRow("TextBox", "Ctrl+A", (ushort)0, MacKeys.Control, false, "abc", false)]
	[DataRow("TextBox", "Escape", (ushort)53, 0UL, false, "abc", false)]
	[DataRow("TextBox", "Tab", (ushort)48, 0UL, false, "abc", false)]
	[DataRow("TextBox", "Return", (ushort)36, 0UL, false, "abc\r", false)]
	[DataRow("TextBox", "Keypad Enter", (ushort)76, MacKeys.NumPad, false, "abc\r", false)]
	[DataRow("TextBox", "Shift+F10", (ushort)109, MacKeys.Fn | MacKeys.Shift, false, "abc", false)]
	[DataRow("TextBox", "F1", (ushort)122, MacKeys.Fn, false, "abc", true)]
	[DataRow("TextBox", "F2", (ushort)120, MacKeys.Fn, false, "abc", true)]
	[DataRow("TextBox", "F5", (ushort)96, MacKeys.Fn, false, "abc", false)]
	[DataRow("TextBox", "F12", (ushort)111, MacKeys.Fn, false, "abc", true)]
	[DataRow("TextBox", "Menu key", (ushort)110, 0UL, false, "abc", false)]
	[DataRow("TextBox", "F17", (ushort)64, MacKeys.Fn, false, "abc", true)]
	[DataRow("TextBox", "JIS Yen", (ushort)93, 0UL, false, "abc", false)]
	[DataRow("PasswordBox", "a", (ushort)0, 0UL, false, "abca", false)]
	[DataRow("PasswordBox", "Backspace", (ushort)51, 0UL, false, "ab", false)]
	[DataRow("PasswordBox", "Backspace at the start", (ushort)51, 0UL, true, "abc", false)]
	[DataRow("PasswordBox", "Forward Delete", (ushort)117, MacKeys.Fn, true, "bc", false)]
	[DataRow("PasswordBox", "Left", (ushort)123, MacKeys.Arrow, false, "abc", false)]
	[DataRow("PasswordBox", "Left at the start", (ushort)123, MacKeys.Arrow, true, "abc", false)]
	[DataRow("PasswordBox", "Right", (ushort)124, MacKeys.Arrow, false, "abc", false)]
	[DataRow("PasswordBox", "Up", (ushort)126, MacKeys.Arrow, false, "abc", false)]
	[DataRow("PasswordBox", "Down", (ushort)125, MacKeys.Arrow, false, "abc", false)]
	[DataRow("PasswordBox", "Cmd+A", (ushort)0, MacKeys.Command, false, "abc", false)]
	[DataRow("PasswordBox", "Cmd+C", (ushort)8, MacKeys.Command, false, "abc", false)]
	[DataRow("PasswordBox", "Cmd+Z", (ushort)6, MacKeys.Command, false, "abc", false)]
	[DataRow("PasswordBox", "Escape", (ushort)53, 0UL, false, "abc", false)]
	[DataRow("PasswordBox", "Return", (ushort)36, 0UL, false, "abc", false)]
	[DataRow("PasswordBox", "Shift+F10", (ushort)109, MacKeys.Fn | MacKeys.Shift, false, "abc", false)]
	[DataRow("PasswordBox", "F1", (ushort)122, MacKeys.Fn, false, "abc", true)]
	[DataRow("PasswordBox", "Menu key", (ushort)110, 0UL, false, "abc", false)]
	[DataRow("PasswordBox", "F17", (ushort)64, MacKeys.Fn, false, "abc", true)]
	[DataRow("PasswordBox", "JIS Yen", (ushort)93, 0UL, false, "abc", false)]
	public async Task When_MacOS_Key_Pressed_In_Text_Input(string control, string key, ushort keyCode, ulong flags, bool atStart, string expectedText, bool expectErrorSound)
	{
		var textBox = new TextBox { Width = 300, AcceptsReturn = true, Text = "abc" };
		var passwordBox = new PasswordBox { Width = 300, Password = "abc" };
		Control input = control == "PasswordBox" ? passwordBox : textBox;
		string GetText() => control == "PasswordBox" ? passwordBox.Password : textBox.Text;

		await UITestHelper.Load(input);
		input.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		try
		{
			using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
			keyboard.Press(atStart ? MacKeys.HomeKey : MacKeys.EndKey, MacKeys.Fn);
			await WindowHelper.WaitForIdle();
			keyboard.Reset();

			keyboard.Press(keyCode, flags);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(MacKeys.Escape(expectedText), MacKeys.Escape(GetText()), key);
			Assert.AreEqual(expectErrorSound, keyboard.ErrorSounds > 0, $"{key}: error sound ({keyboard.ErrorSoundSources})");
		}
		finally
		{
			// Shift+F10 opens the context menu.
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	public async Task When_MacOS_Function_Key_Handled_In_KeyDown()
	{
		var textBox = new TextBox { Width = 300, Text = "abc" };
		var keyDowns = 0;
		textBox.KeyDown += (_, e) =>
		{
			if (e.Key == global::Windows.System.VirtualKey.F1)
			{
				keyDowns++;
				e.Handled = true;
			}
		};
		await UITestHelper.Load(textBox);
		textBox.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(122, MacKeys.Fn);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(1, keyDowns);
		Assert.AreEqual("abc", textBox.Text);
		Assert.AreEqual(0, keyboard.ErrorSounds);
	}

	// The characters Windows sends WM_CHAR for (WinUI raises CharacterReceived for each of them), and none for the
	// keys it doesn't, for which macOS still gives a control code.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26944")]
	[DataRow("Backspace", (ushort)51, 0UL, "\b")]
	[DataRow("Tab", (ushort)48, 0UL, "\t")]
	[DataRow("Escape", (ushort)53, 0UL, "\u001B")]
	[DataRow("Return", (ushort)36, 0UL, "\r")]
	[DataRow("Keypad Enter", (ushort)76, MacKeys.NumPad, "\r")]
	[DataRow("Forward Delete", (ushort)117, MacKeys.Fn, "")]
	[DataRow("Left", (ushort)123, MacKeys.Arrow, "")]
	[DataRow("Page Up", (ushort)116, MacKeys.Fn, "")]
	[DataRow("F1", (ushort)122, MacKeys.Fn, "")]
	[DataRow("Menu key", (ushort)110, 0UL, "")]
	[DataRow("F17", (ushort)64, MacKeys.Fn, "")]
	[DataRow("JIS Yen", (ushort)93, 0UL, "")]
	public async Task When_MacOS_Key_Raises_CharacterReceived(string key, ushort keyCode, ulong flags, string expected)
	{
		var first = new TextBox { Width = 300, Text = "abc" };
		var panel = new StackPanel { Children = { first, new TextBox { Width = 300 } } };
		var received = "";
		panel.AddHandler(UIElement.CharacterReceivedEvent, new TypedEventHandler<UIElement, CharacterReceivedRoutedEventArgs>((_, e) => received += e.Character), handledEventsToo: true);
		await UITestHelper.Load(panel);
		first.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(keyCode, flags);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(MacKeys.Escape(expected), MacKeys.Escape(received), key);
	}

	// With Control held, a real key press carries the key's control code, which Windows sends in WM_CHAR too (0x03 for
	// Ctrl+C): CharacterReceived carries it, and the TextBox types nothing. Ctrl+P's 0x10 is also what macOS gives the
	// function keys, which send none.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	[DataRow("Ctrl+A", (ushort)0, '\u0001')]
	[DataRow("Ctrl+C", (ushort)8, '\u0003')]
	[DataRow("Ctrl+P", (ushort)35, '\u0010')]
	public async Task When_MacOS_Control_Key_Raises_CharacterReceived_With_Its_Control_Code(string key, ushort keyCode, char controlCode)
	{
		var first = new TextBox { Width = 300, Text = "abc" };
		var panel = new StackPanel { Children = { first, new TextBox { Width = 300 } } };
		var received = "";
		panel.AddHandler(UIElement.CharacterReceivedEvent, new TypedEventHandler<UIElement, CharacterReceivedRoutedEventArgs>((_, e) => received += e.Character), handledEventsToo: true);
		await UITestHelper.Load(panel);
		first.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(keyCode, MacKeys.Control, controlCode);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(MacKeys.Escape(controlCode.ToString()), MacKeys.Escape(received), key);
		Assert.AreEqual("abc", first.Text, key);
	}

	// A sign-in form: Return in the PasswordBox moves focus on, without marking the key handled.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23644")]
	public async Task When_MacOS_Return_Moves_Focus_From_PasswordBox()
	{
		var passwordBox = new PasswordBox { Width = 300, Password = "abc" };
		var signIn = new Button { Content = "Sign in" };
		passwordBox.KeyDown += (_, e) =>
		{
			if (e.Key == global::Windows.System.VirtualKey.Enter)
			{
				signIn.Focus(FocusState.Keyboard);
			}
		};
		await UITestHelper.Load(new StackPanel { Children = { passwordBox, signIn } });
		passwordBox.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(36, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(signIn, FocusManager.GetFocusedElement(passwordBox.XamlRoot!));
		Assert.AreEqual(0, keyboard.ErrorSounds, keyboard.ErrorSoundSources);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	public async Task When_MacOS_Tab_In_RichEditBox()
	{
		var richEditBox = new RichEditBox { Width = 300 };
		richEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "abc");
		await UITestHelper.Load(richEditBox);
		richEditBox.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(MacKeys.EndKey, MacKeys.Fn);
		await WindowHelper.WaitForIdle();
		keyboard.Reset();
		keyboard.Press(48, 0);
		await WindowHelper.WaitForIdle();

		richEditBox.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var text);
		Assert.AreEqual("abc\\u0009", MacKeys.Escape(text.TrimEnd('\r')));
		Assert.AreEqual(0, keyboard.ErrorSounds, keyboard.ErrorSoundSources);
	}

	// A help key: an F1 accelerator handles the key, so a focused TextBox stays silent.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	public async Task When_MacOS_Function_Key_Is_KeyboardAccelerator()
	{
		var textBox = new TextBox { Width = 300, Text = "abc" };
		var panel = new StackPanel { Children = { textBox } };
		var invoked = 0;
		var accelerator = new KeyboardAccelerator { Key = global::Windows.System.VirtualKey.F1 };
		accelerator.Invoked += (_, e) =>
		{
			invoked++;
			e.Handled = true;
		};
		panel.KeyboardAccelerators.Add(accelerator);
		await UITestHelper.Load(panel);
		textBox.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
		keyboard.Press(122, MacKeys.Fn);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(1, invoked);
		Assert.AreEqual("abc", textBox.Text);
		Assert.AreEqual(0, keyboard.ErrorSounds, keyboard.ErrorSoundSources);
	}

	// A PC keyboard's menu key requests the context menu, as on Windows, and the menu it opens keeps the key silent.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaMacOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23646")]
	public async Task When_MacOS_Menu_Key_Requests_Context_Menu()
	{
		var textBox = new TextBox { Width = 300, Text = "abc" };
		var requests = 0;
		// The TextBox handles the request (it opens its menu) before ordinary handlers would see it.
		textBox.AddHandler(UIElement.ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, _) => requests++), handledEventsToo: true);
		await UITestHelper.Load(textBox);
		textBox.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		try
		{
			using var keyboard = new MacKeys(WindowHelper.CurrentTestWindow);
			keyboard.Press(110, 0);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, requests);
			Assert.AreEqual("abc", textBox.Text);
			Assert.AreEqual(0, keyboard.ErrorSounds, keyboard.ErrorSoundSources);
		}
		finally
		{
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
		}
	}

	/// <summary>
	/// Presses keys on the macOS host from inside the process, as AppKit delivers them, and counts the key presses
	/// AppKit answers with the error sound. AppKit plays it from three places: -[NSWindow noResponderFor:] for a
	/// keyDown: no responder handled, and NSResponder's own doCommandBySelector: and insertText: for a command or text a
	/// view passed on (they call NSBeep themselves when no responder takes it; none does here).
	/// A key whose key down AppKit doesn't hand to the window at all makes the test inconclusive, with the app and window
	/// state that decides delivery: the host never saw it. AppKit keeps the JIS Eisu and Kana keys itself, in
	/// -[NSApplication sendEvent:], so they aren't rows.
	/// </summary>
	private sealed unsafe class MacKeys : IDisposable
	{
		private const string LibObjC = "/usr/lib/libobjc.A.dylib";
		private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
		private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

		public const ulong Shift = 0x20000;
		public const ulong Control = 0x40000;
		public const ulong Option = 0x80000;
		public const ulong Command = 0x100000;
		public const ulong NumPad = 0x200000;
		public const ulong Fn = 0x800000;
		public const ulong Arrow = NumPad | Fn;

		public const ushort HomeKey = 115;
		public const ushort EndKey = 119;

		private static int _keyDownSounds;
		private static int _commandSounds;
		private static delegate* unmanaged<nint, nint, nint, void> _noResponderFor;
		private static delegate* unmanaged<nint, nint, nint, void> _doCommandBySelector;
		private static delegate* unmanaged<nint, nint, nint, void> _insertText;
		private static delegate* unmanaged<nint, nint, nint, void> _sendEvent;
		private static ushort _pressedKeyCode;
		private static int _keyDownsDelivered;

		private readonly nint _app = objc_msgSend(objc_getClass("NSApplication"), Sel("sharedApplication"));
		private readonly nint _applicationClass = objc_getClass("NSApplication");
		private readonly nint _windowClass = objc_getClass("NSWindow");
		private readonly nint _responderClass = objc_getClass("NSResponder");
		private readonly nint _isActive;
		private readonly nint _handle;
		private readonly nint _hostWindowClass;

		public MacKeys(Window window)
		{
			var native = window.NativeWindow!;
			var handle = (nint)native.GetType().GetProperty("Handle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!;

			// The host routes keys to the content only while the app is active, which an app started without a
			// console session (over SSH, on a locked screen) never becomes.
			_isActive = method_getImplementation(class_getInstanceMethod(_applicationClass, Sel("isActive")));
			method_setImplementation(class_getInstanceMethod(_applicationClass, Sel("isActive")), (nint)(delegate* unmanaged<nint, nint, byte>)&IsActive);
			objc_msgSend(handle, Sel("makeKeyWindow"));
			_handle = handle;

			_keyDownSounds = 0;
			_commandSounds = 0;
			var noResponderFor = class_getInstanceMethod(_windowClass, Sel("noResponderFor:"));
			_noResponderFor = (delegate* unmanaged<nint, nint, nint, void>)method_getImplementation(noResponderFor);
			method_setImplementation(noResponderFor, (nint)(delegate* unmanaged<nint, nint, nint, void>)&NoResponderFor);
			var doCommandBySelector = class_getInstanceMethod(_responderClass, Sel("doCommandBySelector:"));
			_doCommandBySelector = (delegate* unmanaged<nint, nint, nint, void>)method_getImplementation(doCommandBySelector);
			method_setImplementation(doCommandBySelector, (nint)(delegate* unmanaged<nint, nint, nint, void>)&DoCommandBySelector);
			var insertText = class_getInstanceMethod(_responderClass, Sel("insertText:"));
			_insertText = (delegate* unmanaged<nint, nint, nint, void>)method_getImplementation(insertText);
			method_setImplementation(insertText, (nint)(delegate* unmanaged<nint, nint, nint, void>)&InsertText);

			// The host window's own sendEvent: is where the host first sees a key: count the key downs that reach it.
			_hostWindowClass = object_getClass(handle);
			var sendEvent = class_getInstanceMethod(_hostWindowClass, Sel("sendEvent:"));
			_sendEvent = (delegate* unmanaged<nint, nint, nint, void>)method_getImplementation(sendEvent);
			method_setImplementation(sendEvent, (nint)(delegate* unmanaged<nint, nint, nint, void>)&SendEvent);
		}

		public void Reset() => (_keyDownSounds, _commandSounds) = (0, 0);

		public int ErrorSounds => _keyDownSounds + _commandSounds;

		public string ErrorSoundSources => $"{_keyDownSounds} unhandled keyDown:, {_commandSounds} passed-on command or text";

		/// <param name="characters">
		/// The character the event carries, when the keyboard layout gives another one than a real press would: an event
		/// created here takes its characters from the layout before its flags are set, so Ctrl+C would carry 'c'.
		/// </param>
		public void Press(ushort keyCode, ulong flags, char? characters = null)
		{
			// AppKit activates the input context of the view a key window's keys go to when the app becomes active,
			// which doesn't happen here either.
			var context = objc_msgSend(objc_msgSend(_handle, Sel("renderingView")), Sel("inputContext"));
			if (context != 0)
			{
				objc_msgSend(context, Sel("activate"));
			}

			_pressedKeyCode = keyCode;
			_keyDownsDelivered = 0;
			foreach (var down in new[] { true, false })
			{
				// The keyboard layout gives the event its characters, as for a real key press.
				var cgEvent = CGEventCreateKeyboardEvent(0, keyCode, down);
				CGEventSetFlags(cgEvent, flags);
				if (characters is { } c)
				{
					var unicode = (ushort)c;
					CGEventKeyboardSetUnicodeString(cgEvent, 1, ref unicode);
				}
				var nsEvent = objc_msgSend(objc_getClass("NSEvent"), Sel("eventWithCGEvent:"), cgEvent);
				objc_msgSend(_app, Sel("sendEvent:"), nsEvent);
				CFRelease(cgEvent);
			}

			if (_keyDownsDelivered == 0)
			{
				var message = $"AppKit didn't deliver the key down of key code {keyCode} to the window: the host never saw the key ({DeliveryState()}).";
				// The results file keeps no message for an inconclusive test: the run's log is where this one shows.
				Console.WriteLine(message);
				Assert.Inconclusive(message);
			}
		}

		// What AppKit decides key delivery from, so a run where no key arrives (a CI agent) says why.
		private string DeliveryState()
		{
			var keyWindow = objc_msgSend(_app, Sel("keyWindow"));
			var screen = objc_msgSend(_handle, Sel("screen"));
			const nint NSWindowOcclusionStateVisible = 1 << 1;
			var session = CGSessionCopyCurrentDictionary();
			var console = "no session";
			if (session != 0)
			{
				var key = CFStringCreateWithCString(0, "kCGSSessionOnConsoleKey", 0x08000100);
				var value = CFDictionaryGetValue(session, key);
				console = value == 0 ? "unknown" : CFBooleanGetValue(value) ? "yes" : "no";
				CFRelease(key);
				CFRelease(session);
			}

			return $"active={((delegate* unmanaged<nint, nint, byte>)_isActive)(_app, Sel("isActive")) != 0}, "
				+ $"keyWindow={(keyWindow == _handle ? "test window" : keyWindow == 0 ? "none" : "other")}, "
				+ $"visible={(objc_msgSend(_handle, Sel("isVisible")) & 0xFF) != 0}, "
				+ $"occlusionVisible={(objc_msgSend(_handle, Sel("occlusionState")) & NSWindowOcclusionStateVisible) != 0}, "
				+ $"onScreen={screen != 0}, screens={objc_msgSend(objc_msgSend(objc_getClass("NSScreen"), Sel("screens")), Sel("count"))}, "
				+ $"console={console}";
		}

		public void Dispose()
		{
			method_setImplementation(class_getInstanceMethod(_windowClass, Sel("noResponderFor:")), (nint)_noResponderFor);
			method_setImplementation(class_getInstanceMethod(_responderClass, Sel("doCommandBySelector:")), (nint)_doCommandBySelector);
			method_setImplementation(class_getInstanceMethod(_responderClass, Sel("insertText:")), (nint)_insertText);
			method_setImplementation(class_getInstanceMethod(_applicationClass, Sel("isActive")), _isActive);
			method_setImplementation(class_getInstanceMethod(_hostWindowClass, Sel("sendEvent:")), (nint)_sendEvent);
		}

		public static string Escape(string s)
		{
			var sb = new StringBuilder();
			foreach (var c in s)
			{
				sb.Append(c is >= ' ' and < (char)0x7F ? c.ToString() : $"\\u{(int)c:X4}");
			}
			return sb.ToString();
		}

		[UnmanagedCallersOnly]
		private static byte IsActive(nint self, nint cmd) => 1;

		[UnmanagedCallersOnly]
		private static void DoCommandBySelector(nint self, nint cmd, nint selector)
		{
			_commandSounds++;
			_doCommandBySelector(self, cmd, selector);
		}

		[UnmanagedCallersOnly]
		private static void InsertText(nint self, nint cmd, nint text)
		{
			_commandSounds++;
			_insertText(self, cmd, text);
		}

		[UnmanagedCallersOnly]
		private static void SendEvent(nint self, nint cmd, nint nsEvent)
		{
			const nint NSEventTypeKeyDown = 10;
			if (objc_msgSend(nsEvent, Sel("type")) == NSEventTypeKeyDown && (ushort)objc_msgSend(nsEvent, Sel("keyCode")) == _pressedKeyCode)
			{
				_keyDownsDelivered++;
			}

			_sendEvent(self, cmd, nsEvent);
		}

		[UnmanagedCallersOnly]
		private static void NoResponderFor(nint self, nint cmd, nint selector)
		{
			// NSWindow beeps here for an unhandled keyDown:, and stays silent for every other selector.
			if (selector == Sel("keyDown:"))
			{
				_keyDownSounds++;
			}

			_noResponderFor(self, cmd, selector);
		}

		private static nint Sel(string name) => sel_registerName(name);

		[DllImport(CoreGraphics)]
		private static extern nint CGEventCreateKeyboardEvent(nint source, ushort virtualKey, [MarshalAs(UnmanagedType.I1)] bool keyDown);

		[DllImport(CoreGraphics)]
		private static extern void CGEventSetFlags(nint cgEvent, ulong flags);

		[DllImport(CoreGraphics)]
		private static extern void CGEventKeyboardSetUnicodeString(nint cgEvent, nuint length, ref ushort unicodeString);

		[DllImport(CoreGraphics)]
		private static extern nint CGSessionCopyCurrentDictionary();

		[DllImport(CoreFoundation)]
		private static extern void CFRelease(nint obj);

		[DllImport(CoreFoundation)]
		private static extern nint CFStringCreateWithCString(nint allocator, string cString, uint encoding);

		[DllImport(CoreFoundation)]
		private static extern nint CFDictionaryGetValue(nint dictionary, nint key);

		[DllImport(CoreFoundation)]
		[return: MarshalAs(UnmanagedType.I1)]
		private static extern bool CFBooleanGetValue(nint boolean);

		[DllImport(LibObjC)]
		private static extern nint objc_getClass(string name);

		[DllImport(LibObjC)]
		private static extern nint sel_registerName(string name);

		[DllImport(LibObjC)]
		private static extern nint object_getClass(nint obj);

		[DllImport(LibObjC)]
		private static extern nint class_getInstanceMethod(nint cls, nint selector);

		[DllImport(LibObjC)]
		private static extern nint method_getImplementation(nint method);

		[DllImport(LibObjC)]
		private static extern nint method_setImplementation(nint method, nint imp);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern nint objc_msgSend(nint receiver, nint selector);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern nint objc_msgSend(nint receiver, nint selector, nint arg);
	}
}
