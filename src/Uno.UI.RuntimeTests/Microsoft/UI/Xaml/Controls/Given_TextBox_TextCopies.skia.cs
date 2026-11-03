using System;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Controls.Extensions;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBox_TextCopies
{
	// A collapsed box is never measured: what an edit allocates is then the edit itself, without the layout.
	// The platform's notifications are left out: they are the bridge to the native side, not the TextBox's own copies.
	// On Android, NotifyValueChanged hands the whole text to autofill and formats it into a debug log line, four more
	// copies per keystroke (https://github.com/unoplatform/uno/issues/26934).
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_A_Character_Is_Typed_Then_The_Text_Is_Copied_Once(bool acceptsReturn)
	{
		// Whatever the previous test left in the window leaves it under the platform's notifications.
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
		using var notifications = TextBox.SetNotificationsProviderForTesting(new NoNotifications());

		long BytesOfAKeystroke(int length)
		{
			var text = string.Concat(Enumerable.Range(0, length / 20 + 1).Select(i => (acceptsReturn ? "lorem ipsum dolor\r" : "lorem ipsum dolor ") + "xy"))[..length];
			var sut = new TextBox { AcceptsReturn = acceptsReturn, IsSpellCheckEnabled = false, Text = text, Visibility = Visibility.Collapsed };
			WindowHelper.WindowContent = sut;
			sut.Select(length / 2, 0);
			// A first keystroke warms the path up.
			sut.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(sut, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: 'a'));
			var before = GC.GetAllocatedBytesForCurrentThread();
			sut.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(sut, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: 'a'));
			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.AreEqual(length + 2, sut.Text.Length, "Both keystrokes were typed.");
			return bytes;
		}

		await WindowHelper.WaitForIdle();
		var small = BytesOfAKeystroke(2_000);
		var large = BytesOfAKeystroke(200_000);
		WindowHelper.WindowContent = null;

		// One copy of the 198,000 more characters, plus a constant.
		var oneCopy = (200_000 - 2_000) * sizeof(char);
		Console.WriteLine($"A keystroke allocated {small} B at 2,000 characters and {large} B at 200,000.");
		Assert.IsLessThan(oneCopy + 64 * 1024, large - small, $"{large - small} B more at 200,000 characters: more than one copy of the text.");
	}

	private sealed class NoNotifications : ITextBoxNotificationsProviderSingleton
	{
		public void OnFocused(TextBoxCore core) { }

		public void OnUnfocused(TextBoxCore core) { }

		public void OnEnteredVisualTree(TextBoxCore core) { }

		public void OnLeaveVisualTree(TextBoxCore core) { }

		public void FinishAutofillContext(bool shouldSave) { }

		public void NotifyValueChanged(TextBoxCore core) { }

		public void NotifySelectionChanged(TextBoxCore core) { }
	}

	public enum TextEntry
	{
		Typing,
		CharacterReceived,
		Paste,
		Ime,
		Text,
		SelectedText,
		UndoRedo,
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Text_With_Line_Endings_Enters_Then_It_Is_Normalized_As_Before(
		TextEntry entry,
		[CombinatorialValues("\r", "\n", "\r\n")] string lineEnding,
		bool acceptsReturn)
	{
		var sut = new TextBox { AcceptsReturn = acceptsReturn, IsSpellCheckEnabled = false, Text = "ab" };
		WindowHelper.WindowContent = sut;
		await WindowHelper.WaitForLoaded(sut);
		sut.Focus(FocusState.Programmatic);
		sut.Select(1, 0);
		var inserted = "x" + lineEnding + "y";

		switch (entry)
		{
			case TextEntry.Typing:
				foreach (var c in inserted)
				{
					sut.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(sut, c is '\r' or '\n' ? VirtualKey.Enter : VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
				}
				break;
			case TextEntry.CharacterReceived:
				// A character composed on a key release (an Alt+numpad code) arrives only through CharacterReceived.
				foreach (var c in inserted)
				{
					sut.SafeRaiseEvent(UIElement.CharacterReceivedEvent, new CharacterReceivedRoutedEventArgs(sut, c, new Windows.UI.Core.CorePhysicalKeyStatus { IsKeyReleased = true }));
				}
				break;
			case TextEntry.Paste:
				sut.Core.PasteFromClipboard(inserted);
				break;
			case TextEntry.Ime:
				if (acceptsReturn && lineEnding == "\r\n")
				{
					// Committing a composition that holds \r\n loses the character after it, before and after this change:
					// normalizing the text shortens it, and the composition's range isn't adjusted.
					Assert.Inconclusive("A composition holding a CR LF with AcceptsReturn loses the next character: https://github.com/unoplatform/uno/issues/26797");
				}
				var host = (IImeSessionHost)sut.Core;
				host.OnImeCompositionStarted();
				host.OnImeCompositionUpdated(inserted, inserted.Length, 0, false, 1);
				host.OnImeCompositionCompleted(inserted, false);
				break;
			case TextEntry.Text:
				sut.Text = "a" + inserted + "b";
				break;
			case TextEntry.SelectedText:
				sut.SelectedText = inserted;
				break;
			case TextEntry.UndoRedo:
				sut.Core.PasteFromClipboard(inserted);
				await WindowHelper.WaitForIdle();
				sut.Undo();
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("ab", sut.Text, "Undone.");
				sut.Redo();
				break;
		}
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(Expected(entry, "a", inserted, "b", acceptsReturn), sut.Text);
		WindowHelper.WindowContent = null;
	}

	// The rule the text box applies: with AcceptsReturn every line ending becomes \r (a typed \r\n is two keys, so two),
	// without it only the first line is kept, except that a paste keeps the text after the caret; a typed line ending
	// without AcceptsReturn isn't inserted at all.
	private static string Expected(TextEntry entry, string before, string inserted, string after, bool acceptsReturn)
	{
		var text = before + inserted + after;
		if (entry == TextEntry.CharacterReceived)
		{
			// Control characters, line endings among them, don't enter through CharacterReceived.
			return text.Replace("\r", "").Replace("\n", "");
		}

		if (acceptsReturn)
		{
			return entry == TextEntry.Typing ? text.Replace('\n', '\r') : text.Replace("\r\n", "\r").Replace('\n', '\r');
		}

		if (entry == TextEntry.Typing)
		{
			return text.Replace("\r", "").Replace("\n", "");
		}

		if (entry is TextEntry.Paste or TextEntry.UndoRedo)
		{
			// The pasted text's first line goes in, as on WinUI.
			var pastedEnd = inserted.IndexOfAny(['\r', '\n']);
			return before + (pastedEnd < 0 ? inserted : inserted[..pastedEnd]) + after;
		}

		var end = text.IndexOfAny(['\r', '\n']);
		return end < 0 ? text : text[..end];
	}
}
