#nullable enable

namespace Microsoft.UI.Xaml.Controls;

// Like WinUI, a word being typed isn't flagged as misspelled until the caret leaves it: a space or punctuation after it,
// or a caret move. A word that was already checked stays flagged while it is edited.
internal sealed partial class TextBoxCore
{
	// Where the word being typed starts; null when no word is being typed.
	private int? _spellCheckWordInProgressStart;

	private void UpdateSpellCheckWordInProgress()
	{
		var caret = _selection.start;
		int? start = null;
		if (IsSpellCheckEnabled
			&& _currentlyTyping
			&& _selection.length == 0
			&& caret > 0
			&& caret <= Text.Length
			&& char.IsLetterOrDigit(Text[caret - 1]))
		{
			var wordStart = GetWordStart(caret);
			// Typing its first letter starts the word; later keys keep it going.
			if (wordStart == caret - 1 || wordStart == _spellCheckWordInProgressStart)
			{
				start = wordStart;
			}
		}

		SetSpellCheckWordInProgress(start, caret);
	}

	private void EndSpellCheckWordInProgressIfCaretLeft(int start, int length)
	{
		if (_spellCheckWordInProgressStart is { } wordStart && (length != 0 || GetWordStart(start) != wordStart))
		{
			SetSpellCheckWordInProgress(null, start);
		}
	}

	private int GetWordStart(int caret)
	{
		var text = Text;
		var start = caret;
		while (start > 0 && start <= text.Length && char.IsLetterOrDigit(text[start - 1]))
		{
			start--;
		}

		return start;
	}

	private void SetSpellCheckWordInProgress(int? start, int caret)
	{
		_spellCheckWordInProgressStart = start;
		if (TextBoxView?.DisplayBlock is { } displayBlock)
		{
			displayBlock.SpellCheckWordInProgress = start is null ? null : caret;
		}
	}
}
