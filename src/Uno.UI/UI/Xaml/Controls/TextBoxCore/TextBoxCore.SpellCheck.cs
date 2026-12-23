#nullable enable

namespace Microsoft.UI.Xaml.Controls;

// Like WinUI, a word being typed isn't flagged as misspelled until the caret leaves it: a space or punctuation after it,
// or a caret move. A word that was already checked stays flagged while it is edited.
internal sealed partial class TextBoxCore
{
	// Where the word being typed starts; null when no word is being typed.
	private int? _spellCheckWordInProgressStart;

	// Set while a soft keyboard or IME edit is applied: like a key, it can type a word.
	private bool _isApplyingImeText;

	private void UpdateSpellCheckWordInProgress()
	{
		var text = Text;
		var caret = _selection.start;
		int? start = null;
		if (IsSpellCheckEnabled
			&& (_currentlyTyping || _isApplyingImeText)
			&& _selection.length == 0
			&& caret > 0
			&& caret <= text.Length
			&& IsSpellCheckWordCharacter(text, caret - 1))
		{
			var wordStart = GetWordStart(caret);
			// Typing a word's first letter starts it, unless it lands in front of an existing word; later keys keep it going.
			var startsWord = wordStart == caret - 1 && (caret == text.Length || !IsSpellCheckWordCharacter(text, caret));
			if (startsWord || wordStart == _spellCheckWordInProgressStart)
			{
				start = wordStart;
			}
		}

		SetSpellCheckWordInProgress(start, caret);
	}

	private void EndSpellCheckWordInProgressIfCaretLeft(int start, int length)
	{
		if (_spellCheckWordInProgressStart is { } wordStart && (length != 0 || start == wordStart || GetWordStart(start) != wordStart))
		{
			SetSpellCheckWordInProgress(null, start);
		}
	}

	private int GetWordStart(int caret)
	{
		var text = Text;
		var start = caret;
		while (start > 0 && start <= text.Length && IsSpellCheckWordCharacter(text, start - 1))
		{
			start--;
		}

		return start;
	}

	// An apostrophe after a letter is kept in the word, so typing a contraction ("doesn't") doesn't end it early.
	private static bool IsSpellCheckWordCharacter(string text, int index)
		=> char.IsLetterOrDigit(text[index])
			|| (text[index] is '\'' or '\u2019' && index > 0 && char.IsLetter(text[index - 1]));

	private void SetSpellCheckWordInProgress(int? start, int caret)
	{
		_spellCheckWordInProgressStart = start;
		if (TextBoxView?.DisplayBlock is { } displayBlock)
		{
			displayBlock.SpellCheckWordInProgress = start is null ? null : GetLastLetterOrDigitEnd(start.Value, caret);
		}
	}

	// The checker's span for "doesn'" ends before the apostrophe, so the block is given the end of the last letter.
	private int GetLastLetterOrDigitEnd(int wordStart, int caret)
	{
		var text = Text;
		var end = caret;
		while (end > wordStart && !char.IsLetterOrDigit(text[end - 1]))
		{
			end--;
		}

		return end;
	}
}
