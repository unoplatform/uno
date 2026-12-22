using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	// Measured on native WinUI: the word being typed is flagged once the caret leaves it, not after a pause or when
	// focus moves away, and a word that is already flagged stays flagged while it is edited.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Word_Is_Finished_With_A_Space()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();

		Assert.IsFalse(await HasSquiggle(SUT), "the word being typed should have no squiggle yet");

		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "finishing the word with a space should show its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Typing_Pauses()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();

		await Task.Delay(TimeSpan.FromSeconds(2));
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT), "a pause in typing shouldn't flag the word being typed");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Caret_Leaves_The_Word()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Home, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "moving the caret away should show the squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Focus_Leaves_During_The_Word()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();

		var other = new Button { Content = "Other" };
		((Panel)SUT.Parent).Children.Add(other);
		await WindowHelper.WaitForIdle();
		other.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT), "losing focus shouldn't flag the word being typed");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Flagged_Word_Is_Edited()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();
		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Back, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(await HasSquiggle(SUT), "backspacing into a flagged word should keep its squiggle");

		TypeText(SUT, "s");
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(await HasSquiggle(SUT), "typing onto a flagged word should keep its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Caret_Moves_To_The_Start_Of_The_Word()
	{
		using var _ = UseTestDictionary();

		var SUT = await LoadSpellCheckedTextBox();
		TypeText(SUT, "squiggletesttest");
		await WindowHelper.WaitForIdle();

		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Home, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "moving the caret to the start of the word should show its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Letter_Is_Typed_Before_A_Flagged_Word()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();
		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		SUT.Select(5, 0);
		TypeText(SUT, "a");
		await WindowHelper.WaitForIdle();

		Assert.IsTrue(await HasSquiggle(SUT), "typing in front of a flagged word should keep its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Backspace_Leaves_The_First_Letter_Of_A_Flagged_Word()
	{
		using var _ = UseTestDictionary();

		var SUT = await TypeMisspelledWord();
		TypeText(SUT, " ");
		await WindowHelper.WaitForIdle();

		SUT.Select(7, 0);
		SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Back, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Test suiggletesttest ", SUT.Text);
		Assert.IsTrue(await HasSquiggle(SUT), "backspacing to the first letter of a flagged word should keep its squiggle");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Contraction_Is_Typed()
	{
		using var _ = UseTestDictionary();

		var SUT = await LoadSpellCheckedTextBox();
		TypeText(SUT, "Test doesn'");
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT), "the apostrophe of a contraction shouldn't end the word being typed");

		TypeText(SUT, "t");
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(await HasSquiggle(SUT));
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Word_Is_Typed_Through_The_Ime()
	{
		using var _ = UseTestDictionary();

		var SUT = await LoadSpellCheckedTextBox();

		// The soft keyboards of Android and iOS, and the Wayland IME, send the whole text after each key.
		var host = (IImeSessionHost)SUT.Core;
		const string text = "Test squiggletesttest";
		for (var i = 1; i <= text.Length; i++)
		{
			host.UpdateTextFromNative(text[..i], i, 0);
		}

		await WindowHelper.WaitForIdle();

		Assert.AreEqual(text, SUT.Text);
		Assert.IsFalse(await HasSquiggle(SUT), "the word being typed should have no squiggle yet");
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformSensitive]
	public async Task When_SpellCheck_Squiggle_Is_On_The_Last_Line()
	{
		using var _ = UseTestDictionary();

		// The same two lines in both boxes, so the wave lands on the same pixels; only the taller box has room below them.
		var (onLastLine, height) = await GetSquiggleRowCount(null);
		var (withRoomBelow, _) = await GetSquiggleRowCount(height + 20);

		Assert.IsTrue(withRoomBelow > 0, "the misspelled word should have a squiggle");
		Assert.AreEqual(withRoomBelow, onLastLine, "the last line shouldn't clip the squiggle");

		static async Task<(int rows, double height)> GetSquiggleRowCount(double? height)
		{
			var SUT = new TextBox
			{
				Width = 300,
				FontFamily = new FontFamily("Arial"),
				FontSize = 14,
				AcceptsReturn = true,
				Text = "Test\rxvxvz",
				IsSpellCheckEnabled = true,
				Foreground = new SolidColorBrush(Colors.Black),
				Background = new SolidColorBrush(Colors.White),
				BorderThickness = new Thickness(0),
				VerticalContentAlignment = VerticalAlignment.Top,
			};
			if (height is { } h)
			{
				SUT.Height = h;
			}

			await UITestHelper.Load(SUT);
			await WindowHelper.WaitForIdle();

			var bitmap = await UITestHelper.ScreenShot(SUT);
			var rows = Enumerable.Range(0, bitmap.Height).Count(y => Enumerable.Range(3, bitmap.Width - 6).Any(x =>
			{
				var c = bitmap.GetPixel(x, y);
				return c.R > c.G + 60 && c.R > c.B + 60;
			}));

			return (rows, SUT.ActualHeight);
		}
	}

	private static async Task<bool> HasSquiggle(TextBox textBox)
		=> FindTextAndSquiggleRows(await UITestHelper.ScreenShot(textBox)).highestSquiggleRow is not null;

	private static async Task<TextBox> TypeMisspelledWord()
	{
		var SUT = await LoadSpellCheckedTextBox();

		TypeText(SUT, "Test squiggletesttest");
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("Test squiggletesttest", SUT.Text);

		return SUT;
	}

	private static async Task<TextBox> LoadSpellCheckedTextBox()
	{
		var SUT = new TextBox
		{
			Width = 300,
			IsSpellCheckEnabled = true,
			Foreground = new SolidColorBrush(Colors.Black),
			Background = new SolidColorBrush(Colors.White),
			BorderThickness = new Thickness(0),
		};

		await UITestHelper.Load(new StackPanel { Children = { SUT } });
		SUT.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();

		return SUT;
	}

	// The host's spell checker may be missing or disagree on a word, so these tests bring their own.
	private static IDisposable UseTestDictionary()
	{
		UnicodeText.SpellCheckingServiceOverrideForTesting = new TestDictionarySpellCheckingService();
		return Disposable.Create(() => UnicodeText.SpellCheckingServiceOverrideForTesting = null);
	}

	// Flags every word but a few, with the correction ending at the word's last letter, like the system checkers.
	private sealed class TestDictionarySpellCheckingService : ISpellCheckingService
	{
		private static readonly HashSet<string> _words = ["Test", "doesn't"];

		public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
		{
			var corrections = new List<(int correctionStart, int correctionEnd)?>(wordBoundaries.Count);
			var wordStart = 0;
			foreach (var wordEnd in wordBoundaries)
			{
				var segment = text[wordStart..wordEnd];
				var start = 0;
				while (start < segment.Length && !char.IsLetterOrDigit(segment[start]))
				{
					start++;
				}

				var end = segment.Length;
				while (end > start && !char.IsLetterOrDigit(segment[end - 1]))
				{
					end--;
				}

				corrections.Add(end > start && !_words.Contains(segment[start..end]) ? (start, end) : null);
				wordStart = wordEnd;
			}

			return corrections;
		}

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(
			string text,
			List<int> wordBoundaries,
			int correctionStart,
			int correctionEnd)
			=> null;
	}

	private static void TypeText(TextBox textBox, string text)
	{
		foreach (var c in text)
		{
			textBox.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(textBox, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
		}
	}
}
