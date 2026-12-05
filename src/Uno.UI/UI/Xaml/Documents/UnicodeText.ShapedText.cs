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
		// ICU's line and word boundaries depend on the UI culture, and font fallback tries the symbols font first.
		private readonly string _cultureName;
		private readonly string _symbolsFont;
		private readonly bool _allAscii;
		private readonly Cluster[]? _clusters;
		private List<int>? _lineOpportunityBreaks;
		private List<int>? _singleLineBreaks;
		private bool? _isAsciiWithoutLineBreaks;

		internal readonly string Text;
		internal readonly List<(int start, int end, Hyperlink hyperlink)> HyperlinkRanges;
		internal readonly List<RunBreak> RunBreaks;
		internal readonly Dictionary<int, InlineObjectInfo>? InlineObjects;
		internal readonly List<(int end, TextAlignment alignment)>? ParagraphAlignments;
		internal readonly List<(int end, ParagraphLayoutInfo layout)>? ParagraphLayouts;
		internal readonly bool HasBaselineOffsets;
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

		private ShapedText(
			InlineState[]? inlineStates,
			FlowDirection flowDirection,
			string cultureName,
			string symbolsFont,
			bool allAscii,
			Cluster[]? clusters,
			string text,
			List<(int start, int end, Hyperlink hyperlink)> hyperlinkRanges,
			List<RunBreak> runBreaks,
			Dictionary<int, InlineObjectInfo>? inlineObjects,
			List<(int end, TextAlignment alignment)>? paragraphAlignments,
			List<(int end, ParagraphLayoutInfo layout)>? paragraphLayouts,
			bool hasBaselineOffsets,
			bool trivialLtr,
			bool rtl,
			List<(int end, FlowDirection direction)> bidiBreaks,
			TextAlignment alignmentFromText,
			List<Glyph> glyphs)
		{
			_inlineStates = inlineStates;
			_flowDirection = flowDirection;
			_cultureName = cultureName;
			_symbolsFont = symbolsFont;
			_allAscii = allAscii;
			_clusters = clusters;
			Text = text;
			HyperlinkRanges = hyperlinkRanges;
			RunBreaks = runBreaks;
			InlineObjects = inlineObjects;
			ParagraphAlignments = paragraphAlignments;
			ParagraphLayouts = paragraphLayouts;
			HasBaselineOffsets = hasBaselineOffsets;
			TrivialLtr = trivialLtr;
			Rtl = rtl;
			BidiBreaks = bidiBreaks;
			AlignmentFromText = alignmentFromText;
			Glyphs = glyphs;
		}

		/// <summary>
		/// What a fresh shaping hands to the layout that asked for it, so that layout doesn't build them again: the open
		/// paragraph bidi (default for <see cref="TrivialLtr"/> text), which the layout disposes, and the clusters in a
		/// pooled buffer, which the layout breaks into lines and returns to <see cref="ArrayPool{T}.Shared"/>.
		/// </summary>
		internal readonly record struct FreshShaping(ParagraphBiDi BiDi, Cluster[] Clusters, int ClusterCount);

		/// <summary>
		/// Returns <paramref name="previous"/> if it was shaped from the same inputs, otherwise shapes the text again.
		/// <paramref name="fresh"/> is set after shaping text that isn't empty, and the caller owns it.
		/// </summary>
		/// <param name="previousIsCurrent">
		/// The caller knows <paramref name="previous"/> was shaped from the inlines' current formatting (see
		/// <see cref="UnicodeTextOptions.PreviousLayoutIsCurrent"/>), so it isn't read again.
		/// </param>
		internal static ShapedText GetOrCreate(
			ShapedText? previous,
			Inline[] inlines,
			FlowDirection flowDirection,
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			bool previousIsCurrent,
			out FreshShaping? fresh)
		{
			if (previous is not null && previous.Matches(inlines, flowDirection, previousIsCurrent))
			{
				fresh = null;
				return previous;
			}

			return Create(inlines, inlines.Length, flowDirection, fontListener, shapingCache, inlineContainers: null, resumeIndex: 0, out fresh);
		}

		/// <summary>Shapes text that won't be reused (the inlines may be streamed).</summary>
		internal static ShapedText CreateOnce(
			IEnumerable<Inline> inlines,
			FlowDirection flowDirection,
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			Func<InlineUIContainer, InlineObjectInfo?>? inlineContainers,
			int resumeIndex,
			out FreshShaping? fresh)
			=> Create(inlines, reusableInlineCount: -1, flowDirection, fontListener, shapingCache, inlineContainers, resumeIndex, out fresh);

		/// <summary>The clusters in logical order, which a layout copies to break into lines, and reads but never changes.</summary>
		internal Cluster[] Clusters => _clusters ?? throw new InvalidOperationException("Text shaped once keeps no clusters.");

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
				// Line breaking is a document-level operation. Computing boundaries per inline can split a
				// CRLF pair when character formatting changes between its two code units.
				var breaks = new List<int>();
				AppendBoundaries(/* Line */ 2, Text, 0, breaks);
				_lineOpportunityBreaks = breaks;
			}

			return _lineOpportunityBreaks;
		}

		private bool Matches(Inline[] inlines, FlowDirection flowDirection, bool formattingIsCurrent)
		{
			if (_inlineStates is null
				|| _flowDirection != flowDirection
				|| inlines.Length != _inlineStates.Length
				|| !string.Equals(_cultureName, CultureInfo.CurrentUICulture.Name, StringComparison.Ordinal)
				|| !string.Equals(_symbolsFont, FeatureConfiguration.Font.SymbolsFont, StringComparison.Ordinal))
			{
				return false;
			}

			for (var i = 0; i < inlines.Length; i++)
			{
				// Reading an inline's state costs a dozen property reads, as much as the rest of a layout for short runs.
				if (formattingIsCurrent
					? !ReferenceEquals(inlines[i], _inlineStates[i].Inline)
					: InlineState.Read(inlines[i], flowDirection) != _inlineStates[i])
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
			IFontCacheUpdateListener fontListener,
			ShapingCache? shapingCache,
			Func<InlineUIContainer, InlineObjectInfo?>? inlineContainers,
			int resumeIndex,
			out FreshShaping? fresh)
		{
			fresh = null;
			var cultureName = CultureInfo.CurrentUICulture.Name;
			var symbolsFont = FeatureConfiguration.Font.SymbolsFont;
			var inlineStates = reusableInlineCount >= 0 ? new InlineState[reusableInlineCount] : null;
			var stringBuilder = new StringBuilder();
			var hyperlinkRanges = new List<(int start, int end, Hyperlink hyperlink)>();
			// An inline takes a run, and at least a script and a font change.
			var inlineCount = Math.Max(reusableInlineCount, 0);
			var runBreaks = new List<RunBreak>(inlineCount);
			var scriptBreaks = new List<int>(inlineCount);
			var fontBreaks = new List<(int end, FontDetails fontDetails)>(inlineCount);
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
					// An InlineUIContainer has no text, so it is checked here, off the path every run of text takes.
					if (inlineContainers is not null && inline is InlineUIContainer container)
					{
						singleInlineText = ++nonEmptyInlines == 1 ? ObjectReplacementCharacter : null;
						allAscii = false;
						allRunsLtr &= flowDirection is FlowDirection.LeftToRight;
						inlineObjects = AppendInlineContainer(container, inlineContainers, resumeIndex, flowDirection, stringBuilder, inlineObjects, scriptBreaks, fontBreaks, runBreaks);
					}
					continue;
				}

				singleInlineText = ++nonEmptyInlines == 1 ? inlineText : null;
				var inlineStart = stringBuilder.Length;
				stringBuilder.Append(inlineText);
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
				var runScript = UScriptCommon;
				for (int i = 0, codepointLength; i < inlineText.Length; i += codepointLength)
				{
					FontDetails newFontDetails;
					var codepoint = ReadCodepoint(inlineText, i, out codepointLength);

					// ASCII shortcut: the whole ASCII range is Latin letters (USCRIPT_LATIN=25) or Script=Common (0),
					// so the per-character ICU P/Invoke — a dominant cost of re-laying-out short labels — is skippable.
					int newScript;
					bool isHardLineBreak;
					if (codepoint < 0x80)
					{
						newScript = char.IsAsciiLetter((char)codepoint) ? 25 : 0;
						isHardLineBreak = codepoint is '\n' or '\v' or '\f' or '\r';
					}
					else
					{
						allAscii = false;
						newScript = ICU.GetMethod<ICU.uscript_getScript>()(codepoint, out var errorCode);
						ICU.CheckErrorCode<ICU.uscript_getScript>(errorCode);
						isHardLineBreak = codepoint is 0x85 or 0x2028 or 0x2029;
					}

					if (StartsShapingRun(ref runScript, newScript, isHardLineBreak) && i != 0)
					{
						scriptBreaks.Add(inlineStart + i);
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
				runBreaks.Add(new RunBreak(
					inlineStart + inlineText.Length,
					state.Foreground,
					state.Direction,
					state.Decorations,
					state.CharacterSpacing,
					state.Rich));
				fontBreaks.Add((inlineStart + inlineText.Length, currentFontDetails));

				if (state.Hyperlink is { } hyperLink)
				{
					hyperlinkRanges.Add((inlineStart, inlineStart + inlineText.Length, hyperLink));
				}
			}

			var text = singleInlineText ?? stringBuilder.ToString();
			var bidiBreaks = new List<(int end, FlowDirection direction)>();
			// Most text has about a glyph per character.
			var glyphs = new List<Glyph>(text.Length);
			var trivialLtr = allAscii && allRunsLtr && flowDirection is FlowDirection.LeftToRight && paragraphLayouts is null;
			if (text.Length == 0)
			{
				return new ShapedText(
					inlineStates, flowDirection, cultureName, symbolsFont, allAscii, [], text, hyperlinkRanges, runBreaks, inlineObjects, paragraphAlignments, paragraphLayouts, hasBaselineOffsets,
					trivialLtr, flowDirection is FlowDirection.RightToLeft, bidiBreaks, TextAlignment.Left, glyphs);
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
					paragraphBiDi = ParagraphBiDi.Create(text, runBreaks, flowDirection);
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

				// A cluster takes at least one character, so the buffer holds them all; AddCluster grows it otherwise.
				var clusterBreaks = ArrayPool<Cluster>.Shared.Rent(text.Length);
				var clusterCount = 0;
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
									AddCluster(ref clusterBreaks, ref clusterCount, Cluster.Create(
										text,
										clusterCount > 0 ? clusterBreaks[clusterCount - 1].end : 0,
										shapingRun.start + clusters[index],
										glyphs,
										clusterCount > 0 ? clusterBreaks[clusterCount - 1].glyphEnd : 0,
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
									AddCluster(ref clusterBreaks, ref clusterCount, Cluster.Create(
										text,
										clusterCount > 0 ? clusterBreaks[clusterCount - 1].end : 0,
										shapingRun.start + clusters[index],
										glyphs,
										clusterCount > 0 ? clusterBreaks[clusterCount - 1].glyphEnd : 0,
										shapingRun.fontDetails,
										shapingRun.runIndex,
										run.characterSpacing,
										run.hidden));
								}
								glyphs.Add(new Glyph(glyphRun.Glyphs[index], glyphRun.Advances[index], glyphRun.Offsets[index].X, glyphRun.Offsets[index].Y));
							}
						}

						AddCluster(ref clusterBreaks, ref clusterCount, Cluster.Create(
							text,
							clusterCount > 0 ? clusterBreaks[clusterCount - 1].end : 0,
							shapingRun.end,
							glyphs,
							clusterCount > 0 ? clusterBreaks[clusterCount - 1].glyphEnd : 0,
							shapingRun.fontDetails,
							shapingRun.runIndex,
							run.characterSpacing,
							run.hidden));
					}
				}

				if (inlineObjects is not null)
				{
					foreach (ref var cluster in clusterBreaks.AsSpan(0, clusterCount))
					{
						if (cluster.end == cluster.start + 1 && inlineObjects.TryGetValue(cluster.start, out var inlineObject))
						{
							cluster = cluster with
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
					reusableClusters = clusterBreaks.AsSpan(0, clusterCount).ToArray();
				}
				else
				{
					inlineStates = null;
				}

				fresh = new FreshShaping(paragraphBiDi, clusterBreaks, clusterCount);
				handedOver = true;
				return new ShapedText(
					inlineStates, flowDirection, cultureName, symbolsFont, allAscii, reusableClusters, text, hyperlinkRanges, runBreaks, inlineObjects, paragraphAlignments, paragraphLayouts, hasBaselineOffsets,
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

		private static void AddCluster(ref Cluster[] clusters, ref int count, in Cluster cluster)
		{
			if (count == clusters.Length)
			{
				var larger = ArrayPool<Cluster>.Shared.Rent(count * 2);
				clusters.AsSpan(0, count).CopyTo(larger);
				clusters.AsSpan(0, count).Clear();
				ArrayPool<Cluster>.Shared.Return(clusters);
				clusters = larger;
			}
			clusters[count++] = cluster;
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
	/// An open ICU paragraph bidi, with the text it reads pinned; disposing it closes the bidi, then releases the text.
	/// </summary>
	/// <remarks>
	/// As on WinUI, only a run whose direction differs from the control's is embedded, and the bidi control characters in
	/// the text are always honored. An embedding-levels array would make ICU ignore those characters, so a differing run is
	/// embedded the way WinUI hands it to its line layout: an LRE or RLE before it and a PDF after it, in a copy of the text
	/// that only ICU reads. <see cref="TextToBidi"/> maps each index in the text (and its length) to its index in that copy;
	/// it is null when no run differs and ICU reads the text as it is.
	/// </remarks>
	private readonly struct ParagraphBiDi : IDisposable
	{
		private readonly char[]? _bidiText;
		private readonly GCHandle _textPin;

		private ParagraphBiDi(IntPtr handle, char[]? bidiText, int[]? textToBidi, GCHandle textPin)
		{
			Handle = handle;
			_bidiText = bidiText;
			TextToBidi = textToBidi;
			_textPin = textPin;
		}

		internal IntPtr Handle { get; }

		/// <summary>Rented from the pool, possibly longer than the text's length + 1; null when ICU reads the text itself.</summary>
		internal int[]? TextToBidi { get; }

		internal static ParagraphBiDi Create(string text, List<RunBreak> runBreaks, FlowDirection flowDirection)
		{
			var paraLevel = flowDirection is FlowDirection.RightToLeft ? UBIDI_DEFAULT_RTL : UBIDI_DEFAULT_LTR;
			var anyRunDiffers = false;
			foreach (var run in runBreaks)
			{
				anyRunDiffers |= run.direction != flowDirection;
			}

			char[]? bidiText = null;
			int[]? textToBidi = null;
			GCHandle textPin = default;
			try
			{
				var length = text.Length;
				var firstInformationSeparator = text.AsSpan().IndexOfAnyInRange('\u001C', '\u001E');
				if (!anyRunDiffers && firstInformationSeparator >= 0)
				{
					bidiText = ArrayPool<char>.Shared.Rent(text.Length);
					text.CopyTo(0, bidiText, 0, text.Length);
				}
				else if (anyRunDiffers)
				{
					const char LRE = '\u202A', RLE = '\u202B', PDF = '\u202C';
					textToBidi = ArrayPool<int>.Shared.Rent(text.Length + 1);
					// At most an opening character per run and per paragraph separator, and a PDF per run.
					bidiText = ArrayPool<char>.Shared.Rent(2 * text.Length + 2 * runBreaks.Count);
					length = 0;
					var runStart = 0;
					foreach (var run in runBreaks)
					{
						var differs = run.direction != flowDirection;
						var opening = run.direction is FlowDirection.RightToLeft ? RLE : LRE;
						var open = false;
						for (var i = runStart; i < run.end; i++)
						{
							var c = text[i];
							// A paragraph separator ends every embedding (UAX #9 X8), so the run's embedding is opened again
							// after each one, never between the two halves of a CRLF.
							if (differs && !open && !(c == '\n' && i > 0 && text[i - 1] == '\r'))
							{
								bidiText[length++] = opening;
								open = true;
							}
							textToBidi[i] = length;
							bidiText[length++] = c;
							if (open && IsParagraphSeparator(c) && !(c == '\r' && i + 1 < text.Length && text[i + 1] == '\n'))
							{
								open = false;
							}
						}
						if (open && !(text[run.end - 1] == '\r' && run.end < text.Length && text[run.end] == '\n'))
						{
							bidiText[length++] = PDF;
						}
						runStart = run.end;
					}
					textToBidi[text.Length] = length;
				}

				if (firstInformationSeparator >= 0)
				{
					ReplaceInformationSeparators(bidiText!.AsSpan(0, length));
				}

				// ICU reads the text through the pointer setPara stores until the bidi is closed, so it stays pinned until then.
				textPin = GCHandle.Alloc(bidiText ?? (object)text, GCHandleType.Pinned);
				var bidi = ICU.GetMethod<ICU.ubidi_open>()();
				ICU.GetMethod<ICU.ubidi_setPara>()(bidi, textPin.AddrOfPinnedObject(), length, paraLevel, IntPtr.Zero, out var setParaErrorCode);
				if (setParaErrorCode > 0)
				{
					ICU.GetMethod<ICU.ubidi_close>()(bidi);
					throw new InvalidOperationException($"{nameof(ICU.ubidi_setPara)} failed with error code {setParaErrorCode}");
				}

				return new ParagraphBiDi(bidi, bidiText, textToBidi, textPin);
			}
			catch
			{
				new ParagraphBiDi(IntPtr.Zero, bidiText, textToBidi, textPin).Dispose();
				throw;
			}

			// The characters that end an ICU paragraph: those of bidi class B, except U+001C-U+001E (see ReplaceInformationSeparators).
			static bool IsParagraphSeparator(char c) => c is '\n' or '\r' or '\u0085' or '\u2029';
		}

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

			if (_bidiText is not null)
			{
				ArrayPool<char>.Shared.Return(_bidiText);
			}

			if (TextToBidi is not null)
			{
				ArrayPool<int>.Shared.Return(TextToBidi);
			}
		}
	}
}
