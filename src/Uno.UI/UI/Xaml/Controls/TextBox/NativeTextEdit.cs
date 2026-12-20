#nullable enable

using System;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// One replacement a platform's input connection or input field made in its copy of a control's text.
/// </summary>
/// <param name="Start">Where the replaced range starts, in the platform's text as it was before this edit.</param>
/// <param name="RemovedText">What the platform's text had in the replaced range.</param>
/// <param name="InsertedText">What the platform put there.</param>
/// <param name="IsComposing">Whether the inserted text is still being composed.</param>
internal readonly record struct NativeTextEdit(int Start, string RemovedText, string InsertedText, bool IsComposing = false)
{
	/// <summary>
	/// The part of this edit the user entered. A keyboard replaces a whole word to change one letter of it, or puts back the
	/// word it had marked when it is done with it.
	/// </summary>
	/// <param name="caret">Where the caret is in <see cref="InsertedText"/> after the edit, or -1 when it isn't known.</param>
	/// <param name="replacesSelection">Whether the user had selected the replaced range, so nothing of it stays.</param>
	/// <returns>The range of <see cref="InsertedText"/> that was entered, and how much of <see cref="RemovedText"/> it
	/// replaces from the same start.</returns>
	internal (int Start, int RemovedLength, int InsertedLength) GetEnteredPart(int caret, bool replacesSelection)
	{
		var whole = (0, RemovedText.Length, InsertedText.Length);
		if (replacesSelection || RemovedText.Length == 0)
		{
			return whole;
		}

		var (start, end) = FindDifference(
			RemovedText.Length,
			InsertedText.Length,
			CharacterCasingExtensions.GetMatchingPrefixLength(InsertedText, RemovedText, CharacterCasing.Normal),
			CharacterCasingExtensions.GetMatchingSuffixLength(InsertedText, RemovedText, CharacterCasing.Normal),
			caret);
		var removedLength = RemovedText.Length - (InsertedText.Length - end) - start;
		// Typing and deleting leave the rest of the word alone: they change the text at the caret, and a deletion inserts
		// nothing. A suggestion or a correction gives another word, also when it only drops or adds letters.
		var isAtCaret = caret < 0 || caret > InsertedText.Length || caret == end;
		if (end > start)
		{
			if (removedLength > 0
				|| (!IsComposing && InsertedText.AsSpan(start, end - start).ContainsLetterOrDigit())
				|| (IsComposing && !isAtCaret))
			{
				return whole;
			}
		}
		else if (removedLength > 0 && !IsComposing && InsertedText.Length > 0 && !isAtCaret)
		{
			return whole;
		}

		return (start, removedLength, end - start);
	}

	/// <summary>
	/// Where two texts that share up to <paramref name="maxPrefix"/> characters at their start and <paramref name="maxSuffix"/>
	/// at their end differ. When the text around an inserted character repeats it, the caret tells where it went.
	/// </summary>
	/// <returns>The range of the new text that differs from the old one.</returns>
	internal static (int Start, int End) FindDifference(int oldLength, int newLength, int maxPrefix, int maxSuffix, int caret)
	{
		var growth = Math.Max(newLength - oldLength, 0);
		if (caret >= growth && caret <= newLength && newLength - caret <= maxSuffix && caret - growth <= maxPrefix)
		{
			return (caret - growth, caret);
		}

		var end = newLength - Math.Min(maxSuffix, Math.Min(oldLength, newLength) - maxPrefix);
		return (maxPrefix, Math.Max(end, maxPrefix));
	}
}
