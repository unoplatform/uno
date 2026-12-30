#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.Buffers;
using Uno.UI;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Documents;

internal readonly partial struct UnicodeText
{
	/// <summary>
	/// The part of a text layout that doesn't depend on the available size: the text and its runs, fonts, bidi levels,
	/// shaped glyphs and clusters. A layout keeps the one it was made from, so that the next layout at another size only
	/// breaks the lines again.
	/// </summary>
	/// <remarks>Read-only once created: each layout copies the clusters, and shares everything else.</remarks>
	private sealed class ShapedText
	{
		// What Create read, compared on reuse: a false miss only shapes again, a false hit would draw stale glyphs.
		// Null when the result can't be reused (see IsReusable).
		private readonly InlineState[]? _inlineStates;
		private readonly FlowDirection _flowDirection;
		// Whether each paragraph takes its base direction from its runs (a RichEditBox's right-to-left flags).
		private readonly bool _paragraphDirectionFromRuns;
		// The paragraph direction the layout gives (TextReadingOrder): null detects it from the text. A bool? fits the
		// object's padding, where a FlowDirection? would grow every label's shaping by 8 bytes.
		private readonly bool? _paragraphRightToLeft;
		// ICU's line and word boundaries depend on the UI culture, and font fallback tries the symbols font first.
		private readonly string _cultureName;
		private readonly string _symbolsFont;
		private readonly bool _allAscii;
		private readonly Cluster[]? _clusters;
		private List<int>? _lineOpportunityBreaks;
		private List<int>? _singleLineBreaks;
		private bool? _isAsciiWithoutLineBreaks;
		// Whether the layout asked for one direction for the whole text, and the one read when ICU would detect several.
		private readonly OneDirection _oneDirection;
		// The direction of the content's first strong character, once read (see TextRightToLeft).
		private bool? _textRightToLeft;

		internal readonly string Text;
		internal readonly List<(int start, int end, Hyperlink hyperlink)> HyperlinkRanges;
		internal readonly List<RunBreak> RunBreaks;
		internal readonly Dictionary<int, InlineObjectInfo>? InlineObjects;
		internal readonly List<(int end, TextAlignment alignment)>? ParagraphAlignments;
		internal readonly List<(int end, ParagraphLayoutInfo layout)>? ParagraphLayouts;
		internal readonly bool HasBaselineOffsets;
		// The hard line breaks, a lower bound of the line count that sizes a layout's line list.
		internal readonly int HardLineBreaks;
		// ASCII in a left-to-right paragraph of left-to-right runs: a single left-to-right bidi run, without ICU.
		internal readonly bool TrivialLtr;
		internal readonly bool Rtl;
		internal readonly List<(int end, FlowDirection direction)> BidiBreaks;
		// The alignment a layout with no explicit alignment takes from the text: the start edge of the first logical bidi
		// run, relative to the flow direction.
		internal readonly TextAlignment AlignmentFromText;
		internal readonly List<Glyph> Glyphs;
		internal readonly StrongBox<List<int>?> WordBoundaries = new();

		/// <summary>Whether a later layout can reuse this; text shaped once, or shaped while a font it needs loads, can't.</summary>
		internal bool IsReusable => _inlineStates is not null;

		/// <summary>The paragraph level ICU gets: the layout's, the one read for the whole text, or null to detect.</summary>
		internal FlowDirection? BiDiParagraphDirection => _paragraphRightToLeft is { } rightToLeft
			? rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
			: _oneDirection switch
			{
				OneDirection.LeftToRight => FlowDirection.LeftToRight,
				OneDirection.RightToLeft => FlowDirection.RightToLeft,
				_ => null,
			};

		/// <summary>Whether one direction was read for text where ICU could detect another.</summary>
		internal bool DirectionReadOnce => _oneDirection is OneDirection.LeftToRight or OneDirection.RightToLeft;

		/// <summary>The direction of the content's first strong character, the marks of the app's explicit runs included.</summary>
		internal bool TextRightToLeft => _textRightToLeft ??= ReadContentRightToLeft(Text, RunBreaks, _flowDirection, _allAscii);

		private enum OneDirection : byte
		{
			No,
			Asked,
			LeftToRight,
			RightToLeft,
		}

		private ShapedText(
			InlineState[]? inlineStates,
			FlowDirection flowDirection,
			bool paragraphDirectionFromRuns,
			FlowDirection? paragraphDirection,
			string cultureName,
			string symbolsFont,
			bool allAscii,
			OneDirection oneDirection,
			bool? textRightToLeft,
			Cluster[]? clusters,
			string text,
			List<(int start, int end, Hyperlink hyperlink)> hyperlinkRanges,
			List<RunBreak> runBreaks,
			Dictionary<int, InlineObjectInfo>? inlineObjects,
			List<(int end, TextAlignment alignment)>? paragraphAlignments,
			List<(int end, ParagraphLayoutInfo layout)>? paragraphLayouts,
			bool hasBaselineOffsets,
			int hardLineBreaks,
			bool trivialLtr,
			bool rtl,
			List<(int end, FlowDirection direction)> bidiBreaks,
			TextAlignment alignmentFromText,
			List<Glyph> glyphs)
		{
			_inlineStates = inlineStates;
			_flowDirection = flowDirection;
			_paragraphDirectionFromRuns = paragraphDirectionFromRuns;
			_paragraphRightToLeft = IsRightToLeft(paragraphDirection);
			_cultureName = cultureName;
			_symbolsFont = symbolsFont;
			_allAscii = allAscii;
			_oneDirection = oneDirection;
			_textRightToLeft = textRightToLeft;
			_clusters = clusters;
			Text = text;
			HyperlinkRanges = hyperlinkRanges;
			RunBreaks = runBreaks;
			InlineObjects = inlineObjects;
			ParagraphAlignments = paragraphAlignments;
			ParagraphLayouts = paragraphLayouts;
			HasBaselineOffsets = hasBaselineOffsets;
			HardLineBreaks = hardLineBreaks;
			TrivialLtr = trivialLtr;
			Rtl = rtl;
			BidiBreaks = bidiBreaks;
			AlignmentFromText = alignmentFromText;
			Glyphs = glyphs;
		}

		/// <summary>
		/// What a fresh shaping hands to the layout that asked for it, so that layout doesn't build them again: the open
		/// paragraph bidi (default for <see cref="TrivialLtr"/> text), which the layout disposes, and the clusters as a list
		/// it may change.
		/// </summary>
		internal readonly record struct FreshShaping(ParagraphBiDi BiDi, LinkedList<Cluster> Clusters);

		/// <summary>
		/// Returns <paramref name="previous"/> if it was shaped from the same inputs, otherwise shapes the text again.
		/// <paramref name="fresh"/> is set after shaping text that isn't empty, and the caller owns it.
		/// </summary>
		internal static ShapedText GetOrCreate(
			ShapedText? previous,
			Inline[] inlines,
			FlowDirection flowDirection,
			bool paragraphDirectionFromRuns,
			FlowDirection? paragraphDirection,
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			bool detectDirectionOnce,
			out FreshShaping? fresh)
		{
			if (previous is not null && previous.Matches(inlines, flowDirection, paragraphDirectionFromRuns, paragraphDirection, detectDirectionOnce))
			{
				fresh = null;
				return previous;
			}

			return Create(inlines, inlines.Length, flowDirection, paragraphDirectionFromRuns, paragraphDirection, fontListener, shapingCache, detectDirectionOnce, inlineContainers: null, resumeIndex: 0, out fresh);
		}

		/// <summary>Shapes text that won't be reused (the inlines may be streamed).</summary>
		internal static ShapedText CreateOnce(
			IEnumerable<Inline> inlines,
			FlowDirection flowDirection,
			bool paragraphDirectionFromRuns,
			FlowDirection? paragraphDirection,
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			bool detectDirectionOnce,
			Func<InlineUIContainer, InlineObjectInfo?>? inlineContainers,
			int resumeIndex,
			out FreshShaping? fresh)
			=> Create(inlines, reusableInlineCount: -1, flowDirection, paragraphDirectionFromRuns, paragraphDirection, fontListener, shapingCache, detectDirectionOnce, inlineContainers, resumeIndex, out fresh);

		// Sized at the first run break: a text without any allocates nothing.
		private static void SizeRunBreaks(List<RunBreak> runBreaks, int inlineCount)
		{
			if (runBreaks.Capacity == 0)
			{
				runBreaks.Capacity = inlineCount;
			}
		}

		/// <summary>A copy of the clusters, for a layout to break into lines.</summary>
		internal LinkedList<Cluster> CopyClusters()
			=> new(_clusters ?? throw new InvalidOperationException("Text shaped once has no clusters to copy."));

		internal List<int> GetLineOpportunityBreaks(TextWrapping textWrapping, TextTrimming textTrimming)
		{
			// NoWrap ASCII text without mandatory breaks never consults intermediate line-break opportunities
			// (no wrapping decisions, single line), so the ICU pass is skipped. Word trimming picks its ellipsis
			// position from the same list, so it still needs the real boundaries.
			if (_allAscii
				&& textWrapping is TextWrapping.NoWrap
				&& textTrimming is not TextTrimming.WordEllipsis
				&& (_isAsciiWithoutLineBreaks ??= IsAsciiWithoutLineBreaks(Text)))
			{
				return _singleLineBreaks ??= [Text.Length];
			}

			if (_lineOpportunityBreaks is null)
			{
				// Line breaking is a document-level operation: computed per inline, a word whose formatting
				// changes midway would get a break opportunity there.
				var breaks = new List<int>();
				AppendBoundaries(/* Line */ 2, Text, 0, breaks);
				_lineOpportunityBreaks = breaks;
			}

			return _lineOpportunityBreaks;
		}

		private static bool? IsRightToLeft(FlowDirection? direction) => direction is { } d ? d is FlowDirection.RightToLeft : null;

		private bool Matches(Inline[] inlines, FlowDirection flowDirection, bool paragraphDirectionFromRuns, FlowDirection? paragraphDirection, bool detectDirectionOnce)
		{
			if (_inlineStates is null
				|| _flowDirection != flowDirection
				|| _paragraphDirectionFromRuns != paragraphDirectionFromRuns
				|| _paragraphRightToLeft != IsRightToLeft(paragraphDirection)
				|| (_oneDirection is not OneDirection.No) != detectDirectionOnce
				|| inlines.Length != _inlineStates.Length
				|| !string.Equals(_cultureName, CultureInfo.CurrentUICulture.Name, StringComparison.Ordinal)
				|| !string.Equals(_symbolsFont, FeatureConfiguration.Font.SymbolsFont, StringComparison.Ordinal))
			{
				return false;
			}

			for (var i = 0; i < inlines.Length; i++)
			{
				if (InlineState.Read(inlines[i], flowDirection) != _inlineStates[i])
				{
					return false;
				}
			}

			return true;
		}

		/// <param name="reusableInlineCount">The number of inlines, to keep what was read from them; -1 not to.</param>
		/// <param name="inlineContainers">Measures each InlineUIContainer, held as a placeholder; null to skip them.</param>
		/// <param name="resumeIndex">An InlineUIContainer before it was laid out by a previous layout, and isn't measured.</param>
		private static ShapedText Create(
			IEnumerable<Inline> inlines,
			int reusableInlineCount,
			FlowDirection flowDirection,
			bool paragraphDirectionFromRuns,
			FlowDirection? paragraphDirection,
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			bool detectDirectionOnce,
			Func<InlineUIContainer, InlineObjectInfo?>? inlineContainers,
			int resumeIndex,
			out FreshShaping? fresh)
		{
			fresh = null;
			var cultureName = CultureInfo.CurrentUICulture.Name;
			var symbolsFont = FeatureConfiguration.Font.SymbolsFont;
			var inlineStates = reusableInlineCount >= 0 ? new InlineState[reusableInlineCount] : null;
			// Only a text of several inlines is built: a single run's text is used as is, so it is never copied.
			StringBuilder? stringBuilder = null;
			string? pendingText = null;
			var textLength = 0;
			var hardLineBreaks = 0;
			var hyperlinkRanges = new List<(int start, int end, Hyperlink hyperlink)>();
			// One run break per inline with text; at least as many script and font breaks, often more (fallback, scripts).
			var inlineCount = reusableInlineCount;
			if (inlineCount < 0)
			{
				inlineCount = global::System.Linq.Enumerable.TryGetNonEnumeratedCount(inlines, out var knownCount) ? knownCount : 0;
			}
			var runBreaks = new List<RunBreak>();
			var scriptBreaks = new List<int>(inlineCount > 4 ? inlineCount : 0);
			var fontBreaks = new List<(int end, FontDetails fontDetails)>(inlineCount > 4 ? inlineCount : 0);
			var allAscii = true;
			var allRunsLtr = true;
			string? singleInlineText = null;
			var nonEmptyInlines = 0;
			Dictionary<int, InlineObjectInfo>? inlineObjects = null;
			List<(int end, TextAlignment alignment)>? paragraphAlignments = null;
			List<(int end, ParagraphLayoutInfo layout)>? paragraphLayouts = null;
			var hasBaselineOffsets = false;
			// Shaping that took a stand-in for a font still loading is redone once that font loads.
			var fontPending = false;
			// Where the text has the mark of the first run without text, which has no run break; -1 when there is none.
			var emptyRunMark = -1;

			var inlineIndex = 0;
			foreach (var inline in inlines)
			{
				var state = InlineState.Read(inline, flowDirection);
				if (inlineStates is not null)
				{
					inlineStates[inlineIndex] = state;
				}
				inlineIndex++;

				var inlineText = state.Text;
				if (string.IsNullOrEmpty(inlineText))
				{
					if (state.DirectionMark && emptyRunMark < 0)
					{
						emptyRunMark = textLength;
					}

					// An InlineUIContainer has no text, so it is checked here, off the path every run of text takes.
					if (inlineContainers is not null && inline is InlineUIContainer container)
					{
						singleInlineText = ++nonEmptyInlines == 1 ? ObjectReplacementCharacter : null;
						allAscii = false;
						allRunsLtr &= flowDirection is FlowDirection.LeftToRight;
						stringBuilder ??= new StringBuilder();
						if (pendingText is not null)
						{
							stringBuilder.Append(pendingText);
							pendingText = null;
						}
						SizeRunBreaks(runBreaks, inlineCount);
						inlineObjects = AppendInlineContainer(container, inlineContainers, resumeIndex, flowDirection, stringBuilder, inlineObjects, scriptBreaks, fontBreaks, runBreaks);
						textLength = stringBuilder.Length;
					}
					continue;
				}

				singleInlineText = ++nonEmptyInlines == 1 ? inlineText : null;
				var inlineStart = textLength;
				if (stringBuilder is null && pendingText is null)
				{
					pendingText = inlineText;
				}
				else
				{
					stringBuilder ??= new StringBuilder(textLength + inlineText.Length);
					if (pendingText is not null)
					{
						stringBuilder.Append(pendingText);
						pendingText = null;
					}
					// A CR that ends one inline and an LF that starts the next are two line breaks, as on WinUI, but ICU and
					// the break helpers read any CR LF as one. The layout text takes the CRs that end here as LFs, which
					// break the same; all of them, as an LF would pair with a CR before it.
					if (inlineText[0] == '\n' && stringBuilder[^1] == '\r')
					{
						for (var i = stringBuilder.Length - 1; i >= 0 && stringBuilder[i] == '\r'; i--)
						{
							stringBuilder[i] = '\n';
						}
					}
					stringBuilder.Append(inlineText);
				}
				textLength += inlineText.Length;
				if (state.InlineObject is { } inlineObject)
				{
					(inlineObjects ??= new())[inlineStart] = inlineObject;
				}
				if (state.ParagraphAlignment is { } paragraphAlignment)
				{
					(paragraphAlignments ??= new()).Add((inlineStart + inlineText.Length, paragraphAlignment));
				}
				if (state.ParagraphLayout is { } paragraphLayout)
				{
					(paragraphLayouts ??= new()).Add((inlineStart + inlineText.Length, paragraphLayout));
				}

				var currentFontDetails = state.FontInfo;
				int currentScript = 0;
				for (int i = 0, codepointLength; i < inlineText.Length; i += codepointLength)
				{
					FontDetails newFontDetails;
					var codepoint = ReadCodepoint(inlineText, i, out codepointLength);

					// ASCII shortcut: the whole ASCII range is Latin letters (USCRIPT_LATIN=25) or Script=Common (0),
					// so the per-character ICU P/Invoke — a dominant cost of re-laying-out short labels — is skippable.
					int newScript;
					if (codepoint < 0x80)
					{
						newScript = char.IsAsciiLetter((char)codepoint) ? 25 : 0;
						if (codepoint == '\r' || codepoint == '\n' && (i == 0 || inlineText[i - 1] != '\r'))
						{
							hardLineBreaks++;
						}
					}
					else
					{
						allAscii = false;
						newScript = ICU.GetMethod<ICU.uscript_getScript>()(codepoint, out var errorCode);
						ICU.CheckErrorCode<ICU.uscript_getScript>(errorCode);
					}

					if (newScript != currentScript)
					{
						currentScript = newScript;
						if (i != 0)
						{
							scriptBreaks.Add(inlineStart + i);
						}
					}

					if (!state.FontInfo.FontHandle.ContainsGlyph(codepoint))
					{
						// A character several scripts share (Common or Inherited, e.g. tatweel, the Arabic comma, combining
						// marks) stays in the run's fallback font: a font change mid-word splits the shaping run and breaks
						// joining. A letter of its own script still gets the fallback for that script.
						if (IsDefaultIgnorable(codepoint)
							|| (newScript is UScriptCommon or UScriptInherited
								&& currentFontDetails != state.FontInfo
								&& currentFontDetails.FontHandle.ContainsGlyph(codepoint)))
						{
							newFontDetails = currentFontDetails;
						}
						else
						{
							newFontDetails = GetFallbackFont(codepoint, (float)state.FontSize, state.FontWeight, state.FontStretch, state.FontStyle, fontListener, out var pending) ?? state.FontInfo;
							fontPending |= pending;
						}
					}
					else
					{
						newFontDetails = state.FontInfo;
					}

					if (newFontDetails != currentFontDetails)
					{
						if (i != 0)
						{
							fontBreaks.Add((inlineStart + i, currentFontDetails));
						}
						currentFontDetails = newFontDetails;
					}
				}

				scriptBreaks.Add(inlineStart + inlineText.Length);
				allRunsLtr &= state.Direction is FlowDirection.LeftToRight;
				hasBaselineOffsets |= state.Rich?.BaselineOffset is not (null or 0);
				SizeRunBreaks(runBreaks, inlineCount);
				runBreaks.Add(new RunBreak(
					inlineStart + inlineText.Length,
					state.Foreground,
					state.Direction,
					state.DirectionMark,
					state.Decorations,
					state.CharacterSpacing,
					state.Rich,
					state.FontInfo));
				fontBreaks.Add((inlineStart + inlineText.Length, currentFontDetails));

				if (state.Hyperlink is { } hyperLink)
				{
					hyperlinkRanges.Add((inlineStart, inlineStart + inlineText.Length, hyperLink));
				}
			}

			var text = singleInlineText ?? stringBuilder?.ToString() ?? "";
			var trivialLtr = allAscii && allRunsLtr && (flowDirection is FlowDirection.LeftToRight || paragraphDirectionFromRuns) && paragraphLayouts is null && paragraphDirection is null or FlowDirection.LeftToRight;
			// Trivial left-to-right text is one bidi run.
			var bidiBreaks = new List<(int end, FlowDirection direction)>(trivialLtr && text.Length > 0 ? 1 : 0);
			var glyphs = new List<Glyph>(text.Length);
			if (text.Length == 0)
			{
				return new ShapedText(
					inlineStates, flowDirection, paragraphDirectionFromRuns, paragraphDirection, cultureName, symbolsFont, allAscii, detectDirectionOnce ? OneDirection.Asked : OneDirection.No, null, [], text, hyperlinkRanges, runBreaks, inlineObjects, paragraphAlignments, paragraphLayouts, hasBaselineOffsets, hardLineBreaks,
					trivialLtr, flowDirection is FlowDirection.RightToLeft, bidiBreaks, TextAlignment.Left, glyphs);
			}

			var oneDirection = detectDirectionOnce ? OneDirection.Asked : OneDirection.No;
			var biDiDirection = paragraphDirection;
			// Read here when a run without text has a mark, so that a later layout needn't know where it is.
			bool? textRightToLeft = emptyRunMark < 0 ? null : ReadContentRightToLeft(text, runBreaks, flowDirection, allAscii, emptyRunMark);
			if (detectDirectionOnce && paragraphDirection is null && !trivialLtr
				&& (textRightToLeft is not null || text.AsSpan().IndexOfAny(BidiParagraphSeparators) >= 0))
			{
				// ICU would detect a level per paragraph, past U+001C-U+001E (see ParagraphBiDi.Create), and without the mark of a
				// run without text: one is read for the whole text instead (never for an LTR ASCII label).
				textRightToLeft ??= ReadContentRightToLeft(text, runBreaks, flowDirection, allAscii);
				oneDirection = textRightToLeft.Value ? OneDirection.RightToLeft : OneDirection.LeftToRight;
				biDiDirection = textRightToLeft.Value ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			}

			bool rtl;
			TextAlignment? alignmentFromText = null;
			// The paragraph bidi is handed to the layout that caused this shaping, for its per-line reordering.
			var paragraphBiDi = default(ParagraphBiDi);
			var handedOver = false;
			try
			{
				if (trivialLtr)
				{
					// ASCII has no RTL characters, so with an LTR paragraph and LTR runs the BiDi outcome is a single
					// LTR run — skip the ICU BiDi pass entirely (a real cost when short labels re-layout every frame).
					rtl = false;
					bidiBreaks.Add((text.Length, FlowDirection.LeftToRight));
					alignmentFromText = TextAlignment.Left;
				}
				else
				{
					paragraphBiDi = ParagraphBiDi.Create(text, runBreaks, flowDirection, paragraphDirectionFromRuns, biDiDirection, inlineContainers is null ? null : inlineObjects);
					var bidi = paragraphBiDi.Handle;
					var runCount = ICU.GetMethod<ICU.ubidi_countRuns>()(bidi, out var countRunsErrorCode);
					ICU.CheckErrorCode<ICU.ubidi_countRuns>(countRunsErrorCode);
					rtl = ICU.GetMethod<ICU.ubidi_getParaLevel>()(bidi) is UBIDI_RTL;
					for (var bidiRunIndex = 0; bidiRunIndex < runCount; bidiRunIndex++)
					{
						var level = ICU.GetMethod<ICU.ubidi_getVisualRun>()(bidi, bidiRunIndex, out var logicalStart, out var length);
						CI.Assert(level is UBIDI_LTR or UBIDI_RTL);
						if (paragraphBiDi.TextToBidi is { } textToBidi)
						{
							var start = ToTextIndex(textToBidi, text.Length, logicalStart);
							(logicalStart, length) = (start, ToTextIndex(textToBidi, text.Length, logicalStart + length) - start);
							if (length == 0)
							{
								continue; // only embedding characters of ours
							}
						}
						bidiBreaks.Add((logicalStart + length, level is UBIDI_RTL ? FlowDirection.RightToLeft : FlowDirection.LeftToRight));

						if (alignmentFromText is null && logicalStart == 0)
						{
							// The content's start edge, expressed relative to the element's flow direction.
							alignmentFromText = (level is UBIDI_RTL) != (flowDirection is FlowDirection.RightToLeft) ? TextAlignment.Right : TextAlignment.Left;
						}
					}
					SortInTextOrder(bidiBreaks);
				}

				EndShapingRunsAtHardBreaks(text, allAscii, scriptBreaks);

				var clusterBreaks = new LinkedList<Cluster>();
				foreach (var shapingRun in new ShapingRunEnumerator(runBreaks, scriptBreaks, bidiBreaks, fontBreaks))
				{
					var direction = shapingRun.direction is FlowDirection.RightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight;
					var runText = text.AsSpan(shapingRun.start, shapingRun.end - shapingRun.start);
					ref readonly var run = ref CollectionsMarshal.AsSpan(runBreaks)[shapingRun.runIndex];
					var shapingOptions = GetShapingOptions(shapingRun.fontDetails, run.kerningThreshold, run.languageTag, run.textScript, run.smallCaps);
					GlyphRun glyphRun;
					if (shapingCache is null)
					{
						glyphRun = shapingRun.fontDetails.FontHandle.Shape(runText, direction, shapingOptions);
					}
					else
					{
						var cacheKey = new ShapingCacheKey(GetOrdinalHash(runText), runText.Length, shapingRun.fontDetails, direction, shapingOptions);
						if (!shapingCache.TryGet(runText, cacheKey, out glyphRun))
						{
							glyphRun = shapingRun.fontDetails.FontHandle.Shape(runText, direction, shapingOptions);
							shapingCache.RecordShapeOperation();
							shapingCache.Add(runText, cacheKey, glyphRun);
						}
					}
					var clusters = glyphRun.Clusters;
					var count = glyphRun.Count;

					if (count == 0)
					{
						// Even though textRun is nonempty and fontDetails contains a font that can shape all the characters in it,
						// shaping may still decide to yield 0 glyphs.
						glyphs.Add(new Glyph(0, 0, 0, 0));
					}
					else
					{
						CI.Assert((direction is TextDirection.LeftToRight && clusters[0] == 0) || (direction is TextDirection.RightToLeft && clusters[^1] == 0));
						if (direction is TextDirection.LeftToRight)
						{
							for (var index = 0; index < count; index++)
							{
								if (index > 0 && clusters[index] != clusters[index - 1])
								{
									clusterBreaks.AddLast(Cluster.Create(
										text,
										clusterBreaks.Last?.Value.end ?? 0,
										shapingRun.start + clusters[index],
										glyphs,
										clusterBreaks.Last?.Value.glyphEnd ?? 0,
										shapingRun.fontDetails,
										shapingRun.runIndex,
										run.characterSpacing,
										run.hidden));
								}
								glyphs.Add(new Glyph(glyphRun.Glyphs[index], glyphRun.Advances[index], glyphRun.Offsets[index].X, glyphRun.Offsets[index].Y));
							}
						}
						else
						{
							for (var index = count - 1; index >= 0; index--)
							{
								if (index < count - 1 && clusters[index] != clusters[index + 1])
								{
									clusterBreaks.AddLast(Cluster.Create(
										text,
										clusterBreaks.Last?.Value.end ?? 0,
										shapingRun.start + clusters[index],
										glyphs,
										clusterBreaks.Last?.Value.glyphEnd ?? 0,
										shapingRun.fontDetails,
										shapingRun.runIndex,
										run.characterSpacing,
										run.hidden));
								}
								glyphs.Add(new Glyph(glyphRun.Glyphs[index], glyphRun.Advances[index], glyphRun.Offsets[index].X, glyphRun.Offsets[index].Y));
							}
						}

						clusterBreaks.AddLast(Cluster.Create(
							text,
							clusterBreaks.Last?.Value.end ?? 0,
							shapingRun.end,
							glyphs,
							clusterBreaks.Last?.Value.glyphEnd ?? 0,
							shapingRun.fontDetails,
							shapingRun.runIndex,
							run.characterSpacing,
							run.hidden));
					}
				}

				if (inlineObjects is not null)
				{
					for (var node = clusterBreaks.First; node is not null; node = node.Next)
					{
						if (node.Value.end == node.Value.start + 1 && inlineObjects.TryGetValue(node.Value.start, out var inlineObject))
						{
							node.Value = node.Value with
							{
								width = inlineObject.Width,
								containsOnlyWhitespace = false,
							};
						}
					}
				}

				Cluster[]? reusableClusters = null;
				if (inlineStates is not null && !fontPending)
				{
					reusableClusters = new Cluster[clusterBreaks.Count];
					clusterBreaks.CopyTo(reusableClusters, 0);
				}
				else
				{
					inlineStates = null;
				}

				fresh = new FreshShaping(paragraphBiDi, clusterBreaks);
				handedOver = true;
				return new ShapedText(
					inlineStates, flowDirection, paragraphDirectionFromRuns, paragraphDirection, cultureName, symbolsFont, allAscii, oneDirection, textRightToLeft, reusableClusters, text, hyperlinkRanges, runBreaks, inlineObjects, paragraphAlignments, paragraphLayouts, hasBaselineOffsets, hardLineBreaks,
					trivialLtr, rtl, bidiBreaks, alignmentFromText ?? (rtl != (flowDirection is FlowDirection.RightToLeft) ? TextAlignment.Right : TextAlignment.Left), glyphs);
			}
			finally
			{
				if (!handedOver)
				{
					paragraphBiDi.Dispose();
				}
			}
		}

		// The layout's runs took a new brush in place (UpdateForegrounds).
		internal void UpdateForeground(int inlineIndex, Brush? foreground)
		{
			if (_inlineStates is { } states && (uint)inlineIndex < (uint)states.Length)
			{
				states[inlineIndex] = states[inlineIndex] with { Foreground = foreground };
			}
		}
	}

	/// <summary>Everything <see cref="ShapedText"/> reads from an inline.</summary>
	private readonly record struct InlineState(
		Inline Inline,
		string? Text,
		FontDetails FontInfo,
		double FontSize,
		FontWeight FontWeight,
		FontStretch FontStretch,
		FontStyle FontStyle,
		Brush? Foreground,
		FlowDirection Direction,
		bool DirectionMark,
		TextDecorations Decorations,
		float CharacterSpacing,
		RichRunState? Rich,
		InlineObjectInfo? InlineObject,
		TextAlignment? ParagraphAlignment,
		ParagraphLayoutInfo? ParagraphLayout,
		Hyperlink? Hyperlink)
	{
		// The brush is compared by reference, as the property system does: SolidColorBrush.Equals compares colors, and the
		// layout draws with the brush it keeps, so an equal brush would leave the old one drawing.
		public bool Equals(InlineState other)
			=> ReferenceEquals(Inline, other.Inline)
			&& string.Equals(Text, other.Text, StringComparison.Ordinal)
			&& Equals(FontInfo, other.FontInfo)
			&& FontSize.Equals(other.FontSize)
			&& FontWeight.Equals(other.FontWeight)
			&& FontStretch == other.FontStretch
			&& FontStyle == other.FontStyle
			&& ReferenceEquals(Foreground, other.Foreground)
			&& Direction == other.Direction
			&& DirectionMark == other.DirectionMark
			&& Decorations == other.Decorations
			&& CharacterSpacing.Equals(other.CharacterSpacing)
			&& Equals(Rich, other.Rich)
			&& ReferenceEquals(InlineObject, other.InlineObject)
			&& ParagraphAlignment == other.ParagraphAlignment
			&& ReferenceEquals(ParagraphLayout, other.ParagraphLayout)
			&& ReferenceEquals(Hyperlink, other.Hyperlink);

		public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Inline), Text, FontInfo);

		internal static InlineState Read(Inline inline, FlowDirection flowDirection)
		{
			var run = inline as Run;
			return new(
				inline,
				inline.GetText(),
				inline.FontInfo,
				inline.FontSize,
				inline.FontWeight,
				inline.FontStretch,
				inline.FontStyle,
				inline.Foreground,
				run?.FlowDirection ?? flowDirection,
				// A direction the app sets on a run, equal to the control's, is marked as WinUI does (see ParagraphBiDi).
				run is { HasExplicitFlowDirection: true } && run.FlowDirection == flowDirection,
				inline.TextDecorations,
				(float)inline.FontSize * inline.CharacterSpacing / 1000,
				// Snapshot: a streamed RichEditBox layout reuses one Run across paragraphs.
				run is { HasRichFormat: true }
					? new RichRunState(
						run.CharacterBackground,
						run.IsHidden,
						run.RichEditUnderlineType,
						run.RichEditKerningThreshold,
						run.RichEditLanguageTag,
						run.RichEditTextScript,
						run.RichEditSmallCaps,
						run.RichEditBaselineOffset,
						run.RichEditOutline)
					: null,
				run?.InlineObject,
				run?.ParagraphAlignment,
				run?.ParagraphLayout,
				TryGetHyperLink(inline));
		}
	}

	/// <summary>
	/// An open ICU paragraph bidi, with the text and levels it reads pinned; disposing it closes the bidi, then releases them.
	/// </summary>
	/// <remarks>
	/// As on WinUI, only a run whose direction differs from the control's is embedded, and the bidi control characters in
	/// the text are always honored. An embedding-levels array would make ICU ignore those characters, so a differing run is
	/// embedded the way WinUI hands it to its line layout: an LRE or RLE before it and a PDF after it, in a copy of the text
	/// that only ICU reads. A run whose direction the app set to the control's own gets an LRM or RLM at each end instead,
	/// as WinUI marks it. <see cref="TextToBidi"/> maps each index in the text (and its length) to its index in that copy;
	/// it is null when no run is embedded or marked, so the indices are the same.
	/// </remarks>
	private readonly struct ParagraphBiDi : IDisposable
	{
		private readonly char[]? _bidiText;
		private readonly byte[]? _levels;
		private readonly GCHandle _textPin;
		private readonly GCHandle _levelsPin;

		private ParagraphBiDi(IntPtr handle, char[]? bidiText, byte[]? levels, int[]? textToBidi, GCHandle textPin, GCHandle levelsPin)
		{
			Handle = handle;
			_bidiText = bidiText;
			_levels = levels;
			TextToBidi = textToBidi;
			_textPin = textPin;
			_levelsPin = levelsPin;
		}

		internal IntPtr Handle { get; }

		/// <summary>Rented from the pool, possibly longer than the text's length + 1; null when ICU's text has the same indices.</summary>
		internal int[]? TextToBidi { get; }

		/// <param name="inlineContainers">The placeholders of the InlineUIContainers, by index; null when there are none.</param>
		internal static ParagraphBiDi Create(string text, List<RunBreak> runBreaks, FlowDirection flowDirection, bool paragraphDirectionFromRuns, FlowDirection? paragraphDirection, Dictionary<int, InlineObjectInfo>? inlineContainers)
		{
			if (paragraphDirectionFromRuns)
			{
				return CreateRunDirected(text, runBreaks);
			}

			var paraLevel = paragraphDirection switch
			{
				FlowDirection.LeftToRight => (byte)UBIDI_LTR,
				FlowDirection.RightToLeft => (byte)UBIDI_RTL,
				_ => flowDirection is FlowDirection.RightToLeft ? UBIDI_DEFAULT_RTL : UBIDI_DEFAULT_LTR,
			};
			var anyRunDiffersOrIsMarked = false;
			foreach (var run in runBreaks)
			{
				anyRunDiffersOrIsMarked |= run.direction != flowDirection || run.directionMark;
			}

			char[]? bidiText = null;
			int[]? textToBidi = null;
			var length = text.Length;
			try
			{
				var firstInformationSeparator = text.AsSpan().IndexOfAnyInRange('\u001C', '\u001E');
				if (!anyRunDiffersOrIsMarked && firstInformationSeparator >= 0)
				{
					bidiText = ArrayPool<char>.Shared.Rent(text.Length);
					text.CopyTo(0, bidiText, 0, text.Length);
				}
				else if (anyRunDiffersOrIsMarked)
				{
					const char LRE = '\u202A', RLE = '\u202B', PDF = '\u202C', LRM = '\u200E', RLM = '\u200F';
					textToBidi = ArrayPool<int>.Shared.Rent(text.Length + 1);
					// At most an opening character per run and per paragraph separator, and a PDF per run; or two marks per run.
					bidiText = ArrayPool<char>.Shared.Rent(2 * text.Length + 2 * runBreaks.Count);
					length = 0;
					var runStart = 0;
					var closePending = false;
					foreach (var run in runBreaks)
					{
						// A container belongs to the text before it (see below), so an embedding closes after the containers.
						if (closePending && inlineContainers?.ContainsKey(runStart) != true)
						{
							bidiText[length++] = PDF;
							closePending = false;
						}
						var differs = run.direction != flowDirection;
						var opening = run.direction is FlowDirection.RightToLeft ? RLE : LRE;
						var mark = run.direction is FlowDirection.RightToLeft ? RLM : LRM;
						var open = false;
						// WinUI's marks go at the run's ends. Between a CR and its LF, a mark would make ICU end two paragraphs
						// where the text has one line break, so the pair keeps together and the mark goes on its outer side.
						var leadingMark = run.directionMark ? (SplitsCrLf(text, runStart) ? runStart + 1 : runStart) : -1;
						var trailingMark = run.directionMark ? (SplitsCrLf(text, run.end) ? run.end - 1 : run.end) : -1;
						for (var i = runStart; i < run.end; i++)
						{
							var c = text[i];
							if (i == leadingMark)
							{
								bidiText[length++] = mark;
							}
							if (i == trailingMark)
							{
								bidiText[length++] = mark;
							}
							// A paragraph separator ends every embedding (UAX #9 X8), so the run's embedding is opened again
							// after each one, never between the two halves of a CRLF.
							if (differs && !open && !SplitsCrLf(text, i))
							{
								bidiText[length++] = opening;
								open = true;
							}
							textToBidi[i] = length;
							bidiText[length++] = c;
							if (open && IsParagraphSeparator(c) && !SplitsCrLf(text, i + 1))
							{
								open = false;
							}
						}
						closePending |= open && !SplitsCrLf(text, run.end);
						if (leadingMark == run.end)
						{
							bidiText[length++] = mark;
						}
						if (trailingMark == run.end)
						{
							bidiText[length++] = mark;
						}
						runStart = run.end;
					}
					if (closePending)
					{
						bidiText[length++] = PDF;
					}
					textToBidi[text.Length] = length;
				}
				else if (inlineContainers is not null)
				{
					bidiText = ArrayPool<char>.Shared.Rent(text.Length);
					text.CopyTo(bidiText);
				}

				if (inlineContainers is not null)
				{
					// WinUI gives DirectWrite U+0080, a boundary neutral, for an object (TextSegment::GetAnalysisTextAtPosition),
					// and it takes the direction of the text before it. ICU gives a boundary neutral the direction of the text
					// after it, so it reads a nonspacing mark instead, which follows the text before it.
					const char NonspacingMark = '\u0300';
					foreach (var index in inlineContainers.Keys)
					{
						bidiText![textToBidi is null ? index : textToBidi[index]] = NonspacingMark;
					}
				}

				if (firstInformationSeparator >= 0)
				{
					var start = textToBidi is null ? firstInformationSeparator : textToBidi[firstInformationSeparator];
					ReplaceInformationSeparators(bidiText!.AsSpan(start, length - start));
				}
			}
			catch
			{
				new ParagraphBiDi(IntPtr.Zero, bidiText, null, textToBidi, default, default).Dispose();
				throw;
			}

			return Open(bidiText ?? (object)text, 0, length, paraLevel, bidiText, null, textToBidi);
		}

		// A RichEditBox paragraph's base direction is its right-to-left flag, never detected from the text, and a run of
		// neutrals in a right-to-left paragraph resolves as RichEdit resolves it, not as UAX #9 does: left to right when
		// left-to-right text is next to it on either side, right to left only between right-to-left text and the paragraph's
		// ends (measured on WinUI). That is the left-to-right resolution of the paragraph with a right-to-left mark at each end,
		// so ICU resolves the text once on a left-to-right base with those marks, the levels of the right-to-left paragraphs
		// are raised to sit on a right-to-left base (0 becomes 2), and ICU lays them out as given. Each paragraph also starts
		// with a mark of its direction, which ICU's detection reads as the paragraph's base. TextToBidi is as in Create: null
		// when every paragraph is left to right and ICU reads the text as it is.
		private static ParagraphBiDi CreateRunDirected(string text, List<RunBreak> runBreaks)
		{
			var anyRightToLeft = false;
			foreach (var run in runBreaks)
			{
				anyRightToLeft |= run.direction is FlowDirection.RightToLeft;
			}
			if (!anyRightToLeft)
			{
				if (text.AsSpan().IndexOfAnyInRange('\u001C', '\u001E') < 0)
				{
					return Open(text, 0, text.Length, (byte)UBIDI_LTR, null, null, null);
				}

				var copy = ArrayPool<char>.Shared.Rent(text.Length);
				text.CopyTo(0, copy, 0, text.Length);
				ReplaceInformationSeparators(copy.AsSpan(0, text.Length));
				return Open(copy, 0, text.Length, (byte)UBIDI_LTR, copy, null, null);
			}

			const char LRM = '\u200E', RLM = '\u200F';
			const byte UBIDI_LEVEL_OVERRIDE = 0x80, UBIDI_MAX_EXPLICIT_LEVEL = 125;
			var textToBidi = ArrayPool<int>.Shared.Rent(text.Length + 1);
			// An opening mark per paragraph and a closing one per right-to-left paragraph.
			var bidiText = ArrayPool<char>.Shared.Rent(3 * text.Length + 2);
			var rightToLeftParagraph = ArrayPool<bool>.Shared.Rent(bidiText.Length);
			byte[]? levels = null;
			// Once the paragraph bidi holds them, the text, its map and the levels are returned when it is disposed.
			var handedOver = false;
			try
			{
				var length = 0;
				// The right-to-left paragraphs that hold bidi controls, as (start, length) in bidiText.
				List<(int Start, int Length)>? controlParagraphs = null;
				var runIndex = 0;
				for (var start = 0; start < text.Length;)
				{
					while (runBreaks[runIndex].end <= start)
					{
						runIndex++;
					}
					var rightToLeft = runBreaks[runIndex].direction is FlowDirection.RightToLeft;
					var end = start;
					while (end < text.Length && !IsParagraphSeparator(text[end]))
					{
						end++;
					}
					var next = end == text.Length ? end : end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
					// The closing mark goes before the trailing whitespace, which UAX #9 L1 puts at the paragraph's level.
					var contentEnd = end;
					while (rightToLeft && contentEnd > start && IsTrailingWhitespace(text[contentEnd - 1]))
					{
						contentEnd--;
					}

					var paragraphStart = length;
					var hasControls = false;
					bidiText[length++] = rightToLeft ? RLM : LRM;
					for (var i = start; i < next; i++)
					{
						if (rightToLeft && i == contentEnd)
						{
							bidiText[length++] = RLM;
						}
						hasControls |= rightToLeft && text[i] is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
						textToBidi[i] = length;
						// RichEdit leaves a wrapped line's trailing space beside its text, where UAX #9 L1 would move it to the
						// line's far end: ICU reads the spaces of a right-to-left paragraph as another neutral (class ON), which
						// resolves as a space does but which L1 leaves where it is.
						bidiText[length++] = rightToLeft && i < contentEnd && text[i] == ' ' ? '\u00B7' : text[i];
					}
					if (rightToLeft && contentEnd == next)
					{
						bidiText[length++] = RLM;
					}
					rightToLeftParagraph.AsSpan(paragraphStart, length - paragraphStart).Fill(rightToLeft);
					if (hasControls)
					{
						(controlParagraphs ??= new()).Add((paragraphStart, length - paragraphStart));
					}
					start = next;
				}
				textToBidi[text.Length] = length;
				ReplaceInformationSeparators(bidiText.AsSpan(0, length));

				levels = ArrayPool<byte>.Shared.Rent(length);
				using (var leftToRight = Open(bidiText, 0, length, (byte)UBIDI_LTR, null, null, null))
				{
					var resolved = ICU.GetMethod<ICU.ubidi_getLevels>()(leftToRight.Handle, out var errorCode);
					ICU.CheckErrorCode<ICU.ubidi_getLevels>(errorCode);
					unsafe
					{
						var resolvedLevels = new ReadOnlySpan<byte>((void*)resolved, length);
						for (var i = 0; i < length; i++)
						{
							var level = resolvedLevels[i];
							levels[i] = (byte)((rightToLeftParagraph[i] && level == 0 ? 2 : level) | UBIDI_LEVEL_OVERRIDE);
						}
					}
				}

				// The left-to-right pass would misplace the user's embeddings in a right-to-left paragraph: such a paragraph
				// resolves as UAX #9 does, on its own right-to-left base.
				for (var p = 0; p < (controlParagraphs?.Count ?? 0); p++)
				{
					var (paragraphStart, paragraphLength) = controlParagraphs![p];
					using var paragraph = Open(bidiText, paragraphStart, paragraphLength, (byte)UBIDI_RTL, null, null, null);
					var resolved = ICU.GetMethod<ICU.ubidi_getLevels>()(paragraph.Handle, out var errorCode);
					ICU.CheckErrorCode<ICU.ubidi_getLevels>(errorCode);
					unsafe
					{
						var resolvedLevels = new ReadOnlySpan<byte>((void*)resolved, paragraphLength);
						for (var i = 0; i < paragraphLength; i++)
						{
							if (resolvedLevels[i] > UBIDI_MAX_EXPLICIT_LEVEL)
							{
								// Too deep to give as a level: the whole text resolves as UAX #9 does, each paragraph on its base.
								ArrayPool<byte>.Shared.Return(levels);
								levels = null;
								handedOver = true;
								return Open(bidiText, 0, length, UBIDI_DEFAULT_LTR, bidiText, null, textToBidi);
							}
							levels[paragraphStart + i] = (byte)(resolvedLevels[i] | UBIDI_LEVEL_OVERRIDE);
						}
					}
				}

				handedOver = true;
				return Open(bidiText, 0, length, UBIDI_DEFAULT_LTR, bidiText, levels, textToBidi);
			}
			finally
			{
				ArrayPool<bool>.Shared.Return(rightToLeftParagraph);
				if (!handedOver)
				{
					ArrayPool<char>.Shared.Return(bidiText);
					ArrayPool<int>.Shared.Return(textToBidi);
					if (levels is not null)
					{
						ArrayPool<byte>.Shared.Return(levels);
					}
				}
			}

			// The characters UAX #9 L1 resets at the end of a paragraph: whitespace, segment separators and isolate controls.
			static bool IsTrailingWhitespace(char c)
				=> c is '\t' or '\u000B' or (>= '\u001C' and <= '\u001F') or (>= '\u2066' and <= '\u2069')
					|| char.IsWhiteSpace(c) && !IsParagraphSeparator(c);
		}

		/// <summary>
		/// Opens ICU's bidi on <paramref name="length"/> characters of <paramref name="text"/> (a string or a char array) from
		/// <paramref name="start"/>, with <paramref name="levels"/> if any. ICU reads the text and the levels through the
		/// pointers setPara stores until the bidi is closed, so both stay pinned until then. The pooled arrays given as
		/// <paramref name="ownedText"/>, <paramref name="levels"/> and <paramref name="textToBidi"/> are returned when it is
		/// disposed, or if opening fails.
		/// </summary>
		private static ParagraphBiDi Open(object text, int start, int length, byte paraLevel, char[]? ownedText, byte[]? levels, int[]? textToBidi)
		{
			GCHandle textPin = default, levelsPin = default;
			var bidi = IntPtr.Zero;
			try
			{
				textPin = GCHandle.Alloc(text, GCHandleType.Pinned);
				if (levels is not null)
				{
					levelsPin = GCHandle.Alloc(levels, GCHandleType.Pinned);
				}

				bidi = ICU.GetMethod<ICU.ubidi_open>()();
				ICU.GetMethod<ICU.ubidi_setPara>()(
					bidi,
					textPin.AddrOfPinnedObject() + start * sizeof(char),
					length,
					paraLevel,
					levels is null ? IntPtr.Zero : levelsPin.AddrOfPinnedObject(),
					out var setParaErrorCode);
				if (setParaErrorCode > 0)
				{
					throw new InvalidOperationException($"{nameof(ICU.ubidi_setPara)} failed with error code {setParaErrorCode}");
				}

				return new ParagraphBiDi(bidi, ownedText, levels, textToBidi, textPin, levelsPin);
			}
			catch
			{
				new ParagraphBiDi(bidi, ownedText, levels, textToBidi, textPin, levelsPin).Dispose();
				throw;
			}
		}

		// The characters that end an ICU paragraph: those of bidi class B, except U+001C-U+001E (see ReplaceInformationSeparators).
		private static bool IsParagraphSeparator(char c) => c is '\n' or '\r' or '\u0085' or '\u2029';

		// Whether a character written at this index would come between a CR and its LF, which runs may split.
		private static bool SplitsCrLf(string text, int index) => index > 0 && index < text.Length && text[index - 1] == '\r' && text[index] == '\n';

		// ICU starts a new paragraph at every character of bidi class B, and ubidi_setLine rejects a line that crosses
		// one. U+001C-U+001E are of that class but end no line, here or on WinUI, which keeps the paragraph's direction
		// past them, but resets each to the paragraph's level, splitting the embedding around it. ICU reads them as
		// U+001F, a segment separator (class S), which does the same, so every ICU paragraph ends at a hard line break.
		private static void ReplaceInformationSeparators(Span<char> text)
		{
			for (var i = 0; i < text.Length; i++)
			{
				if (text[i] is >= '\u001C' and <= '\u001E')
				{
					text[i] = '\u001F';
				}
			}
		}

		public void Dispose()
		{
			if (Handle != IntPtr.Zero)
			{
				ICU.GetMethod<ICU.ubidi_close>()(Handle);
			}

			if (_textPin.IsAllocated)
			{
				_textPin.Free();
			}

			if (_levelsPin.IsAllocated)
			{
				_levelsPin.Free();
			}

			if (_bidiText is not null)
			{
				ArrayPool<char>.Shared.Return(_bidiText);
			}

			if (_levels is not null)
			{
				ArrayPool<byte>.Shared.Return(_levels);
			}

			if (TextToBidi is not null)
			{
				ArrayPool<int>.Shared.Return(TextToBidi);
			}
		}
	}
}
