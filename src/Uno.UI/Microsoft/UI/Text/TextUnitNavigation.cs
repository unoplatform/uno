#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Microsoft.UI.Text
{
	// Text-based (geometry-independent) unit boundary computation for the functional Text Object Model.
	//
	// Word chunks are character-class runs over Unicode text elements, which are never split: a run of
	// letters/digits (or of other non-space, non-break text elements) plus its trailing spaces, while \r, \n,
	// \t and \r\n are each their own chunk. This is not the ICU word model of UnicodeText.GetWordAt. Sentence
	// chunks end at ., ? or ! followed by ASCII whitespace/end-of-story, and include trailing whitespace.
	// Paragraph chunks split on \r, \n, \r\n and U+2029, and each paragraph includes its trailing break.
	//
	// TODO Uno: Line/Screen/Window units are geometry-based and are handled by the control against the
	// shared DisplayBlock layout, not here. Section units are not yet supported.
	internal static class TextUnitNavigation
	{
		internal static int GetTextElementStart(string text, int position)
		{
			if (position <= 0 || position >= text.Length)
			{
				return position;
			}

			var starts = StringInfo.ParseCombiningCharacters(text);
			var index = Array.BinarySearch(starts, position);
			return index >= 0 ? position : starts[Math.Max(0, ~index - 1)];
		}

		internal static int GetTextElementStart(TextElementBoundaryView boundaries, int position)
			=> boundaries.GetStart(position);

		internal static int GetTextElementEnd(string text, int position)
		{
			if (position <= 0 || position >= text.Length)
			{
				return position;
			}

			var starts = StringInfo.ParseCombiningCharacters(text);
			var index = Array.BinarySearch(starts, position);
			return index >= 0 ? position : (~index < starts.Length ? starts[~index] : text.Length);
		}

		internal static int GetTextElementEnd(TextElementBoundaryView boundaries, int position)
			=> boundaries.GetEnd(position);

		internal static int[] GetTextElementBoundaries(string text)
		{
			var starts = StringInfo.ParseCombiningCharacters(text);
			var boundaries = new int[starts.Length + 1];
			starts.CopyTo(boundaries, 0);
			boundaries[boundaries.Length - 1] = text.Length;

			return boundaries;
		}

		internal static string TruncateToUtf16Boundary(string text, int maxLength)
		{
			if (maxLength <= 0)
			{
				return string.Empty;
			}

			if (text.Length <= maxLength)
			{
				return text;
			}

			if (char.IsHighSurrogate(text[maxLength - 1]) && char.IsLowSurrogate(text[maxLength]))
			{
				maxLength++;
			}

			return text.Substring(0, maxLength);
		}

		internal static string TruncateToUtf16Limit(string text, int maxLength)
		{
			if (maxLength <= 0)
			{
				return string.Empty;
			}

			if (text.Length <= maxLength)
			{
				return text;
			}

			if (char.IsHighSurrogate(text[maxLength - 1]) && char.IsLowSurrogate(text[maxLength]))
			{
				maxLength--;
			}

			return text.Substring(0, maxLength);
		}

		internal static List<(int start, int length)> GetWordChunks(string text)
		{
			var values = GetTextElementBoundaries(text);
			return GetWordChunks(text, new TextElementBoundaryView(values, values.Length));
		}

		internal static List<(int start, int length)> GetWordChunks(string text, TextElementBoundaryView boundaries)
		{
			var chunks = new List<(int start, int length)>();
			var elementCount = boundaries.Count - 1;
			var elementIndex = 0;
			while (elementIndex < elementCount)
			{
				var start = boundaries[elementIndex];
				if (text[start] == '\r' && start + 1 < text.Length && text[start + 1] == '\n')
				{
					elementIndex++;
					while (elementIndex < elementCount && boundaries[elementIndex] < start + 2)
					{
						elementIndex++;
					}
				}
				else
				{
					var kind = GetWordTextElementKind(text, start);
					elementIndex++;
					if (kind is WordTextElementKind.Word or WordTextElementKind.Other)
					{
						while (elementIndex < elementCount
							&& GetWordTextElementKind(text, boundaries[elementIndex]) == kind)
						{
							elementIndex++;
						}
					}

					if (kind is WordTextElementKind.Word or WordTextElementKind.Other or WordTextElementKind.Space)
					{
						while (elementIndex < elementCount
							&& GetWordTextElementKind(text, boundaries[elementIndex]) == WordTextElementKind.Space)
						{
							elementIndex++;
						}
					}
				}

				chunks.Add((start, boundaries[elementIndex] - start));
			}

			return chunks;
		}

		internal static List<(int start, int length)> GetWordChunks(TextStoryBuffer text, TextElementBoundaryView boundaries)
		{
			var chunks = new List<(int start, int length)>();
			var elementCount = boundaries.Count - 1;
			var elementIndex = 0;
			while (elementIndex < elementCount)
			{
				var start = boundaries[elementIndex];
				if (text[start] == '\r' && start + 1 < text.Length && text[start + 1] == '\n')
				{
					elementIndex++;
					while (elementIndex < elementCount && boundaries[elementIndex] < start + 2)
					{
						elementIndex++;
					}
				}
				else
				{
					var kind = GetWordTextElementKind(text, start);
					elementIndex++;
					if (kind is WordTextElementKind.Word or WordTextElementKind.Other)
					{
						while (elementIndex < elementCount
							&& GetWordTextElementKind(text, boundaries[elementIndex]) == kind)
						{
							elementIndex++;
						}
					}

					if (kind is WordTextElementKind.Word or WordTextElementKind.Other or WordTextElementKind.Space)
					{
						while (elementIndex < elementCount
							&& GetWordTextElementKind(text, boundaries[elementIndex]) == WordTextElementKind.Space)
						{
							elementIndex++;
						}
					}
				}

				chunks.Add((start, boundaries[elementIndex] - start));
			}

			return chunks;
		}

		private static WordTextElementKind GetWordTextElementKind(string text, int start)
		{
			var first = text[start];
			if (first is '\r' or '\n' or '\t')
			{
				return WordTextElementKind.Break;
			}

			if (first == ' ')
			{
				return WordTextElementKind.Space;
			}

			if (!Rune.TryGetRuneAt(text, start, out var value))
			{
				return WordTextElementKind.Other;
			}

			if (Rune.IsLetterOrDigit(value))
			{
				return WordTextElementKind.Word;
			}

			return Rune.GetUnicodeCategory(value) is UnicodeCategory.NonSpacingMark
				or UnicodeCategory.SpacingCombiningMark
				or UnicodeCategory.EnclosingMark
				or UnicodeCategory.ConnectorPunctuation
				? WordTextElementKind.Word
				: WordTextElementKind.Other;
		}

		private static WordTextElementKind GetWordTextElementKind(TextStoryBuffer text, int start)
		{
			var first = text[start];
			if (first is '\r' or '\n' or '\t')
			{
				return WordTextElementKind.Break;
			}

			if (first == ' ')
			{
				return WordTextElementKind.Space;
			}

			if (!text.TryGetRuneAt(start, out var value))
			{
				return WordTextElementKind.Other;
			}

			if (Rune.IsLetterOrDigit(value))
			{
				return WordTextElementKind.Word;
			}

			return Rune.GetUnicodeCategory(value) is UnicodeCategory.NonSpacingMark
				or UnicodeCategory.SpacingCombiningMark
				or UnicodeCategory.EnclosingMark
				or UnicodeCategory.ConnectorPunctuation
				? WordTextElementKind.Word
				: WordTextElementKind.Other;
		}

		private enum WordTextElementKind
		{
			Word,
			Space,
			Break,
			Other,
		}

		internal static List<(int start, int length)> GetParagraphChunks(string text)
		{
			var chunks = new List<(int start, int length)>();
			var length = text.Length;
			var i = 0;
			while (i < length)
			{
				var start = i;
				while (i < length)
				{
					if (text[i] == '\r' && i < length - 1 && text[i + 1] == '\n')
					{
						i += 2;
						break;
					}

					if (text[i] is '\r' or '\n' or '\u2029')
					{
						i++;
						break;
					}

					i++;
				}

				chunks.Add((start, i - start));
			}

			return chunks;
		}

		internal static List<(int start, int length)> GetParagraphChunks(TextStoryBuffer text)
		{
			var chunks = new List<(int start, int length)>();
			var position = 0;
			while (position < text.Length)
			{
				var end = text.FindParagraphEnd(position);
				chunks.Add((position, end - position));
				position = end;
			}

			return chunks;
		}

		internal static List<(int start, int length)> GetParagraphChunksIncludingFinal(string text)
		{
			var chunks = GetParagraphChunks(text);
			if (text.Length == 0 || EndsInParagraphBreak(text))
			{
				chunks.Add((text.Length, 0));
			}

			return chunks;
		}

		internal static bool IsParagraphBreakAt(string text, int indexAfterBreak)
		{
			if (indexAfterBreak <= 0 || indexAfterBreak > text.Length)
			{
				return false;
			}

			var value = text[indexAfterBreak - 1];
			if (value == '\r' && indexAfterBreak < text.Length && text[indexAfterBreak] == '\n')
			{
				return false;
			}

			return value is '\r' or '\n' or '\u2029';
		}

		internal static bool IsParagraphBreakAt(TextStoryBuffer text, int indexAfterBreak)
		{
			if (indexAfterBreak <= 0 || indexAfterBreak > text.Length)
			{
				return false;
			}

			var value = text[indexAfterBreak - 1];
			if (value == '\r' && indexAfterBreak < text.Length && text[indexAfterBreak] == '\n')
			{
				return false;
			}

			return value is '\r' or '\n' or '\u2029';
		}

		internal static bool EndsInParagraphBreak(string text)
			=> IsParagraphBreakAt(text, text.Length);

		internal static bool EndsInParagraphBreak(TextStoryBuffer text)
			=> IsParagraphBreakAt(text, text.Length);

		internal static bool IsParagraphStart(string text, int position)
			=> position == 0 || IsParagraphBreakAt(text, position);

		internal static bool IsParagraphStart(TextStoryBuffer text, int position)
			=> position == 0 || IsParagraphBreakAt(text, position);

		internal static int GetHardLineBreakLengthEndingAt(string text, int end)
		{
			if (end <= 0 || end > text.Length)
			{
				return 0;
			}

			if (end >= 2 && text[end - 2] == '\r' && text[end - 1] == '\n')
			{
				return 2;
			}

			var value = text[end - 1];
			if (value == '\r' && end < text.Length && text[end] == '\n')
			{
				return 0;
			}

			return value is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029' ? 1 : 0;
		}

		internal static int GetHardLineBreakLengthEndingAt(TextStoryBuffer text, int end)
		{
			if (end <= 0 || end > text.Length)
			{
				return 0;
			}

			if (end >= 2 && text[end - 2] == '\r' && text[end - 1] == '\n')
			{
				return 2;
			}

			var value = text[end - 1];
			if (value == '\r' && end < text.Length && text[end] == '\n')
			{
				return 0;
			}

			return value is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029' ? 1 : 0;
		}

		internal static int GetHardLineBreakLengthAt(string text, int start)
		{
			if (start < 0 || start >= text.Length)
			{
				return 0;
			}

			if (text[start] == '\r' && start + 1 < text.Length && text[start + 1] == '\n')
			{
				return 2;
			}

			return text[start] is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029' ? 1 : 0;
		}

		internal static int GetHardLineBreakLengthAt(TextStoryBuffer text, int start)
		{
			if (start < 0 || start >= text.Length)
			{
				return 0;
			}

			if (text[start] == '\r' && start + 1 < text.Length && text[start + 1] == '\n')
			{
				return 2;
			}

			return text[start] is '\n' or '\v' or '\f' or '\r' or '\u0085' or '\u2028' or '\u2029' ? 1 : 0;
		}

		internal static bool IsHardLineBreakAt(string text, int indexAfterBreak)
			=> GetHardLineBreakLengthEndingAt(text, indexAfterBreak) != 0;

		internal static (int start, int length) GetLogicalLineChunk(string text, int position)
		{
			position = Math.Clamp(position, 0, text.Length);
			var start = 0;
			for (var end = 1; end <= text.Length; end++)
			{
				if (!IsHardLineBreakAt(text, end))
				{
					continue;
				}

				if (position < end)
				{
					return (start, end - start);
				}

				start = end;
			}

			return (start, text.Length - start);
		}

		internal static (int start, int length) GetLogicalLineChunk(TextStoryBuffer text, int position)
		{
			position = Math.Clamp(position, 0, text.Length);
			var start = text.FindHardLineStart(position);
			var end = text.FindHardLineEnd(position);
			return (start, end - start);
		}

		internal static List<(int start, int length)> GetSentenceChunks(string text)
		{
			var chunks = new List<(int start, int length)>();
			var start = 0;
			var i = 0;
			while (i < text.Length)
			{
				var isTerminator = text[i] is '.' or '?' or '!';
				var followedByBoundary = i + 1 == text.Length || IsSentenceWhitespace(text[i + 1]);
				i++;
				if (!isTerminator || !followedByBoundary)
				{
					continue;
				}

				while (i < text.Length && IsSentenceWhitespace(text[i]))
				{
					i++;
				}

				chunks.Add((start, i - start));
				start = i;
			}

			if (start < text.Length)
			{
				chunks.Add((start, text.Length - start));
			}

			return chunks;
		}

		internal static List<(int start, int length)> GetSentenceChunks(TextStoryBuffer text)
		{
			var chunks = new List<(int start, int length)>();
			var start = 0;
			var i = 0;
			while (i < text.Length)
			{
				var isTerminator = text[i] is '.' or '?' or '!';
				var followedByBoundary = i + 1 == text.Length || IsSentenceWhitespace(text[i + 1]);
				i++;
				if (!isTerminator || !followedByBoundary)
				{
					continue;
				}

				while (i < text.Length && IsSentenceWhitespace(text[i]))
				{
					i++;
				}

				chunks.Add((start, i - start));
				start = i;
			}

			if (start < text.Length)
			{
				chunks.Add((start, text.Length - start));
			}

			return chunks;
		}

		private static bool IsSentenceWhitespace(char value)
			=> value == '\u2029' || value <= '\x7f' && char.IsWhiteSpace(value);

		// Returns the text chunks for a unit, or null when the unit is not text-navigable here
		// (Character/Story are handled directly by the caller; geometry units by the control).
		internal static List<(int start, int length)>? GetChunks(string text, global::Microsoft.UI.Text.TextRangeUnit unit)
			=> unit switch
			{
				global::Microsoft.UI.Text.TextRangeUnit.Word => GetWordChunks(text),
				global::Microsoft.UI.Text.TextRangeUnit.Sentence => GetSentenceChunks(text),
				global::Microsoft.UI.Text.TextRangeUnit.Paragraph => GetParagraphChunks(text),
				_ => null,
			};

		internal static List<(int start, int length)>? GetChunks(
			string text,
			global::Microsoft.UI.Text.TextRangeUnit unit,
			TextElementBoundaryView textElementBoundaries)
			=> unit switch
			{
				global::Microsoft.UI.Text.TextRangeUnit.Word => GetWordChunks(text, textElementBoundaries),
				global::Microsoft.UI.Text.TextRangeUnit.Sentence => GetSentenceChunks(text),
				global::Microsoft.UI.Text.TextRangeUnit.Paragraph => GetParagraphChunks(text),
				_ => null,
			};

		internal static List<(int start, int length)>? GetChunks(
			TextStoryBuffer text,
			global::Microsoft.UI.Text.TextRangeUnit unit,
			TextElementBoundaryView textElementBoundaries)
			=> unit switch
			{
				global::Microsoft.UI.Text.TextRangeUnit.Word => GetWordChunks(text, textElementBoundaries),
				global::Microsoft.UI.Text.TextRangeUnit.Sentence => GetSentenceChunks(text),
				global::Microsoft.UI.Text.TextRangeUnit.Paragraph => GetParagraphChunks(text),
				_ => null,
			};

		// Index of the chunk that contains <paramref name="position"/>. Chunks are contiguous starting at
		// 0, so this is the first chunk whose end is past the position; a position at (or past) the end maps
		// to the last chunk.
		internal static int FindChunkIndex(List<(int start, int length)> chunks, int position)
		{
			for (var i = 0; i < chunks.Count; i++)
			{
				var chunk = chunks[i];
				if (position < chunk.start + chunk.length)
				{
					return i;
				}
			}

			return chunks.Count - 1;
		}
	}
}
