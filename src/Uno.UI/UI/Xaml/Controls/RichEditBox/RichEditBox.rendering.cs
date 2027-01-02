#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Microsoft.UI.Xaml.Controls
{
	// Projects the RichEditBox Text Object Model's character-format run model onto the shared
	// DisplayBlock (a TextBlock): every document but math streams its indexed runs through a custom
	// layout, the block stack, with one reusable Run, and math takes the same runs as its styles. The
	// DisplayBlock retains no XAML inlines.
	partial class RichEditBox
	{
		private const double DipsPerPoint = 96d / 72d;
		private const double ScriptFontScale = 0.65;
		private const double SuperscriptOffsetEm = 0.35;
		private const double SubscriptOffsetEm = -0.15;
		private const int MaxRenderFragmentTextLength = 4096;
		private TextBlock? _renderedFragmentOwner;
		private RichTextLayoutSource? _richTextLayoutSource;
		private FontFamily? _mathFontFamily;
		private int _renderedTextLength;
		private long _renderedTextVersion = -1;
		private int _richLayoutCreateCount;
		private long _richLayoutRunVisitCount;

		private readonly record struct RenderFragmentSpec(
			int Start,
			int Length,
			string SourceText,
			CharacterFormatState CharacterFormat,
			ParagraphFormatState ParagraphFormat,
			ParagraphLayoutInfo? ParagraphLayout,
			global::Microsoft.UI.Xaml.TextAlignment? ParagraphAlignment,
			FlowDirection FlowDirection);

		// Test hooks: what the display block shows, as runs (copies of the projection, with every property it sets) and as
		// text. The display block holds no inlines and no text of its own: its layout reads the document.
		internal IReadOnlyList<Run> GetRenderedRunsForTesting()
			=> _textBoxView?.DisplayBlock is { CustomTextLayout: RichTextLayoutSource source } block
				? source.GetRenderedRunsForTesting(block)
				: Array.Empty<Run>();

		internal string GetRenderedTextForTesting()
		{
			var text = new StringBuilder();
			foreach (var run in GetRenderedRunsForTesting())
			{
				text.Append(run.Text);
			}

			return text.ToString();
		}

		// Test hook: the block stack that lays the document out (null for math, or before the first layout).
		internal Documents.BlockStack? BlockStackForTesting => _richTextLayoutSource?.Stack;

		internal Documents.IBlockFeed? CreateBlockFeedForTesting() => _richTextLayoutSource?.CreateFeedForTesting();

		internal int RichLayoutCreateCount => _richLayoutCreateCount;

		internal long RichLayoutRunVisitCount => _richLayoutRunVisitCount;

		internal int RichLayoutRetainedResourceCount => _richTextLayoutSource?.RetainedResourceCount ?? 0;

		internal int RichLayoutCachedParagraphCount => _richTextLayoutSource?.CachedParagraphCount ?? 0;

		internal long RichLayoutShapingOperationCount => _richTextLayoutSource?.ShapingOperationCount ?? 0;

		// Uno-specific: a *uniform* paragraph alignment resolved from the TOM paragraph model and
		// projected onto this RichEditBox's own DisplayBlock. Null when no uniform, non-default alignment
		// applies, in which case the control-level TextAlignment DP drives the block. Read by
		// ITextBoxViewHost.IsTextAlignmentDetectedFromContent so the shared TextBlock honors this override.
		private global::Microsoft.UI.Xaml.TextAlignment? _paragraphAlignmentOverride;

		internal global::Microsoft.UI.Xaml.TextAlignment? ParagraphAlignmentOverride => _paragraphAlignmentOverride;

		private void RenderDocument()
		{
			if (_textBoxView is null)
			{
				return;
			}

			var document = Document;
			var textLength = document.TextLength;
			var runs = document.FormatRuns;
			var paragraphRuns = document.ParagraphRuns;
			var terminalParagraph = document.TerminalParagraphFormat;
			var renderParagraphAlignments = document.HasMixedParagraphAlignments;
			var renderParagraphLayouts = document.HasVisualParagraphFormatting;
			var hasListFormatting = document.HasListParagraphFormatting;
			var renderInvalidation = document.ConsumeRenderInvalidation();
			var block = _textBoxView.DisplayBlock;
			if (!ReferenceEquals(_renderedFragmentOwner, block))
			{
				// A new display block (a new template) shows nothing yet.
				_renderedFragmentOwner = block;
				_renderedTextLength = 0;
			}
			var mathLayout = GetMathLayout(document.StructuredMath);
			// Every document but math is laid out per block, whatever its size: the stack lays out only the blocks an edit
			// touched, so a small document costs what a large one's edit does.
			RichTextLayoutSource? richTextLayoutSource = null;
			if (mathLayout is null)
			{
				richTextLayoutSource = _richTextLayoutSource ??= new RichTextLayoutSource(this);
				richTextLayoutSource.Synchronize(
					document,
					runs,
					paragraphRuns,
					renderParagraphAlignments,
					renderParagraphLayouts,
					hasListFormatting,
					renderInvalidation);
			}
			block.CustomTextLayout = mathLayout ?? richTextLayoutSource!;
			block.FontFamily = document.IsMathMode
				? _mathFontFamily ??= new FontFamily(global::Microsoft.UI.Text.RichEditTextDocument.MathRenderingFontFamilyName)
				: FontFamily;
			block.DefaultTabStop = document.DefaultTabStop * 4f / 3f;
			block.AlignmentIncludesTrailingWhitespace = document.AlignmentIncludesTrailingWhitespace;
			block.IgnoreTrailingCharacterSpacing = document.IgnoreTrailingCharacterSpacing;
			if (renderParagraphLayouts)
			{
				var terminalListState = hasListFormatting
					? richTextLayoutSource?.GetFinalListState()
						?? BuildListMarkerState(document, paragraphRuns)
					: new ParagraphListMarkerState();
				var endingLayout = CreateParagraphLayout(terminalParagraph, terminalListState);
				if (!ParagraphLayoutsEqual(block.EndingParagraphLayout, endingLayout))
				{
					block.EndingParagraphLayout = endingLayout;
				}
			}
			else if (block.EndingParagraphLayout is not null)
			{
				block.EndingParagraphLayout = null;
			}
			block.EndingParagraphAlignment = renderParagraphAlignments
				&& TryMapParagraphAlignment(terminalParagraph.Alignment, out var terminalAlignment)
					? terminalAlignment
					: null;
			if (mathLayout is null)
			{
				_renderedTextLength = textLength;
				block.InvalidateMeasure();
			}
			else
			{
				// Math takes its styles from the fragment specs, projected as the rich layout projects them.
				var projector = _richTextLayoutSource ??= new RichTextLayoutSource(this);
				projector.InvalidateParagraphs();
				((MathTextLayoutSource)mathLayout!).StyleRuns = projector.ProjectStyleRuns(
					block,
					EnumerateRenderFragmentSpecs(document, runs, paragraphRuns, 0, textLength, renderParagraphAlignments, renderParagraphLayouts),
					block.Foreground);
				_renderedTextLength = textLength;
				block.InvalidateMeasure();
			}

			if (!_isComposing
				&& _textBoxView.Extension is { } extension
				&& document.TextVersion != _renderedTextVersion)
			{
				if (_renderedTextVersion >= 0
					&& renderInvalidation is { Full: false } textInvalidation)
				{
					extension.ReplaceText(
						textInvalidation.OldStart,
						textInvalidation.OldEnd - textInvalidation.OldStart,
						document.GetTextInRange(textInvalidation.NewStart, textInvalidation.NewEnd));
				}
				else
				{
					extension.SetText(document.PlainText);
				}
			}

			_renderedTextVersion = document.TextVersion;
			ApplyParagraphAlignment();
		}

		// Projects a uniform paragraph alignment onto the DisplayBlock's block-level fast path. Mixed
		// alignments are carried by individual runs and resolved per visual line by UnicodeText. Setting
		// _paragraphAlignmentOverride makes ITextBoxViewHost.IsTextAlignmentDetectedFromContent report false.
		private void ApplyParagraphAlignment()
		{
			if (_textBoxView is null)
			{
				return;
			}

			var uniform = Document.GetUniformParagraphAlignment();
			if (uniform is { } alignment
				&& alignment != global::Microsoft.UI.Text.ParagraphAlignment.Undefined
				&& alignment != global::Microsoft.UI.Text.ParagraphAlignment.Left
				&& TryMapParagraphAlignment(alignment, out var mapped))
			{
				_paragraphAlignmentOverride = mapped;
				_textBoxView.DisplayBlock.TextAlignment = mapped;
			}
			else if (_paragraphAlignmentOverride is not null)
			{
				// Transition back to the control-level TextAlignment DP.
				_paragraphAlignmentOverride = null;
				_textBoxView.SetTextAlignment();
			}
		}

		private static bool TryMapParagraphAlignment(global::Microsoft.UI.Text.ParagraphAlignment alignment, out global::Microsoft.UI.Xaml.TextAlignment mapped)
		{
			switch (alignment)
			{
				case global::Microsoft.UI.Text.ParagraphAlignment.Left:
					mapped = global::Microsoft.UI.Xaml.TextAlignment.Left;
					return true;
				case global::Microsoft.UI.Text.ParagraphAlignment.Center:
					mapped = global::Microsoft.UI.Xaml.TextAlignment.Center;
					return true;
				case global::Microsoft.UI.Text.ParagraphAlignment.Right:
					mapped = global::Microsoft.UI.Xaml.TextAlignment.Right;
					return true;
				case global::Microsoft.UI.Text.ParagraphAlignment.Justify:
					mapped = global::Microsoft.UI.Xaml.TextAlignment.Justify;
					return true;
				default:
					mapped = global::Microsoft.UI.Xaml.TextAlignment.Left;
					return false;
			}
		}

		private IEnumerable<RenderFragmentSpec> EnumerateRenderFragmentSpecs(
			global::Microsoft.UI.Text.RichEditTextDocument document,
			IndexedRunCollection<FormatRun> runs,
			IndexedRunCollection<ParagraphRun> paragraphRuns,
			int start,
			int end,
			bool renderParagraphAlignments,
			bool renderParagraphLayouts,
			ParagraphListMarkerState? existingListState = null)
		{
			if (start >= end)
			{
				yield break;
			}

			var position = start;
			var characterRuns = runs.GetCursor(document.FindCharacterRunIndexForRender(position));
			var paragraphRunsCursor = paragraphRuns.GetCursor(document.FindParagraphRunIndexForRender(position));
			var paragraphEnd = 0;
			ParagraphLayoutInfo? paragraphLayout = null;
			var listState = existingListState ?? (renderParagraphLayouts && start > 0
				? BuildListMarkerState(
					document,
					paragraphRuns,
					document.GetParagraphStartForRender(start))
				: new ParagraphListMarkerState());
			while (position < end && characterRuns.IsValid && paragraphRunsCursor.IsValid)
			{
				var characterRun = characterRuns.Current;
				var paragraphRun = paragraphRunsCursor.Current;
				var hasList = renderParagraphLayouts
					&& paragraphRun.Format.ListType is not global::Microsoft.UI.Text.MarkerType.None
						and not global::Microsoft.UI.Text.MarkerType.Undefined;
				if (renderParagraphLayouts && (paragraphLayout is null || hasList && position >= paragraphEnd))
				{
					paragraphEnd = hasList ? document.GetParagraphEndForRender(position) : end;
					paragraphLayout = CreateParagraphLayout(paragraphRun.Format, listState);
				}

				var characterRunEnd = characterRuns.End;
				var paragraphRunEnd = paragraphRunsCursor.End;
				var requiresPerParagraphMarker = hasList && paragraphRun.Format.ListLevelIndex > 0;
				var length = GetRenderFragmentLength(
					document,
					position,
					end,
					characterRunEnd,
					paragraphRunEnd,
					requiresPerParagraphMarker ? paragraphEnd : end,
					characterRun.Format.InlineImage is not null);
				if (length <= 0)
				{
					if (position >= characterRunEnd)
					{
						characterRuns.MoveNext();
					}
					if (position >= paragraphRunEnd)
					{
						paragraphRunsCursor.MoveNext();
						paragraphLayout = null;
					}
					continue;
				}

				global::Microsoft.UI.Xaml.TextAlignment? paragraphAlignment = null;
				if (renderParagraphAlignments && TryMapParagraphAlignment(paragraphRun.Format.Alignment, out var mappedAlignment))
				{
					paragraphAlignment = mappedAlignment;
				}
				var flowDirection = renderParagraphLayouts && paragraphRun.Format.RightToLeft
					? FlowDirection.RightToLeft
					: FlowDirection.LeftToRight;
				yield return new RenderFragmentSpec(
					position,
					length,
					document.GetTextInRange(position, position + length),
					characterRun.Format,
					paragraphRun.Format,
					renderParagraphLayouts ? paragraphLayout : null,
					paragraphAlignment,
					flowDirection);

				position += length;
				if (position >= characterRunEnd)
				{
					characterRuns.MoveNext();
				}
				if (position >= paragraphRunEnd)
				{
					paragraphRunsCursor.MoveNext();
					paragraphLayout = null;
				}
			}
		}

		private static int GetRenderFragmentLength(
			global::Microsoft.UI.Text.RichEditTextDocument document,
			int position,
			int end,
			int characterRunEnd,
			int paragraphRunEnd,
			int paragraphEnd,
			bool hasInlineImage)
		{
			var length = Math.Min(
				end - position,
				Math.Min(characterRunEnd - position, paragraphRunEnd - position));
			length = Math.Min(length, MaxRenderFragmentTextLength);
			if (position + length < end
				&& length == MaxRenderFragmentTextLength)
			{
				var candidateEnd = position + length;
				var textElementStart = document.GetTextElementStart(candidateEnd);
				if (textElementStart > position)
				{
					length = textElementStart - position;
				}
				else
				{
					var textElementEnd = document.GetTextElementEnd(candidateEnd);
					var runEnd = Math.Min(end, Math.Min(characterRunEnd, paragraphRunEnd));
					if (textElementEnd <= runEnd)
					{
						length = textElementEnd - position;
					}
				}
			}
			length = Math.Min(length, paragraphEnd - position);
			if (hasInlineImage)
			{
				length = Math.Min(length, 1);
			}
			return length;
		}

		private static int MapOldRenderPosition(
			int position,
			global::Microsoft.UI.Text.RichEditTextDocument.RenderInvalidation invalidation,
			int textLengthDelta,
			bool mapEnd)
		{
			if (invalidation.OldStart == invalidation.OldEnd && position == invalidation.OldStart)
			{
				return mapEnd ? invalidation.NewEnd : invalidation.NewStart;
			}
			if (position <= invalidation.OldStart)
			{
				return position;
			}
			if (position >= invalidation.OldEnd)
			{
				return position + textLengthDelta;
			}
			return mapEnd ? invalidation.NewEnd : invalidation.NewStart;
		}

		private static ParagraphListMarkerState BuildListMarkerState(
			global::Microsoft.UI.Text.RichEditTextDocument document,
			IReadOnlyList<ParagraphRun> paragraphRuns,
			int endExclusive = int.MaxValue)
		{
			var state = new ParagraphListMarkerState();
			var paragraphRunIndex = 0;
			var paragraphRunOffset = 0;
			var end = Math.Min(document.TextLength, endExclusive);
			for (var position = 0; position < end;)
			{
				while (paragraphRunIndex < paragraphRuns.Count && paragraphRunOffset >= paragraphRuns[paragraphRunIndex].Length)
				{
					paragraphRunOffset -= paragraphRuns[paragraphRunIndex].Length;
					paragraphRunIndex++;
				}
				if (paragraphRunIndex >= paragraphRuns.Count)
				{
					break;
				}

				_ = CreateParagraphLayout(paragraphRuns[paragraphRunIndex].Format, state);
				var paragraphEnd = document.GetParagraphEndForRender(position);
				paragraphRunOffset += paragraphEnd - position;
				position = paragraphEnd;
			}

			return state;
		}

		private static ParagraphLayoutInfo CreateParagraphLayout(ParagraphFormatState format, ParagraphListMarkerState listState)
		{
			var marker = ParagraphListMarker.GetNext(format, listState, out var hasList);

			var lineSpacing = format.LineSpacingRule is global::Microsoft.UI.Text.LineSpacingRule.AtLeast or global::Microsoft.UI.Text.LineSpacingRule.Exactly
				? format.LineSpacing * (float)DipsPerPoint
				: format.LineSpacing;
			var tabs = format.Tabs.Count == 0
				? Array.Empty<ParagraphTabLayoutInfo>()
				: new ParagraphTabLayoutInfo[format.Tabs.Count];
			for (var i = 0; i < tabs.Length; i++)
			{
				var tab = format.Tabs[i];
				tabs[i] = new ParagraphTabLayoutInfo(
					tab.Position * (float)DipsPerPoint,
					tab.Alignment,
					tab.Leader);
			}
			return new ParagraphLayoutInfo
			{
				LeftIndent = format.LeftIndent * (float)DipsPerPoint,
				RightIndent = format.RightIndent * (float)DipsPerPoint,
				FirstLineIndent = format.FirstLineIndent * (float)DipsPerPoint,
				SpaceBefore = Math.Max(0, format.SpaceBefore * (float)DipsPerPoint),
				SpaceAfter = Math.Max(0, format.SpaceAfter * (float)DipsPerPoint),
				LineSpacingRule = format.LineSpacingRule,
				LineSpacing = lineSpacing,
				RightToLeft = format.RightToLeft,
				IsList = hasList,
				MarkerText = marker,
				ListTab = Math.Max(0, format.ListTab * (float)DipsPerPoint),
				MarkerAlignment = format.ListAlignment == global::Microsoft.UI.Text.MarkerAlignment.Undefined
					? global::Microsoft.UI.Text.MarkerAlignment.Right
					: format.ListAlignment,
				Tabs = tabs,
			};
		}

		private static bool ParagraphLayoutsEqual(ParagraphLayoutInfo? left, ParagraphLayoutInfo? right)
		{
			if (ReferenceEquals(left, right))
			{
				return true;
			}
			if (left is null || right is null
				|| left.LeftIndent != right.LeftIndent
				|| left.RightIndent != right.RightIndent
				|| left.FirstLineIndent != right.FirstLineIndent
				|| left.SpaceBefore != right.SpaceBefore
				|| left.SpaceAfter != right.SpaceAfter
				|| left.LineSpacingRule != right.LineSpacingRule
				|| left.LineSpacing != right.LineSpacing
				|| left.RightToLeft != right.RightToLeft
				|| left.IsList != right.IsList
				|| !string.Equals(left.MarkerText, right.MarkerText, StringComparison.Ordinal)
				|| left.ListTab != right.ListTab
				|| left.MarkerAlignment != right.MarkerAlignment
				|| left.Tabs.Length != right.Tabs.Length)
			{
				return false;
			}

			for (var i = 0; i < left.Tabs.Length; i++)
			{
				if (left.Tabs[i] != right.Tabs[i])
				{
					return false;
				}
			}

			return true;
		}

		internal static string? FormatListMarker(
			global::Microsoft.UI.Text.MarkerType type,
			global::Microsoft.UI.Text.MarkerStyle style,
			int number)
		{
			if (style == global::Microsoft.UI.Text.MarkerStyle.NoNumber)
			{
				return null;
			}

			var value = type switch
			{
				global::Microsoft.UI.Text.MarkerType.Bullet => "•",
				global::Microsoft.UI.Text.MarkerType.Arabic => number.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
				global::Microsoft.UI.Text.MarkerType.LowercaseEnglishLetter => ToLetters(number, upper: false),
				global::Microsoft.UI.Text.MarkerType.UppercaseEnglishLetter => ToLetters(number, upper: true),
				global::Microsoft.UI.Text.MarkerType.LowercaseRoman => ToRoman(number).ToLowerInvariant(),
				global::Microsoft.UI.Text.MarkerType.UppercaseRoman => ToRoman(number),
				global::Microsoft.UI.Text.MarkerType.UnicodeSequence when IsValidListMarkerUnicodeScalar(number) => char.ConvertFromUtf32(number),
				global::Microsoft.UI.Text.MarkerType.CircledNumber => ToCircledNumber(number, black: false),
				global::Microsoft.UI.Text.MarkerType.BlackCircleWingding => ToWingdingCircledNumber(number, black: true),
				global::Microsoft.UI.Text.MarkerType.WhiteCircleWingding => ToWingdingCircledNumber(number, black: false),
				global::Microsoft.UI.Text.MarkerType.ArabicWide => ToLocalizedDigits(number, '０'),
				global::Microsoft.UI.Text.MarkerType.SimplifiedChinese => ToChineseNumber(number, useTens: true),
				global::Microsoft.UI.Text.MarkerType.TraditionalChinese => number is >= 10 and <= 19 ? ToChineseNumber(number, useTens: true) : ToChineseNumber(number, useTens: false),
				global::Microsoft.UI.Text.MarkerType.JapanSimplifiedChinese => ToChineseNumber(number, useTens: false),
				global::Microsoft.UI.Text.MarkerType.JapanKorea => ToChineseNumber(number, useTens: false),
				global::Microsoft.UI.Text.MarkerType.ArabicDictionary => ToAlphabetic(number, "أبتثجحخدذرزسشصضطظعغفقكلمنهوي"),
				global::Microsoft.UI.Text.MarkerType.ArabicAbjad => ToAlphabetic(number, "أبجدهوزحطيكلمنسعفصقرشتثخذضظغ"),
				global::Microsoft.UI.Text.MarkerType.Hebrew => ToAlphabetic(number, "אבגדהוזחטיכלמנסעפצקרשת"),
				global::Microsoft.UI.Text.MarkerType.ThaiAlphabetic => ToAlphabetic(number, "กขคงจฉชซญฎฏฐฑฒณดตถทธนบปผฝพฟภมยรลวศษสหฬอฮ"),
				global::Microsoft.UI.Text.MarkerType.ThaiNumeric => ToLocalizedDigits(number, '๐'),
				global::Microsoft.UI.Text.MarkerType.DevanagariVowel => ToAlphabetic(number, "अआइईउऊऋॠऌॡएऐओऔ"),
				global::Microsoft.UI.Text.MarkerType.DevanagariConsonant => ToAlphabetic(number, "कखगघङचछजझञटठडढणतथदधनपफबभमयरलवशषसह"),
				global::Microsoft.UI.Text.MarkerType.DevanagariNumeric => ToLocalizedDigits(number, '०'),
				_ => string.Empty,
			};
			if (type == global::Microsoft.UI.Text.MarkerType.Bullet || value.Length == 0)
			{
				return value;
			}

			return style switch
			{
				global::Microsoft.UI.Text.MarkerStyle.Parenthesis => value + ")",
				global::Microsoft.UI.Text.MarkerStyle.Parentheses => "(" + value + ")",
				global::Microsoft.UI.Text.MarkerStyle.Plain => value,
				global::Microsoft.UI.Text.MarkerStyle.Minus => value + "-",
				_ => value + (type == global::Microsoft.UI.Text.MarkerType.JapanSimplifiedChinese ? "．" : "."),
			};
		}

		internal static bool IsValidListMarkerUnicodeScalar(int value)
			=> value is >= 0 and <= 0x10ffff && value is not >= 0xd800 and <= 0xdfff;

		private static string ToLocalizedDigits(int number, char zero)
		{
			var invariant = Math.Max(0, number).ToString(global::System.Globalization.CultureInfo.InvariantCulture);
			var builder = new StringBuilder(invariant.Length);
			foreach (var digit in invariant)
			{
				builder.Append((char)(zero + digit - '0'));
			}
			return builder.ToString();
		}

		private static string ToAlphabetic(int number, string alphabet)
		{
			number = Math.Max(1, number);
			var builder = new StringBuilder();
			while (number > 0)
			{
				number--;
				builder.Insert(0, alphabet[number % alphabet.Length]);
				number /= alphabet.Length;
			}
			return builder.ToString();
		}

		private static string ToCircledNumber(int number, bool black)
		{
			if (number == 0)
			{
				return black ? "⓿" : "⓪";
			}
			if (black && number is >= 1 and <= 10)
			{
				return char.ConvertFromUtf32(0x2776 + number - 1);
			}
			if (number is >= 1 and <= 20)
			{
				return char.ConvertFromUtf32(0x2460 + number - 1);
			}
			return number.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
		}

		private static string ToWingdingCircledNumber(int number, bool black)
		{
			if (number is >= 1 and <= 10)
			{
				return char.ConvertFromUtf32((black ? 0x278a : 0x2780) + number - 1);
			}
			return ToCircledNumber(number, black);
		}

		private static string ToChineseNumber(int number, bool useTens)
		{
			if (number <= 0 || number >= 100 || !useTens)
			{
				var digits = Math.Max(0, number).ToString(global::System.Globalization.CultureInfo.InvariantCulture);
				var builder = new StringBuilder(digits.Length);
				foreach (var digit in digits)
				{
					builder.Append("〇一二三四五六七八九"[digit - '0']);
				}
				return builder.ToString();
			}

			if (number < 10)
			{
				return "一二三四五六七八九"[number - 1].ToString();
			}

			var tens = number / 10;
			var ones = number % 10;
			return (tens == 1 ? string.Empty : "一二三四五六七八九"[tens - 1].ToString())
				+ "十"
				+ (ones == 0 ? string.Empty : "一二三四五六七八九"[ones - 1].ToString());
		}

		private static string ToLetters(int number, bool upper)
		{
			var builder = new StringBuilder();
			number = Math.Max(1, number);
			while (number > 0)
			{
				number--;
				builder.Insert(0, (char)((upper ? 'A' : 'a') + number % 26));
				number /= 26;
			}
			return builder.ToString();
		}

		private static string ToRoman(int number)
		{
			if (number is < 1 or > 3999)
			{
				return number.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
			}
			var values = new (int value, string text)[]
			{
				(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
				(50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
			};
			var builder = new StringBuilder();
			foreach (var (value, text) in values)
			{
				while (number >= value)
				{
					builder.Append(text);
					number -= value;
				}
			}
			return builder.ToString();
		}

		private static string ToUpperPreservingUtf16Length(string text, string languageTag)
		{
			CultureInfo culture;
			var isTurkic = languageTag.Equals("tr", StringComparison.OrdinalIgnoreCase)
				|| languageTag.StartsWith("tr-", StringComparison.OrdinalIgnoreCase)
				|| languageTag.Equals("az", StringComparison.OrdinalIgnoreCase)
				|| languageTag.StartsWith("az-", StringComparison.OrdinalIgnoreCase);
			if (string.IsNullOrEmpty(languageTag))
			{
				culture = CultureInfo.InvariantCulture;
			}
			else
			{
				try
				{
					culture = CultureInfo.GetCultureInfo(languageTag);
				}
				catch (CultureNotFoundException)
				{
					culture = CultureInfo.InvariantCulture;
				}
			}

			char[]? transformed = null;
			// TOM positions are UTF-16 offsets. Per-code-unit casing deliberately avoids expansions
			// such as "ß" -> "SS", which would invalidate selection and hit-testing indices.
			for (var i = 0; i < text.Length; i++)
			{
				var upper = isTurkic
					? text[i] switch
					{
						'i' => '\u0130',
						'\u0131' => 'I',
						_ => char.ToUpper(text[i], culture),
					}
					: char.ToUpper(text[i], culture);
				if (upper != text[i])
				{
					transformed ??= text.ToCharArray();
					transformed[i] = upper;
				}
			}

			return transformed is null ? text : new string(transformed);
		}

	}
}
