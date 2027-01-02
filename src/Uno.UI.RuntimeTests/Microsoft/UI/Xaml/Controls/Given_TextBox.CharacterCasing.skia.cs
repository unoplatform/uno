#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.Xaml.Controls.Extensions;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation.WasmSemanticDomHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// CharacterCasing cases text as it is entered: typed, pasted, committed by an IME or entered in the platform's input field.
// Text already in the TextBox keeps its case. The typing and paste rows follow WinUI's own tests,
// TextBoxKeyInputTests::VerifyCharacterCasing and VerifyCharacterCasingWorksWithPaste.
public partial class Given_TextBox
{
	private static async Task<TextBox> LoadFocusedCasingTextBox(CharacterCasing casing, string text = "")
	{
		var SUT = new TextBox { Width = 300, CharacterCasing = casing, Text = text };
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		SUT.Focus(FocusState.Programmatic);
		SUT.Select(SUT.Text.Length, 0);
		await WindowHelper.WaitForIdle();
		return SUT;
	}

	private static void TypeCharacters(TextBox textBox, string text)
	{
		foreach (var c in text)
		{
			textBox.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(textBox, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Typed_Characters_Follow_The_Value_At_Typing_Time()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		var textChanging = new List<string>();
		var textChanged = new List<string>();
		var beforeTextChanging = new List<string>();
		SUT.TextChanging += (s, e) => textChanging.Add(s.Text);
		SUT.TextChanged += (s, e) => textChanged.Add(SUT.Text);
		SUT.BeforeTextChanging += (s, e) => beforeTextChanging.Add(e.NewText);

		await KeyboardHelper.PressKeySequence("$d$_a#$u$_a", SUT);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("A", SUT.Text);

		SUT.CharacterCasing = CharacterCasing.Lower;
		await KeyboardHelper.PressKeySequence("$d$_shift#$d$_b#$u$_b#$u$_shift", SUT);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Ab", SUT.Text);

		SUT.CharacterCasing = CharacterCasing.Normal;
		await KeyboardHelper.PressKeySequence("$d$_a#$u$_a#$d$_shift#$d$_b#$u$_b#$u$_shift", SUT);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AbaB", SUT.Text);
		CollectionAssert.AreEqual(new[] { "A", "Ab", "Aba", "AbaB" }, textChanging, "TextChanging sees each cased text once");
		CollectionAssert.AreEqual(new[] { "A", "Ab", "Aba", "AbaB" }, beforeTextChanging);
		CollectionAssert.AreEqual(new[] { "A", "Ab", "Aba", "AbaB" }, textChanged);
		Assert.AreEqual(4, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Typed_Into_Existing_Text_Only_The_Typed_Character_Changes()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "abc");
		SUT.Select(1, 1);

		TypeCharacters(SUT, "x");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("aXc", SUT.Text);
		Assert.AreEqual(2, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Typing_Is_Undone_And_Redone_As_Cased()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);

		TypeCharacters(SUT, "ab");
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("AB", SUT.Text);

		SUT.Undo();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("", SUT.Text);

		SUT.Redo();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("AB", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Typing_At_MaxLength()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		SUT.MaxLength = 2;

		TypeCharacters(SUT, "abc");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AB", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "aßǅǆÿ1-é", "AßǄǄŸ" + "1-É", DisplayName = "Upper: ß has no one-character upper case")]
	[DataRow(CharacterCasing.Upper, "οδοςı", "ΟΔΟΣI", DisplayName = "Upper: final sigma and dotless i")]
	[DataRow(CharacterCasing.Lower, "AẞǅǄI1-", "aßǆǆi1-", DisplayName = "Lower")]
	[DataRow(CharacterCasing.Lower, "ΟΔΟΣ", "οδοσ", DisplayName = "Lower: a sigma that ends the word isn't a final sigma")]
	public async Task When_CharacterCasing_Typed_Special_Characters(CharacterCasing casing, string typed, string expected)
	{
		var SUT = await LoadFocusedCasingTextBox(casing);

		TypeCharacters(SUT, typed);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Typed_Surrogate_Pair_Is_Cased_As_One_Character()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);

		// U+10428 DESERET SMALL LETTER LONG I, typed one UTF-16 half at a time.
		TypeCharacters(SUT, "\U00010428");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("\U00010400", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow("tr-TR", CharacterCasing.Upper, "IIİI")]
	[DataRow("tr-TR", CharacterCasing.Lower, "iiiı")]
	[DataRow("az", CharacterCasing.Upper, "IIİI")]
	[DataRow("az", CharacterCasing.Lower, "iiiı")]
	[DataRow("en-US", CharacterCasing.Upper, "IIİI")]
	[DataRow("en-US", CharacterCasing.Lower, "iiiı")]
	public async Task When_CharacterCasing_Ignores_The_Culture(string culture, CharacterCasing casing, string expected)
	{
		var saved = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo(culture);
		try
		{
			var SUT = await LoadFocusedCasingTextBox(casing);

			// As on WinUI, i and I map to each other in every culture; İ and ı have one case each.
			TypeCharacters(SUT, "iIİı");
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expected, SUT.Text);
		}
		finally
		{
			CultureInfo.CurrentCulture = saved;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.TvOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "TEST STRING")]
	[DataRow(CharacterCasing.Lower, "test string")]
	public async Task When_CharacterCasing_Pasted_Text_Is_Cased(CharacterCasing casing, string expected)
	{
		var SUT = await LoadFocusedCasingTextBox(casing);
		var dp = new DataPackage();
		dp.SetText("Test String");
		Clipboard.SetContent(dp);
		await WindowHelper.WaitForIdle();

		SUT.PasteFromClipboard();

		await WindowHelper.WaitFor(() => SUT.Text == expected);
		Assert.AreEqual(expected.Length, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Paste_Is_Cut_To_MaxLength()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");
		SUT.MaxLength = 4;

		SUT.Core.PasteFromClipboard("cdef");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("abCD", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Spelling_Suggestion_Is_Cased()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "HELO world");

		SUT.Core.ReplaceWithSuggestion(0, 4, "hello");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("HELLO world", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Autofill_Is_Cased()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Lower);

		SUT.Core.ApplyAutofill("Jane@Example.COM");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("jane@example.com", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Input_Casing_Lands_On_The_Typed_Character()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "Ab");

		// The field typed "b" after the "A": its caret, not the repeated letter after it, says which "b" is new.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("Abb", 2, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ABb", SUT.Text);
		Assert.AreEqual(2, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Input_Line_Breaks_Are_No_Edit()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = new TextBox { AcceptsReturn = true, CharacterCasing = CharacterCasing.Upper, Text = "a\rb" };
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		SUT.Focus(FocusState.Programmatic);
		SUT.Select(3, 0);
		await WindowHelper.WaitForIdle();

		// Native fields report the TextBox's \r as \n.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("a\nbc", 4, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("a\rbC", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "hello", 0, 5, "h", "H", DisplayName = "The typed character equals the replaced text's first")]
	[DataRow(CharacterCasing.Lower, "Hello", 0, 5, "H", "h", DisplayName = "Lower, the same")]
	[DataRow(CharacterCasing.Upper, "abc", 1, 1, "abc", "aBc", DisplayName = "The typed character equals the one it replaces")]
	[DataRow(CharacterCasing.Upper, "abc", 1, 2, "ab", "aB", DisplayName = "A shorter text equal to the replaced text's start")]
	public async Task When_CharacterCasing_Native_Input_Replaces_The_Selection(CharacterCasing casing, string initial, int selectionStart, int selectionLength, string native, string expected)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(casing, initial);
		SUT.Select(selectionStart, selectionLength);
		await WindowHelper.WaitForIdle();

		// The field replaced the selection with one typed character, and left its caret after it.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative(native, selectionStart + 1, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Input_Caret_Past_The_Insertion_Keeps_Text_Set_From_Code()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");
		SUT.Select(0, 0);
		await WindowHelper.WaitForIdle();

		// A whole-text set that inserted at the start but left its caret at the end.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("xab", 3, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Xab", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Input_Selected_After_The_Edit_Has_No_Known_Caret()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");
		SUT.Select(1, 0);
		await WindowHelper.WaitForIdle();

		// The field typed "a" after the "a" and selected it: the selection's start is not where the inserted text ends.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("aab", 1, 1);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("aAb", SUT.Text);
		Assert.AreEqual((1, 1), (SUT.SelectionStart, SUT.SelectionLength));
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Field_Input_Is_Cased()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");

		// The platform input field's own edit, as the browser reports it.
		SUT.Core.ApplyNativeInput("abc", 3, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("abC", SUT.Text);
		Assert.AreEqual(3, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Selecting_Text_Set_From_Code_Keeps_Its_Case()
	{
		// Runs against the platform's own input session, which reports each selection change back with the text.
		var SUT = new TextBox { Width = 300, CharacterCasing = CharacterCasing.Upper, Text = "abc def" };
		var other = new Button { Content = "other" };
		WindowHelper.WindowContent = new StackPanel { Children = { SUT, other } };
		await WindowHelper.WaitForLoaded(SUT);
		var changes = new List<string>();
		SUT.TextChanging += (s, e) => changes.Add(s.Text);

		SUT.Focus(FocusState.Programmatic);
		await WaitForKeyboard();
		SUT.SelectAll();
		await WaitForKeyboard();
		SUT.Select(4, 3);
		await WaitForKeyboard();
		SUT.Select(7, 0);
		await WaitForKeyboard();
		SUT.SelectAll();
		await WaitForKeyboard();
		other.Focus(FocusState.Programmatic);
		await WaitForKeyboard();
		SUT.Focus(FocusState.Programmatic);
		await WaitForKeyboard();

		Assert.AreEqual("abc def", SUT.Text);
		Assert.AreEqual(0, changes.Count, string.Join(",", changes));

		SUT.Text = "ghi";
		SUT.SelectAll();
		await WaitForKeyboard();

		Assert.AreEqual("ghi", SUT.Text);

		static async Task WaitForKeyboard()
		{
			await WindowHelper.WaitForIdle();

			if (OperatingSystem.IsAndroid())
			{
				// The keyboard is another process: it answers a selection change some time after it, or not at all. An
				// answer that takes longer can only hide a failure, not cause one.
				await Task.Delay(500);
			}
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "hello", 0, 5, 0, 5, false, DisplayName = "The selected text reported again")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 3, 4, 3, false, DisplayName = "The same, in the middle of the text")]
	[DataRow(CharacterCasing.Lower, "HELLO", 0, 5, 0, 5, false, DisplayName = "The same, Lower")]
	[DataRow(CharacterCasing.Upper, "hello", 0, 5, 5, 0, false, DisplayName = "The selection collapsed to its end")]
	[DataRow(CharacterCasing.Upper, "hello", 0, 5, 2, 3, false, DisplayName = "The start of the selection moved")]
	[DataRow(CharacterCasing.Upper, "hello", 0, 5, 0, 5, true, DisplayName = "An edit that leaves the text and the selection as they were")]
	public async Task When_CharacterCasing_Native_Report_Without_New_Text_Keeps_Text_Set_From_Code(CharacterCasing casing, string text, int start, int length, int nativeStart, int nativeLength, bool isUnknownEdit)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(casing, text);
		var changes = 0;
		SUT.BeforeTextChanging += (s, e) => changes++;
		NativeTextEdit[]? edits = isUnknownEdit ? null : [];

		SUT.Select(start, length);
		await WindowHelper.WaitForIdle();
		((IImeSessionHost)SUT.Core).UpdateTextFromNative(text, nativeStart, nativeLength, edits);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(text, SUT.Text);
		Assert.AreEqual((nativeStart, nativeLength), (SUT.SelectionStart, SUT.SelectionLength));

		// The same from a platform input field, as the browser reports it.
		SUT.Select(start, length);
		await WindowHelper.WaitForIdle();
		SUT.Core.ApplyNativeInput(text, nativeStart, nativeLength, edits);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(text, SUT.Text);
		Assert.AreEqual(0, changes);
	}

	// The edits of a soft keyboard, as "start|removed|inserted", with a "~" at the end while the inserted text is composed.
	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "teh Cat", 3, 0, "0|teh|THE", "THE Cat", 3, DisplayName = "Suggestion for a word set from code")]
	[DataRow(CharacterCasing.Upper, "helo wOrld", 10, 0, "5|wOrld|WORLD ", "helo WORLD ", 11, DisplayName = "Suggestion with the case the TextBox applies")]
	[DataRow(CharacterCasing.Upper, "Abc", 3, 0, "0|Abc|ABC ", "ABC ", 4, DisplayName = "Suggestion that only changes the case")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|definitely ", "abc DEFINITELY ", 15, DisplayName = "Suggestion that completes the word")]
	[DataRow(CharacterCasing.Lower, "CaT dog", 3, 0, "0|CaT|Cat", "cat dog", 3, DisplayName = "Lower: suggestion with a capital")]
	[DataRow(CharacterCasing.Upper, "helo wOrld", 10, 0, "5|wOrld|World~", "helo WORLD", 10, DisplayName = "Suggestion that arrives as a composition")]
	[DataRow(CharacterCasing.Upper, "teh cat", 3, 0, "0|teh|the;3||' '", "THE  cat", 4, DisplayName = "Autocorrect on space")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|def", "abc def", 7, DisplayName = "Word committed as it is")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|def ", "abc def ", 8, DisplayName = "Word committed with a space")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|def;7||' ';8||help~", "abc def HELP", 12, DisplayName = "Swiped word after a word set from code")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|defx~", "abc defX", 8, DisplayName = "Letter typed at the end of a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def", 5, 0, "4|def|ddef~", "abc dDef", 6, DisplayName = "Letter typed after the same letter of a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 0, "4|def|ddef~", "abc Ddef", 5, DisplayName = "Letter typed before the same letter of a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|de~", "abc de", 6, DisplayName = "Letter deleted from a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def ghi", 11, 0, "7| ghi|", "abc def", 7, DisplayName = "Word deleted by the keyboard")]
	[DataRow(CharacterCasing.Upper, "abc def ghi", 4, 3, "4|def|def", "abc DEF ghi", 7, DisplayName = "Clipboard text over the same selected text")]
	[DataRow(CharacterCasing.Upper, "abc def ghi", 4, 3, "4|def|dog~", "abc DOG ghi", 7, DisplayName = "Suggestion over the selection")]
	[DataRow(CharacterCasing.Upper, "abc def", 0, 7, "0|abc def|;0||a", "A", 1, DisplayName = "Key that deletes the selection first")]
	[DataRow(CharacterCasing.Upper, "abcde", 2, 1, "3|d|;1|b|", "ace", -1, DisplayName = "Text deleted on both sides of the selection")]
	[DataRow(CharacterCasing.Lower, "HELLLO", 6, 0, "0|HELLLO|HELLO", "hello", 5, DisplayName = "Suggestion that only drops a letter")]
	[DataRow(CharacterCasing.Upper, "helllo cat", 6, 0, "0|helllo|hello", "HELLO cat", 5, DisplayName = "Suggestion that only drops a letter, before a word")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|de", "abc de", 6, DisplayName = "Backspace sent as the shorter word")]
	[DataRow(CharacterCasing.Upper, "abc dfe", 7, 0, "4|dfe|def", "abc DEF", 7, DisplayName = "Autocorrect that swaps two letters")]
	[DataRow(CharacterCasing.Upper, "helo", 4, 0, "0|helo|hello~", "HELLO", 5, DisplayName = "Suggestion that only adds a letter, as a composition")]
	[DataRow(CharacterCasing.Lower, "HELO", 4, 0, "0|HELO|HELLO~", "hello", 5, DisplayName = "Lower: suggestion that only adds a letter, as a composition")]
	[DataRow(CharacterCasing.Upper, "abc def", 7, 0, "4|def|ghi", "abc GHI", 7, DisplayName = "Undo the platform makes")]
	public async Task When_CharacterCasing_Native_Edit_Is_Cased_Where_The_Platform_Made_It(CharacterCasing casing, string initial, int selectionStart, int selectionLength, string edits, string expected, int caret)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(casing, initial);
		var native = initial;
		var nativeEdits = new List<NativeTextEdit>();
		foreach (var part in edits.Split(';').Select(e => e.Split('|')))
		{
			var (start, inserted) = (int.Parse(part[0], CultureInfo.InvariantCulture), part[2].Replace("'", ""));
			nativeEdits.Add(new(start, part[1], inserted.TrimEnd('~'), IsComposing: inserted.EndsWith('~')));
			Assert.AreEqual(part[1], native.Substring(start, part[1].Length), "the platform's text at the edit");
			native = native.Remove(start, part[1].Length).Insert(start, inserted.TrimEnd('~'));
		}

		var (nativeStart, nativeLength) = caret >= 0 ? (caret, 0) : (1, 1);
		SUT.Select(selectionStart, selectionLength);
		await WindowHelper.WaitForIdle();
		((IImeSessionHost)SUT.Core).UpdateTextFromNative(native, nativeStart, nativeLength, nativeEdits);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
		Assert.AreEqual((nativeStart, nativeLength), (SUT.SelectionStart, SUT.SelectionLength));

		// The same from a platform input field, as the browser reports it.
		SUT.Text = initial;
		SUT.Select(selectionStart, selectionLength);
		await WindowHelper.WaitForIdle();
		SUT.Core.ApplyNativeInput(native, nativeStart, nativeLength, nativeEdits);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "hello", "HELLO", DisplayName = "Fits")]
	[DataRow(CharacterCasing.Upper, "hello world", "hel", DisplayName = "Too long: refused")]
	[DataRow(CharacterCasing.Normal, "hello world", "hel", DisplayName = "Normal: too long, refused")]
	public async Task When_CharacterCasing_Native_Edit_Meets_MaxLength(CharacterCasing casing, string suggestion, string expected)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(casing, "hel");
		SUT.MaxLength = 5;

		((IImeSessionHost)SUT.Core).UpdateTextFromNative(suggestion, suggestion.Length, 0, [new(0, "hel", suggestion)]);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
	}

	// A suggestion the keyboard makes in the platform's own text field, with the edit as the platform reports it.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android | RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "a\U0001F600teh Cat", 3, 6, "the", "a\U0001F600THE Cat")]
	[DataRow(CharacterCasing.Upper, "helllo cat", 0, 6, "hello", "HELLO cat")]
	[DataRow(CharacterCasing.Lower, "HELLLO", 0, 6, "HELLO", "hello")]
	public async Task When_CharacterCasing_Platform_Field_Suggestion_Is_Cased(CharacterCasing casing, string initial, int start, int end, string suggestion, string expected)
	{
		var SUT = await LoadFocusedCasingTextBox(casing, initial);
		SUT.Select(end, 0);
		await WindowHelper.WaitForIdle();

		if (OperatingSystem.IsAndroid())
		{
			// The keyboard marks the word and commits the suggestion over it, in one batch.
			var extension = ImeSessionCoordinator.GetExtension(SUT.Core)!;
			var plugin = GetNonPublic(extension, "Plugin")!;
			object? connection = null;
			await WindowHelper.WaitFor(() => (connection = GetNonPublic(plugin, "ActiveInputConnection")) is not null);
			var text = Activator.CreateInstance(Type.GetType("Java.Lang.String, Mono.Android")!, suggestion)!;
			CallNonPublic(connection!, "BeginBatchEdit");
			CallNonPublic(connection!, "SetComposingRegion", start, end);
			CallNonPublic(connection!, "CommitText", text, 1);
			CallNonPublic(connection!, "EndBatchEdit");
		}
		else
		{
			// UIKit replaces the word's range, as for a QuickType suggestion or an autocorrection.
			var field = SUT.Core.TextBoxView?.Extension?.GetType()
				.GetField("_textBoxView", BindingFlags.NonPublic | BindingFlags.Instance)?
				.GetValue(SUT.Core.TextBoxView.Extension)!;
			var beginning = GetNonPublic(field, "BeginningOfDocument")!;
			var range = CallNonPublic(field, "GetTextRange", CallNonPublic(field, "GetPosition", beginning, (nint)start), CallNonPublic(field, "GetPosition", beginning, (nint)end));
			CallNonPublic(field, "ReplaceText", range, suggestion);
		}

		await WindowHelper.WaitFor(() => string.Equals(SUT.Text, expected, StringComparison.OrdinalIgnoreCase));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(expected, SUT.Text);
	}

	// The Android keyboard keeps its own word while the RichEditBox cases it, so it needs the cased text once it is done.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Android)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_RichEditBox_Platform_Gets_The_Cased_Text_When_Its_Composition_Ends()
	{
		var SUT = new RichEditBox { Width = 300, CharacterCasing = CharacterCasing.Upper };
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		SUT.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		var extension = ImeSessionCoordinator.GetExtension(SUT)!;
		var plugin = GetNonPublic(extension, "Plugin")!;
		object? connection = null;
		await WindowHelper.WaitFor(() => (connection = GetNonPublic(plugin, "ActiveInputConnection")) is not null);
		string Editable() => GetNonPublic(connection!, "Editable")!.ToString()!;
		string Text()
		{
			SUT.Document.GetText(global::Microsoft.UI.Text.TextGetOptions.None, out var text);
			return text.TrimEnd('\r');
		}

		var composed = Activator.CreateInstance(Type.GetType("Java.Lang.String, Mono.Android")!, "ab")!;
		CallNonPublic(connection!, "BeginBatchEdit");
		CallNonPublic(connection!, "SetComposingText", composed, 1);
		CallNonPublic(connection!, "EndBatchEdit");
		await WindowHelper.WaitFor(() => Text() == "AB");
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("ab", Editable(), "the keyboard keeps its word while it composes");

		CallNonPublic(connection!, "FinishComposingText");
		await WindowHelper.WaitFor(() => Editable() == "AB", timeoutMS: 3000, message: "the keyboard gets the cased text");
		Assert.AreEqual("AB", Text());
	}

	private static object? GetNonPublic(object target, string name)
		=> target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target);

	private static object? CallNonPublic(object target, string name, params object?[] args)
		=> target.GetType()
			.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
			.First(m => m.Name == name
				&& m.GetParameters() is var parameters
				&& parameters.Length == args.Length
				&& parameters.Select((p, i) => args[i] is null || p.ParameterType.IsInstanceOfType(args[i])).All(fits => fits))
			.Invoke(target, args);

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Edits_Do_Not_Lead_To_The_Native_Text()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");

		// The platform's text counts, whatever it said it changed.
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("abc", 3, 0, [new(7, "x", "y")]);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abC", SUT.Text);

		((IImeSessionHost)SUT.Core).UpdateTextFromNative("abCd", 4, 0, [new(0, "", "z")]);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("abCD", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "ab", "abc", "abC", DisplayName = "Typed character")]
	[DataRow(CharacterCasing.Upper, "teh Cat", "THE Cat", "THE Cat", DisplayName = "Replaced word")]
	[DataRow(CharacterCasing.Upper, "helo wOrld", "helo WORLD", "helo WORLD", DisplayName = "Replaced word with the case the TextBox applies")]
	[DataRow(CharacterCasing.Lower, "AB", "ABC", "ABc", DisplayName = "Lower")]
	public async Task When_CharacterCasing_Accessibility_Text_Is_Cased(CharacterCasing casing, string initial, string value, string expected)
	{
		var SUT = await LoadFocusedCasingTextBox(casing, initial);

		// Accessibility elements only give their whole text.
		Assert.IsTrue(SUT.Core.ApplyAccessibilityTextInput(value, value.Length, value.Length));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
		Assert.AreEqual(expected.Length, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Field_Input_Casing_Lands_On_The_Typed_Character()
	{
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "Ab");

		// The caret the browser reports, not the TextBox's own at the end, says which "b" is new.
		SUT.Core.ApplyNativeInput("Abb", 2, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ABb", SUT.Text);
		Assert.AreEqual(2, SUT.SelectionStart);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Native_Edit_During_A_Composition_The_TextBox_Applies_Is_Cased()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("he", cursorPosition: 2);
		await WindowHelper.WaitForIdle();
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("xabhe", 1, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Xabhe", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Becomes_Normal_During_A_Platform_Applied_Composition_The_Text_Stays_Cased()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		var host = (IImeSessionHost)SUT.Core;
		var ended = 0;
		SUT.TextCompositionEnded += (s, e) => ended++;

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", textAlreadyApplied: true);
		host.UpdateTextFromNative("ab", 2, 0);
		await WindowHelper.WaitForIdle();
		fake.EndImeSessionCalled = false;
		var starts = fake.StartCount;

		// Changing between the casings that keep casing the platform's text leaves the composition alone.
		SUT.CharacterCasing = CharacterCasing.Lower;
		Assert.IsTrue(SUT.IsComposing);
		Assert.IsFalse(fake.EndImeSessionCalled);

		// The platform's "ab" would come back with the next letter, so the session restarts with the TextBox's text.
		SUT.CharacterCasing = CharacterCasing.Normal;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("AB", SUT.Text);
		Assert.IsFalse(SUT.IsComposing);
		Assert.AreEqual(1, ended);
		Assert.IsTrue(fake.EndImeSessionCalled);
		Assert.AreEqual(starts + 1, fake.StartCount);

		host.UpdateTextFromNative("ABc", 3, 0);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("ABc", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Normal, 0)]
	[DataRow(CharacterCasing.Upper, 1)]
	public async Task When_CharacterCasing_Platform_Is_Given_The_Cased_Text_When_Its_Composition_Ends(CharacterCasing casing, int expectedUpdates)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(casing);

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", textAlreadyApplied: true);
		((IImeSessionHost)SUT.Core).UpdateTextFromNative("ab", 2, 0);
		// The text change is laid out first: that sends an update of its own.
		SUT.UpdateLayout();
		await WindowHelper.WaitForIdle();
		fake.Updates.Clear();

		fake.SimulateCompositionEnd();
		// The TextBox queues its update when the composition ends, so this runs after it.
		var isQueueDone = false;
		Assert.IsTrue(SUT.DispatcherQueue.TryEnqueue(() => isQueueDone = true));
		await WindowHelper.WaitFor(() => isQueueDone);

		Assert.AreEqual(expectedUpdates, fake.Updates.FindAll(u => u == ImeSessionUpdate.TextAndSelection).Count);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Character_From_Key_Release_Is_Cased()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");
		SUT.Select(1, 0);
		await WindowHelper.WaitForIdle();

		// A Windows Alt+numpad character arrives on the key release, through CharacterReceived.
		SUT.SafeRaiseEvent(
			UIElement.CharacterReceivedEvent,
			new CharacterReceivedRoutedEventArgs(SUT, '\u0161', new global::Windows.UI.Core.CorePhysicalKeyStatus { IsKeyReleased = true, RepeatCount = 1 }));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("a\u0160b", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Ime_Composition_Is_Cased_When_Committed()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "X");
		var ended = new List<(int start, int length)>();
		SUT.TextCompositionEnded += (_, e) => ended.Add((e.StartIndex, e.Length));

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("he", cursorPosition: 2);
		fake.SimulateCompositionUpdate("hel", cursorPosition: 3);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Xhel", SUT.Text, "the composition is shown as the IME composes it");

		fake.SimulateCompositionComplete("hello");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("XHELLO", SUT.Text);
		Assert.AreEqual(6, SUT.SelectionStart);
		CollectionAssert.AreEqual(new[] { (1, 5) }, ended);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Ime_Partial_Commit_Cases_Only_The_Committed_Part()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", cursorPosition: 2);
		fake.SimulateCompositionPartialCommit("ab", "c", cursorPosition: 1);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ABc", SUT.Text);
		Assert.IsTrue(SUT.IsComposing);

		fake.SimulateCompositionComplete("c");
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("ABC", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Ime_Composition_Ended_Without_Commit_Is_Cased()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Lower);

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ABC", cursorPosition: 3);
		fake.SimulateCompositionEnd();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("abc", SUT.Text);
		Assert.IsFalse(SUT.IsComposing);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Ime_Composition_Ended_Without_Commit_Keeps_The_Rest_And_The_Caret()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab cd");
		SUT.Select(3, 0);
		await WindowHelper.WaitForIdle();

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("xyz", cursorPosition: 2);
		fake.SimulateCompositionEnd();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ab XYZcd", SUT.Text);
		Assert.AreEqual((5, 0), (SUT.SelectionStart, SUT.SelectionLength));
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Ime_Composition_Ended_Without_Commit_Keeps_A_Backward_Selection()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("abc", cursorPosition: 3);
		SUT.Core.SelectInternal(3, -2);
		await WindowHelper.WaitForIdle();
		fake.SimulateCompositionEnd();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ABC", SUT.Text);
		Assert.AreEqual((1, 2), (SUT.SelectionStart, SUT.SelectionLength));
		Assert.IsTrue(SUT.IsBackwardSelection);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(false, DisplayName = "MaxLength")]
	[DataRow(true, DisplayName = "BeforeTextChanging")]
	public async Task When_CharacterCasing_Ime_Commit_Is_Refused_The_Composition_Left_Is_Cased(bool refuseInHandler)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		if (refuseInHandler)
		{
			SUT.BeforeTextChanging += (s, e) => e.Cancel = e.NewText.Length > 3;
		}
		else
		{
			SUT.MaxLength = 3;
		}

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", cursorPosition: 1);
		await WindowHelper.WaitForIdle();
		var caret = SUT.SelectionStart;
		fake.SimulateCompositionComplete("abcd");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AB", SUT.Text);
		Assert.IsFalse(SUT.IsComposing);
		Assert.AreEqual((caret, 0), (SUT.SelectionStart, SUT.SelectionLength));
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow("MaxLength", "")]
	[DataRow("BeforeTextChanging", "")]
	[DataRow("End", "")]
	[DataRow("MaxLength", "x")]
	[DataRow("BeforeTextChanging", "x")]
	[DataRow("End", "x")]
	public async Task When_CharacterCasing_Ime_Composition_Left_Undo_Steps(string ending, string typedBefore)
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		if (ending == "BeforeTextChanging")
		{
			SUT.BeforeTextChanging += (s, e) => e.Cancel = e.NewText.Length > 3;
		}
		else if (ending == "MaxLength")
		{
			SUT.MaxLength = 3;
		}

		TypeCharacters(SUT, typedBefore);
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", cursorPosition: 2);
		await WindowHelper.WaitForIdle();
		if (ending == "End")
		{
			fake.SimulateCompositionEnd();
		}
		else
		{
			fake.SimulateCompositionComplete("abcd");
		}

		await WindowHelper.WaitForIdle();
		var trace = SUT.Text;
		for (var i = 0; i < 2; i++)
		{
			SUT.Undo();
			await WindowHelper.WaitForIdle();
			trace += $" undo:{SUT.Text}";
		}

		SUT.Redo();
		await WindowHelper.WaitForIdle();
		trace += $" redo:{SUT.Text}";

		// One step takes back the composition and its casing, with what was typed before it. With nothing typed before, it
		// goes back to the text as the IME gave it.
		Assert.AreEqual(typedBefore == "" ? "AB undo:ab undo:ab redo:AB" : "XAB undo: undo: redo:XAB", trace);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Platform_Applied_Composition_Is_Cased_As_It_Comes()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		var host = (IImeSessionHost)SUT.Core;
		var beforeTextChanging = new List<string>();
		var textChanging = new List<string>();
		var textChanged = new List<string>();
		SUT.BeforeTextChanging += (s, e) => beforeTextChanging.Add(e.NewText);
		SUT.TextChanging += (s, e) => textChanging.Add(s.Text);
		SUT.TextChanged += (s, e) => textChanged.Add(SUT.Text);

		// Android's InputConnection: the platform applies each composition update, then syncs its text, which still holds
		// the composition as the IME gave it.
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("he", textAlreadyApplied: true);
		host.UpdateTextFromNative("he", 2, 0);
		await WindowHelper.WaitForIdle();
		fake.SimulateCompositionUpdate("hel", textAlreadyApplied: true);
		host.UpdateTextFromNative("hel", 3, 0);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("HEL", SUT.Text);
		Assert.IsTrue(SUT.IsComposing);
		Assert.AreEqual(3, SUT.SelectionStart);

		// The IME commits a word that differs from the composition.
		fake.SimulateCompositionComplete("help", textAlreadyApplied: true);
		host.UpdateTextFromNative("help", 4, 0);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("HELP", SUT.Text);
		Assert.IsFalse(SUT.IsComposing);
		var expectedChanges = new[] { "HE", "HEL", "HELP" };
		CollectionAssert.AreEqual(expectedChanges, beforeTextChanging, "BeforeTextChanging");
		CollectionAssert.AreEqual(expectedChanges, textChanging, "TextChanging");
		CollectionAssert.AreEqual(expectedChanges, textChanged, "TextChanged");

		// A composition that ends without changing its text.
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("me", textAlreadyApplied: true);
		host.UpdateTextFromNative("helpme", 6, 0);
		fake.SimulateCompositionEnd();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("HELPME", SUT.Text);
		Assert.AreEqual(6, SUT.SelectionStart);
		Assert.IsFalse(SUT.IsComposing);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Platform_Applied_Commit_Is_Followed_At_Once_By_The_Next_Composition()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		var host = (IImeSessionHost)SUT.Core;

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("hello", textAlreadyApplied: true);
		host.UpdateTextFromNative("hello", 5, 0);
		fake.SimulateCompositionComplete("hello", textAlreadyApplied: true);

		// The next word's composition starts before anything else runs; the platform still holds "hello".
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("w", textAlreadyApplied: true);
		host.UpdateTextFromNative("hellow", 6, 0);
		fake.SimulateCompositionComplete("w", textAlreadyApplied: true);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("HELLOW", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Platform_Applied_Word_Is_Committed_Without_A_Commit_Event()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab ");
		var host = (IImeSessionHost)SUT.Core;

		// Swipe typing: one batch commits a word and starts composing the next, so the composition only moves on.
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("hello", textAlreadyApplied: true);
		host.UpdateTextFromNative("ab hello", 8, 0);
		fake.SimulateCompositionUpdate("w", textAlreadyApplied: true);
		host.UpdateTextFromNative("ab hello w", 10, 0);
		fake.SimulateCompositionUpdate("world", textAlreadyApplied: true);
		host.UpdateTextFromNative("ab hello world", 14, 0);
		fake.SimulateCompositionEnd();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ab HELLO WORLD", SUT.Text, "the text set from code keeps its case");
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Platform_Text_Still_Uncased_Keeps_Text_Set_From_Code()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, " xyz");
		var host = (IImeSessionHost)SUT.Core;
		SUT.Select(0, 0);
		await WindowHelper.WaitForIdle();

		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("ab", textAlreadyApplied: true);
		host.UpdateTextFromNative("ab xyz", 2, 0);
		fake.SimulateCompositionEnd();
		SUT.Select(6, 0);
		await WindowHelper.WaitForIdle();

		// The platform's text still has the word as it was composed when the next character comes.
		host.UpdateTextFromNative("ab xyzq", 7, 0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AB xyzQ", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Platform_Applied_Composition_Ignores_The_Culture()
	{
		var saved = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
		try
		{
			using var _ = new TextBoxFeatureConfigDisposable();
			var fake = new FakeImeTextBoxExtension();
			using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
			var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
			var host = (IImeSessionHost)SUT.Core;

			fake.SimulateCompositionStart();
			fake.SimulateCompositionUpdate("i", textAlreadyApplied: true);
			host.UpdateTextFromNative("i", 1, 0);
			fake.SimulateCompositionComplete("ii", textAlreadyApplied: true);
			host.UpdateTextFromNative("ii", 2, 0);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("II", SUT.Text);
		}
		finally
		{
			CultureInfo.CurrentCulture = saved;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Field_Composition_Is_One_Cased_Undo_Step()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		var changes = new List<string>();
		SUT.TextChanged += (s, e) => changes.Add(SUT.Text);

		// The browser: its input applies the composition and reports the input's value after each update.
		fake.SimulateCompositionStart();
		fake.SimulateCompositionUpdate("a", textAlreadyApplied: true);
		SUT.Core.ApplyNativeInput("a", 1, 0);
		await WindowHelper.WaitForIdle();
		fake.SimulateCompositionUpdate("ab", textAlreadyApplied: true);
		SUT.Core.ApplyNativeInput("ab", 2, 0);
		fake.SimulateCompositionComplete("ab", textAlreadyApplied: true);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AB", SUT.Text);
		CollectionAssert.AreEqual(new[] { "A", "AB" }, changes);

		SUT.Undo();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("", SUT.Text);

		SUT.Redo();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("AB", SUT.Text);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Changes_While_Focused_The_Keyboard_Hint_Follows()
	{
		using var _ = new TextBoxFeatureConfigDisposable();
		var fake = new FakeImeTextBoxExtension();
		using var imeDisposable = TextBox.SetImeExtensionForTesting(fake);
		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Normal, "Abc");
		fake.Updates.Clear();

		SUT.CharacterCasing = CharacterCasing.Upper;
		await WindowHelper.WaitForIdle();

		CollectionAssert.Contains(fake.Updates, ImeSessionUpdate.CharacterCasing);
		Assert.AreEqual(CharacterCasing.Upper, ((IImeSessionHost)SUT.Core).CharacterCasing);
		Assert.AreEqual("Abc", SUT.Text, "the text already there keeps its case");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Browser_Input_Gets_The_Hint_And_The_Cased_Text()
	{
		const string ReadHint = "(function(){const i = document.getElementById('uno-input'); return i ? (i.getAttribute('autocapitalize') ?? '<none>') : 'missing';})()";

		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper, "ab");
		string hint = "";
		await WindowHelper.WaitFor(() => (hint = InvokeBrowserJs(ReadHint)) != "missing");
		Assert.AreEqual("characters", hint);

		SUT.CharacterCasing = CharacterCasing.Lower;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("none", InvokeBrowserJs(ReadHint));

		SUT.CharacterCasing = CharacterCasing.Normal;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("<none>", InvokeBrowserJs(ReadHint));

		// The input's own edit (a keyboard that ignores the hint): the TextBox cases it and gives the input the cased text.
		SUT.CharacterCasing = CharacterCasing.Upper;
		await WindowHelper.WaitForIdle();
		InvokeBrowserJs("(function(){const i = document.getElementById('uno-input'); i.value = 'abc'; i.setSelectionRange(3, 3); i.dispatchEvent(new Event('input')); return 'ok';})()");
		await WindowHelper.WaitFor(() => SUT.Text == "abC");
		await WindowHelper.WaitFor(() => InvokeBrowserJs("(function(){return document.getElementById('uno-input').value;})()") == "abC");
		Assert.AreEqual(3, SUT.SelectionStart);
	}

	// The input event of an edit the browser made in its input: the range it replaced, the new text and the event's type.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "helo wOrld", 5, 10, "World", "insertReplacementText", "helo WORLD", DisplayName = "Suggestion")]
	[DataRow(CharacterCasing.Upper, "helo wOrld", 5, 10, "World", "insertCompositionText", "helo WORLD", DisplayName = "Suggestion that arrives as a composition")]
	[DataRow(CharacterCasing.Lower, "CaT dog", 0, 3, "Cat", "insertReplacementText", "cat dog", DisplayName = "Lower: suggestion with a capital")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 7, "defx", "insertCompositionText", "abc defX", DisplayName = "Letter typed at the end of a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 7, "de", "insertCompositionText", "abc de", DisplayName = "Letter deleted from a composed word")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 7, "def", "insertCompositionText", "abc def", DisplayName = "Composed word put back as it is")]
	[DataRow(CharacterCasing.Upper, "Abc", 1, 1, "b", "insertText", "ABbc", DisplayName = "Letter typed before the same letter")]
	[DataRow(CharacterCasing.Upper, "abc def", 0, 0, "x", "insertFromDrop", "Xabc def", DisplayName = "Text the browser doesn't name")]
	[DataRow(CharacterCasing.Upper, "abc def", 3, 7, "", "deleteWordBackward", "abc", DisplayName = "Word deleted")]
	[DataRow(CharacterCasing.Upper, "abc", 3, 3, "x\r\ny", "insertText", "abcXY", DisplayName = "Text the input holds differently")]
	[DataRow(CharacterCasing.Upper, "teh Cat", 0, 3, "the", "insertReplacementText!", "THE Cat", DisplayName = "Replacement without its text")]
	[DataRow(CharacterCasing.Upper, "abc def", 4, 7, "ghi", "historyUndo!", "abc GHI", DisplayName = "Undo the browser makes")]
	public async Task When_CharacterCasing_Browser_Edit_Is_Cased_Where_The_Browser_Made_It(CharacterCasing casing, string initial, int start, int end, string inserted, string inputType, string expected)
	{
		var SUT = await LoadFocusedCasingTextBox(casing, initial);
		await WindowHelper.WaitFor(() => InvokeBrowserJs("(function(){return document.getElementById('uno-input')?.value ?? 'missing';})()") == initial);

		// A "!" marks an event without its text, as browsers send for some types.
		var hasData = inserted.Length > 0 && inputType != "insertFromDrop" && !inputType.EndsWith('!');
		inputType = inputType.TrimEnd('!');
		var isComposing = inputType == "insertCompositionText";
		inserted = inserted.Replace("\r", "\\r").Replace("\n", "\\n");
		var data = hasData ? $"'{inserted}'" : "null";
		InvokeBrowserJs("(function(){const i = document.getElementById('uno-input');"
			+ (isComposing
				? $"i.dispatchEvent(new CompositionEvent('compositionstart', {{ data: '' }})); i.setSelectionRange({start}, {end}); i.dispatchEvent(new CompositionEvent('compositionupdate', {{ data: {data} }}));"
				: "")
			+ $"i.setRangeText('{inserted}', {start}, {end}, 'end');"
			+ $"i.dispatchEvent(new InputEvent('input', {{ isComposing: {(isComposing ? "true" : "false")}, inputType: '{inputType}', data: {data} }}));"
			+ (isComposing ? $"i.dispatchEvent(new CompositionEvent('compositionend', {{ data: {data} }}));" : "")
			+ "return 'ok';})()");
		await WindowHelper.WaitFor(() => string.Equals(SUT.Text, expected, StringComparison.OrdinalIgnoreCase));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expected, SUT.Text);
		await WindowHelper.WaitFor(() => InvokeBrowserJs("(function(){return document.getElementById('uno-input').value;})()") == expected);
	}

	// The browser's own undo and redo (its Edit menu), through its real undo stack. That stack doesn't know the cased text the
	// TextBox writes back, so its redo can insert text that was never in the TextBox: that text is cased as well.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow("insertText:ab;undo;redo", DisplayName = "Typed, undone and redone")]
	[DataRow("insertText:12;insertText:a;undo;undo;redo;redo", DisplayName = "Digits, then a letter, undone and redone")]
	public async Task When_CharacterCasing_Browser_Undo_And_Redo_Keep_The_Casing(string steps)
	{
		static string Value() => InvokeBrowserJs("(function(){return document.getElementById('uno-input')?.value ?? 'missing';})()");

		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		await WindowHelper.WaitFor(() => Value() == "");

		foreach (var step in steps.Split(';'))
		{
			var parts = step.Split(':', 2);
			var argument = parts.Length > 1 ? $", false, '{parts[1]}'" : "";
			InvokeBrowserJs($"(function(){{return String(document.execCommand('{parts[0]}'{argument}));}})()");
			await WindowHelper.WaitForIdle();
			// The TextBox gives the input its cased text back.
			await WindowHelper.WaitFor(() => Value() == SUT.Text);

			Assert.AreEqual(SUT.Text.ToUpperInvariant(), SUT.Text, step);
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Browser_Keyboard_Hint_Changes_With_A_New_Input()
	{
		// "<hint>,<whether the input is the one marked last>,<whether it has the focus>,<value>,<caret>". Marks the input.
		static string State() => InvokeBrowserJs("(function(){const i = document.getElementById('uno-input'); if (!i) { return 'missing'; }"
			+ "const s = [i.getAttribute('autocapitalize') ?? '-', i.unoTestMark ? 'same' : 'new', document.activeElement === i ? 'focused' : 'unfocused', i.value, i.selectionStart].join(',');"
			+ "i.unoTestMark = true; return s;})()");

		var upper = new TextBox { Width = 300, CharacterCasing = CharacterCasing.Upper, Text = "U" };
		var normal = new TextBox { Width = 300, Text = "one" };
		var normal2 = new TextBox { Width = 300, Text = "two" };
		var lower = new TextBox { Width = 300, CharacterCasing = CharacterCasing.Lower, Text = "l" };
		WindowHelper.WindowContent = new StackPanel { Children = { upper, normal, normal2, lower } };
		await WindowHelper.WaitForLoaded(lower);
		var lostFocus = 0;

		async Task<string> Focus(TextBox textBox)
		{
			textBox.Select(textBox.Text.Length, 0);
			textBox.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			return State();
		}

		// A threaded build replaces the input on every move between TextBoxes, whatever the hint.
		static void AssertReused(string expected, string actual)
			=> Assert.AreEqual(
				expected,
				global::Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled ? actual.Replace(",new,", ",same,") : actual);

		await Focus(upper);
		// An open keyboard keeps the hint it got when an input was focused, so a different hint needs another input.
		Assert.AreEqual("-,new,focused,one,3", await Focus(normal));
		AssertReused("-,same,focused,two,3", await Focus(normal2));
		Assert.AreEqual("none,new,focused,l,1", await Focus(lower));
		Assert.AreEqual("characters,new,focused,U,1", await Focus(upper));

		upper.LostFocus += (s, e) => lostFocus++;
		upper.CharacterCasing = CharacterCasing.Normal;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("-,new,focused,U,1", State());
		Assert.AreEqual(0, lostFocus);
		Assert.AreNotEqual(FocusState.Unfocused, upper.FocusState);
		Assert.AreEqual("1", InvokeBrowserJs("(function(){return String(document.querySelectorAll('#uno-input').length);})()"));

		upper.IsSpellCheckEnabled = !upper.IsSpellCheckEnabled;
		await WindowHelper.WaitForIdle();
		AssertReused("-,same,focused,U,1", State());
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, "ab", "AB")]
	[DataRow(CharacterCasing.Lower, "AB", "ab")]
	public async Task When_CharacterCasing_Becomes_Normal_During_A_Browser_Composition_The_Text_Stays_Cased(CharacterCasing casing, string composed, string cased)
	{
		const string ReadValue = "(function(){const i = document.getElementById('uno-input'); return i ? i.value : 'missing';})()";

		var SUT = await LoadFocusedCasingTextBox(casing);
		await WindowHelper.WaitFor(() => InvokeBrowserJs(ReadValue) != "missing");
		InvokeBrowserJs("(function(){const i = document.getElementById('uno-input');"
			+ "i.dispatchEvent(new CompositionEvent('compositionstart', { data: '' }));"
			+ $"i.dispatchEvent(new CompositionEvent('compositionupdate', {{ data: '{composed}' }}));"
			+ $"i.value = '{composed}'; i.setSelectionRange(2, 2);"
			+ $"i.dispatchEvent(new InputEvent('input', {{ isComposing: true, inputType: 'insertCompositionText', data: '{composed}' }}));"
			+ "return 'ok';})()");
		await WindowHelper.WaitFor(() => SUT.Text == cased);

		SUT.CharacterCasing = CharacterCasing.Normal;
		await WindowHelper.WaitFor(() => InvokeBrowserJs(ReadValue) == cased);
		Assert.IsFalse(SUT.IsComposing);

		InvokeBrowserJs("(function(){const i = document.getElementById('uno-input'); i.value += 'c'; i.setSelectionRange(3, 3); i.dispatchEvent(new InputEvent('input', { inputType: 'insertText', data: 'c' })); return 'ok';})()");
		await WindowHelper.WaitFor(() => SUT.Text == cased + "c");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Browser_Composition_Is_Cased_And_Given_Back_When_It_Ends()
	{
		const string ReadValue = "(function(){const i = document.getElementById('uno-input'); return i ? i.value : 'missing';})()";
		static string Compose(string text) =>
			"(function(){const i = document.getElementById('uno-input');"
			+ $"i.dispatchEvent(new CompositionEvent('compositionupdate', {{ data: '{text}' }}));"
			+ $"i.value = '{text}'; i.setSelectionRange({text.Length}, {text.Length});"
			+ $"i.dispatchEvent(new InputEvent('input', {{ isComposing: true, inputType: 'insertCompositionText', data: '{text}' }}));"
			+ "return 'ok';})()";

		var SUT = await LoadFocusedCasingTextBox(CharacterCasing.Upper);
		await WindowHelper.WaitFor(() => InvokeBrowserJs(ReadValue) != "missing");

		// The keyboard composes a word: the input holds the composition as the keyboard gave it.
		InvokeBrowserJs("(function(){document.getElementById('uno-input').dispatchEvent(new CompositionEvent('compositionstart', { data: '' })); return 'ok';})()");
		InvokeBrowserJs(Compose("he"));
		await WindowHelper.WaitFor(() => SUT.Text == "HE");
		InvokeBrowserJs(Compose("hel"));
		await WindowHelper.WaitFor(() => SUT.Text == "HEL");
		Assert.IsTrue(SUT.IsComposing);
		Assert.AreEqual("hel", InvokeBrowserJs(ReadValue), "the input keeps the composition until it ends");

		InvokeBrowserJs("(function(){document.getElementById('uno-input').dispatchEvent(new CompositionEvent('compositionend', { data: 'hel' })); return 'ok';})()");
		await WindowHelper.WaitFor(() => InvokeBrowserJs(ReadValue) == "HEL");

		Assert.AreEqual("HEL", SUT.Text);
		Assert.IsFalse(SUT.IsComposing);
		Assert.AreEqual(3, SUT.SelectionStart);
	}

	// The bridge passes on indexes from JavaScript. An edit whose range doesn't fit the text is left out, and the texts are compared.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Normal, "abc")]
	[DataRow(CharacterCasing.Upper, "ABC")]
	public async Task When_CharacterCasing_Browser_Edit_Outside_The_Text_Is_Left_Out(CharacterCasing casing, string expected)
	{
		var onInputTextChanged = AppDomain.CurrentDomain.GetAssemblies()
			.Select(a => a.GetType("Uno.UI.Runtime.BrowserInvisibleTextBoxViewExtension"))
			.FirstOrDefault(t => t is not null)
			?.GetMethod("OnInputTextChanged", BindingFlags.NonPublic | BindingFlags.Static);
		Assert.IsNotNull(onInputTextChanged);
		var SUT = await LoadFocusedForBrowserIme("");
		SUT.CharacterCasing = casing;
		await WindowHelper.WaitForIdle();
		var errors = new List<string>();
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			errors.Add(e.Exception.Message);
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandled;
		try
		{
			// Text, selection start and length, then the edit: its start, the text it removed, the length it inserted, composing.
			onInputTextChanged.Invoke(null, new object?[] { "abc", 3, 0, 2, "", 5, false });
			await WindowHelper.WaitForIdle();
		}
		catch (TargetInvocationException e)
		{
			errors.Add(e.InnerException?.Message ?? e.Message);
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandled;
		}

		Assert.AreEqual("", string.Join(" | ", errors));
		Assert.AreEqual(expected, SUT.Text);
	}

	// WebKit's order when a candidate is picked: the composition is removed, the committed text inserted, then the composition ends.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Normal, "", DisplayName = "Normal")]
	[DataRow(CharacterCasing.Normal, "x", DisplayName = "Normal, after a letter")]
	[DataRow(CharacterCasing.Upper, "", DisplayName = "Upper")]
	public async Task When_CharacterCasing_Browser_Commit_Follows_The_Removed_Composition(CharacterCasing casing, string prefix)
	{
		var SUT = await LoadFocusedForBrowserIme(prefix);
		SUT.CharacterCasing = casing;
		await WindowHelper.WaitForIdle();
		var errors = new List<string>();
		void OnUnhandled(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			errors.Add(e.Exception.Message);
			e.Handled = true;
		}

		Application.Current.UnhandledException += OnUnhandled;
		try
		{
			var p = prefix.Length;
			await ReplayOnHiddenInput(ImeStart());
			await ReplayOnHiddenInput(ImeCompose(p, p, "kan", prefix + "kan", p + 3));
			await ReplayOnHiddenInput(
				$"t.value='{prefix}';t.setSelectionRange({p},{p});t.dispatchEvent(new InputEvent('input',{{isComposing:true,inputType:'deleteCompositionText'}}));");
			Assert.AreEqual(prefix, SUT.Text, "the composition is removed");

			await ReplayOnHiddenInput(
				$"t.value='{prefix}KJ';t.setSelectionRange({p + 2},{p + 2});t.dispatchEvent(new InputEvent('input',{{isComposing:true,inputType:'insertFromComposition',data:'KJ'}}));");
			await ReplayOnHiddenInput(ImeEnd("KJ"));

			Assert.AreEqual("", string.Join(" | ", errors));
			Assert.AreEqual(prefix + "KJ", SUT.Text);
			Assert.AreEqual(p + 2, SUT.SelectionStart);
		}
		finally
		{
			Application.Current.UnhandledException -= OnUnhandled;
		}
	}

	// The selected "A" is what the typed "a" becomes: the browser's edit was taken, so its caret stays after the letter.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	[DataRow(CharacterCasing.Upper, false, DisplayName = "Upper, typed")]
	[DataRow(CharacterCasing.Upper, true, DisplayName = "Upper, composed")]
	[DataRow(CharacterCasing.Normal, false, DisplayName = "Normal, typed")]
	[DataRow(CharacterCasing.Normal, true, DisplayName = "Normal, composed")]
	public async Task When_CharacterCasing_Browser_Input_Over_A_Selection_That_Is_Its_Cased_Text(CharacterCasing casing, bool composed)
	{
		var SUT = await LoadFocusedForBrowserIme("A");
		SUT.CharacterCasing = casing;
		SUT.SelectAll();
		await WindowHelper.WaitForIdle();

		// Each letter replaces the input's own selection, as a keyboard does.
		static Task Type(string c)
			=> ReplayOnHiddenInput($"t.setRangeText('{c}',t.selectionStart,t.selectionEnd,'end');t.dispatchEvent(new InputEvent('input',{{inputType:'insertText',data:'{c}'}}));");

		if (composed)
		{
			await ReplayOnHiddenInput(ImeStart());
			await ReplayOnHiddenInput(ImeCompose(0, 1, "a", "a", 1));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual((1, 0), (SUT.SelectionStart, SUT.SelectionLength), "caret during the composition");
			await ReplayOnHiddenInput(ImeEnd("a"));
		}
		else
		{
			await Type("a");
		}

		await WindowHelper.WaitForIdle();
		await Type("b");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(casing == CharacterCasing.Upper ? "AB" : "ab", SUT.Text);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Browser_Suggestion_That_Is_The_Cased_Word_Moves_The_Caret()
	{
		var SUT = await LoadFocusedForBrowserIme("HELLO");
		SUT.CharacterCasing = CharacterCasing.Upper;
		SUT.Select(3, 0);
		await WindowHelper.WaitForIdle();

		await ReplayOnHiddenInput("t.setRangeText('hello',0,5,'end');t.dispatchEvent(new InputEvent('input',{inputType:'insertReplacementText',data:'hello'}));");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("HELLO", SUT.Text);
		Assert.AreEqual(5, SUT.SelectionStart);
	}

	// The input keeps its hint while it composes, and takes the new one when the composition ends.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/8634")]
	public async Task When_CharacterCasing_Changes_During_A_Browser_Composition_The_Hint_Follows_When_It_Ends()
	{
		var SUT = await LoadFocusedForBrowserIme("");
		SUT.CharacterCasing = CharacterCasing.Upper;
		await WindowHelper.WaitForIdle();

		await ReplayOnHiddenInput(ImeStart());
		await ReplayOnHiddenInput(ImeCompose(0, 0, "ab", "ab", 2));
		SUT.CharacterCasing = CharacterCasing.Lower;
		await WindowHelper.WaitForIdle();
		await ReplayOnHiddenInput(ImeEnd("ab"));
		await WindowHelper.WaitForIdle();
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("AB", SUT.Text);
		Assert.AreEqual("none", InvokeBrowserJs(
			"(function(){return document.getElementById('uno-input').getAttribute('autocapitalize') ?? '-';})()"));
	}
}
