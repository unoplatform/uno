#nullable enable

using System;
using System.Buffers;
using System.Text;

namespace Microsoft.UI.Xaml.Controls;

internal static class CharacterCasingExtensions
{
	/// <summary>
	/// Applies <paramref name="casing"/> to <paramref name="text"/>, which is entering a text control.
	/// </summary>
	/// <returns><paramref name="text"/> itself when no character changes.</returns>
	internal static string Apply(this CharacterCasing casing, string text) => casing.Apply(text, 0, text.Length);

	/// <summary>
	/// Applies <paramref name="casing"/> to the <paramref name="length"/> characters of <paramref name="text"/> at
	/// <paramref name="start"/>, the part that is entering a text control. The rest of the text keeps its case.
	/// </summary>
	/// <remarks>
	/// Case mapping is per character, the same in every culture, and keeps the length (ß stays ß), so offsets into the text
	/// stay valid. A range that starts on the second half of a surrogate pair takes in the first half, so a pair entered one half
	/// at a time is cased as one character. A lone surrogate is kept.
	/// </remarks>
	/// <returns><paramref name="text"/> itself when no character changes.</returns>
	internal static string Apply(this CharacterCasing casing, string text, int start, int length)
	{
		if (casing is not (CharacterCasing.Upper or CharacterCasing.Lower) || length <= 0)
		{
			return text;
		}

		var end = Math.Min(start + length, text.Length);
		if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
		{
			start--;
		}

		char[]? cased = null;
		for (var i = start; i < end;)
		{
			if (Rune.DecodeFromUtf16(text.AsSpan(i, end - i), out var rune, out var consumed) == OperationStatus.Done)
			{
				var mapped = casing == CharacterCasing.Upper ? ToUpper(rune) : ToLower(rune);
				if (mapped != rune && mapped.Utf16SequenceLength == consumed)
				{
					cased ??= text.ToCharArray();
					mapped.EncodeToUtf16(cased.AsSpan(i));
				}
			}

			i += Math.Max(consumed, 1);
		}

		return cased is null ? text : new string(cased);
	}

	/// <summary>
	/// Whether <paramref name="native"/> is <paramref name="text"/> up to the case of its characters and its line breaks: a
	/// platform's copy of a control's text, which still holds what the user entered as the platform received it.
	/// </summary>
	internal static bool EqualsIgnoringCase(ReadOnlySpan<char> native, ReadOnlySpan<char> text)
		=> native.Length == text.Length && GetMatchingPrefixLength(native, text, casing: null) == text.Length;

	internal static bool ContainsLetterOrDigit(this ReadOnlySpan<char> text)
	{
		foreach (var rune in text.EnumerateRunes())
		{
			if (Rune.IsLetterOrDigit(rune))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// The length of the start <paramref name="native"/> and <paramref name="text"/> share up to their line breaks and the case
	/// of their characters. It never ends inside a surrogate pair.
	/// </summary>
	/// <param name="casing">The casing that turns the native characters into those of the text, or null when either does.</param>
	internal static int GetMatchingPrefixLength(ReadOnlySpan<char> native, ReadOnlySpan<char> text, CharacterCasing? casing)
	{
		var limit = Math.Min(native.Length, text.Length);
		var length = 0;
		while (length < limit)
		{
			var width = length + 1 < limit && char.IsHighSurrogate(native[length]) && char.IsHighSurrogate(text[length]) ? 2 : 1;
			if (!Matches(native.Slice(length, width), text.Slice(length, width), casing))
			{
				break;
			}

			length += width;
		}

		return length;
	}

	/// <summary>
	/// The length of the end <paramref name="native"/> and <paramref name="text"/> share, matched as
	/// <see cref="GetMatchingPrefixLength"/> matches their start.
	/// </summary>
	internal static int GetMatchingSuffixLength(ReadOnlySpan<char> native, ReadOnlySpan<char> text, CharacterCasing? casing)
	{
		var limit = Math.Min(native.Length, text.Length);
		var length = 0;
		while (length < limit)
		{
			var nativeEnd = native.Length - length;
			var textEnd = text.Length - length;
			var width = length + 1 < limit && char.IsLowSurrogate(native[nativeEnd - 1]) && char.IsLowSurrogate(text[textEnd - 1]) ? 2 : 1;
			if (!Matches(native.Slice(nativeEnd - width, width), text.Slice(textEnd - width, width), casing))
			{
				break;
			}

			length += width;
		}

		return length;
	}

	private static bool Matches(ReadOnlySpan<char> native, ReadOnlySpan<char> text, CharacterCasing? casing)
	{
		if (native.SequenceEqual(text))
		{
			return true;
		}

		var upper = casing is null or CharacterCasing.Upper;
		var lower = casing is null or CharacterCasing.Lower;
		if (native.Length == 1)
		{
			var (n, t) = (native[0], text[0]);
			return (n is '\r' or '\n' && t is '\r' or '\n')
				|| (Rune.TryCreate(n, out var nativeChar)
					&& ((upper && ToUpper(nativeChar).Value == t) || (lower && ToLower(nativeChar).Value == t)));
		}

		return Rune.TryCreate(native[0], native[1], out var nativeRune)
			&& Rune.TryCreate(text[0], text[1], out var textRune)
			&& ((upper && ToUpper(nativeRune) == textRune) || (lower && ToLower(nativeRune) == textRune));
	}

	// As WinUI, and Win32's CharUpper and CharLower, casing ignores the culture: i and I map to each other even in Turkish.
	// That is .NET's casing for cultures without Turkish rules: the invariant one, which leaves İ and ı alone, plus those two.
	private static Rune ToUpper(Rune rune) => rune.Value == 'ı' ? new Rune('I') : Rune.ToUpperInvariant(rune);

	private static Rune ToLower(Rune rune) => rune.Value == 'İ' ? new Rune('i') : Rune.ToLowerInvariant(rune);
}
