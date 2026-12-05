#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.Buffers;
using Uno.Disposables;
using Uno.UI.Composition.Drawing;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Helpers;
using Uno.UI;
using Uno.UI.Dispatching;
using FontWeights = Microsoft.UI.Text.FontWeights;


namespace Microsoft.UI.Xaml.Documents;

internal readonly record struct RichEditSpellingAnnotationInfo(
	int Start,
	int End,
	string Text,
	IReadOnlyList<string> Suggestions);

internal readonly partial struct UnicodeText : IParsedText
{
	// Measured by hand from WinUI. Oddly enough, it doesn't depend on the font size.
	private const float FallbackTabStopWidth = 48;
	private const byte UBIDI_DEFAULT_LTR = 0xfe;
	private const byte UBIDI_DEFAULT_RTL = 0xff;
	private const int UBIDI_LTR = 0;
	private const int UBIDI_RTL = 1;
	private const string HorizontalEllipsis = "\u2026";
	private const string ObjectReplacementCharacter = "\uFFFC";
	private static readonly InlineObjectInfo _emptyInlineObject = new(null, null, 0, 0, 0, global::Microsoft.UI.Text.VerticalCharacterAlignment.Baseline);

	// Runs right after the paragraph BiDi pass, while ICU still points into the buffers it was given for the
	// line reordering below. Tests use it to disturb the managed heap and the shared array pool in that window.
	internal static Action<int>? ParagraphBidiResolvedForTests;

	// Unicode rules P2-P3: the first strong character sets the paragraph level, otherwise the flow direction does.
	internal static bool IsRightToLeftParagraph(string text, FlowDirection flowDirection)
	{
		if (text.Length == 0)
		{
			return flowDirection is FlowDirection.RightToLeft;
		}

		// ICU reads the text as it is: U+001C-U+001E stay the paragraph separators they are, and the search for the first
		// strong character stops at one, as WinUI's does.
		using var _ = ICU.CreateBiDiAndSetPara(text, 0, text.Length, flowDirection is FlowDirection.RightToLeft ? UBIDI_DEFAULT_RTL : UBIDI_DEFAULT_LTR, out var bidi);
		return ICU.GetMethod<ICU.ubidi_getParaLevel>()(bidi) is UBIDI_RTL;
	}

	// Fallbacks for fonts that don't publish underline/strikeout metrics, as a fraction of the em
	// size so they track the font size. They approximate what real fonts publish (measured on
	// Segoe UI/Arial/Times New Roman/Consolas: ~0.05 em thickness, ~0.1 em under and ~0.25 em over
	// the baseline). Positions are the top edge of the line, positive downwards.
	private const float FallbackDecorationThicknessRatio = 1f / 20f;
	private const float FallbackUnderlinePositionRatio = 1f / 10f;
	private const float FallbackStrikethroughPositionRatio = -1f / 4f;

	internal interface IFontCacheUpdateListener
	{
		void Invalidate();
	}

	internal sealed class ShapingCache
	{
		private const int MaxEntries = 512;
		private const int MaxGlyphs = 64 * 1024;
		private readonly Dictionary<ShapingCacheKey, List<ShapingCacheEntry>> _entries = new();
		private int _entryCount;
		private int _glyphCount;

		internal long ShapeOperationCount { get; private set; }

		internal bool TryGet(
			ReadOnlySpan<char> text,
			ShapingCacheKey key,
			out GlyphRun run)
		{
			if (_entries.TryGetValue(key, out var candidates))
			{
				foreach (var candidate in candidates)
				{
					if (text.SequenceEqual(candidate.Text))
					{
						run = candidate.Run;
						return true;
					}
				}
			}

			run = default;
			return false;
		}

		internal void Add(ReadOnlySpan<char> text, ShapingCacheKey key, GlyphRun run)
		{
			if (_entryCount >= MaxEntries || _glyphCount + run.Count > MaxGlyphs)
			{
				return;
			}

			if (!_entries.TryGetValue(key, out var candidates))
			{
				candidates = new List<ShapingCacheEntry>();
				_entries.Add(key, candidates);
			}
			candidates.Add(new ShapingCacheEntry(text.ToString(), run));
			_entryCount++;
			_glyphCount += run.Count;
		}

		internal void RecordShapeOperation() => ShapeOperationCount++;
	}

	internal readonly record struct ShapingCacheKey(
		int TextHash,
		int TextLength,
		FontDetails FontDetails,
		TextDirection Direction,
		ShapingOptions Options);

	internal sealed record ShapingCacheEntry(string Text, GlyphRun Run);

	// Per-run formatting shared by every cluster of the run. RichEditBox-only state sits behind one reference, null for
	// plain TextBlock/TextBox runs.
	private readonly record struct RunBreak(int end, Brush? foreground, FlowDirection direction, TextDecorations decorations, float characterSpacing, RichRunState? rich)
	{
		public global::Windows.UI.Color? background => rich?.Background;
		public bool hidden => rich?.Hidden ?? false;
		public global::Microsoft.UI.Text.UnderlineType? underlineType => rich?.UnderlineType;
		public float? kerningThreshold => rich?.KerningThreshold;
		public string? languageTag => rich?.LanguageTag;
		public global::Microsoft.UI.Text.TextScript textScript => rich?.TextScript ?? global::Microsoft.UI.Text.TextScript.Default;
		public bool smallCaps => rich?.SmallCaps ?? false;
		public float baselineOffset => rich?.BaselineOffset ?? 0;
		public bool outline => rich?.Outline ?? false;
	}

	private sealed record RichRunState(
		global::Windows.UI.Color? Background,
		bool Hidden,
		global::Microsoft.UI.Text.UnderlineType? UnderlineType,
		float? KerningThreshold,
		string? LanguageTag,
		global::Microsoft.UI.Text.TextScript TextScript,
		bool SmallCaps,
		float BaselineOffset,
		bool Outline);

	// [clusterStart, clusterLast]: the line's clusters, in the clusters the constructor breaks into lines, then among the
	// lines' clusters (see _clusters).
	private record struct Line(int start, int end, int clusterStart, int clusterLast, float width, float widthWithoutTrailingSpaces, float lineHeight, float baselineOffset, TextAlignment? textAlignment = null, bool hasEllipsis = false, ParagraphLayoutInfo? paragraphLayout = null, bool isFirstLineOfParagraph = false, bool isLastLineOfParagraph = false);
	private readonly record struct TextDecorationDrawInfo(float X1, float X2, float Y, float Thickness, float FontSize, Color Color, global::Microsoft.UI.Text.UnderlineType Style);

	// One of a shaping's clusters at its place in a layout's line, with the width and direction it has there; a negative
	// cluster is the complement of one of the layout's ellipses. Fields, as a first layout runs unoptimized code, where
	// each property is a call.
	private struct PlacedCluster
	{
		public int cluster;
		public float width;
		public bool rtl;
	}

	// Positioned glyph in pixel space (offsets/advance already scaled by IFont.Shape). Fields, like Cluster's.
	private struct Glyph(ushort GlyphId, float XAdvance, float XOffset, float YOffset)
	{
		public ushort GlyphId = GlyphId;
		public float XAdvance = XAdvance;
		public float XOffset = XOffset;
		public float YOffset = YOffset;
	}

	// Run formatting (spacing, hidden, baseline offset, outline) is reached through runIndex rather than copied into
	// every cluster, mirroring WinUI where an LsRun points at its shared TextRunProperties. -1 means no run (ellipsis).
	// [glyphStart, glyphEnd) are indices in the shaping's glyphs, or in the layout's ellipsis glyphs for an ellipsis.
	// A layout's cluster has its line, and its place in it, from its index among the lines' clusters.
	// Fields, as a first layout runs unoptimized code, where each property is a call.
	private struct Cluster(
		int start,
		int end,
		int glyphStart,
		int glyphEnd,
		float glyphAdvance,
		FontDetails fontDetails,
		float width,
		int runIndex,
		bool containsOnlyWhitespace,
		bool containsTab,
		bool rtl)
	{
		public int start = start;
		public int end = end;
		public int glyphStart = glyphStart;
		public int glyphEnd = glyphEnd;
		public float glyphAdvance = glyphAdvance;
		public FontDetails fontDetails = fontDetails;
		public float width = width;
		public int runIndex = runIndex;
		public bool containsOnlyWhitespace = containsOnlyWhitespace;
		public bool containsTab = containsTab;
		public bool rtl = rtl;

		// The cluster of the glyphs from glyphStart to the end of glyphs.
		public static Cluster Create(
			string _text,
			int indexStart,
			int indexEnd,
			List<Glyph> glyphs,
			int glyphStart,
			FontDetails fontDetails,
			int runIndex,
			float characterSpacing,
			bool hidden)
		{
			var clusterContainsTab = false;
			var clusterContainsOnlyWhitespace = true;
			for (int i = indexStart; i < indexEnd; i++)
			{
				clusterContainsTab |= _text[i] == '\t';
				clusterContainsOnlyWhitespace &= char.IsWhiteSpace(_text[i]);
			}

			var glyphEnd = glyphs.Count;
			var advance = 0f;
			foreach (ref readonly var glyph in CollectionsMarshal.AsSpan(glyphs)[glyphStart..glyphEnd])
			{
				advance += glyph.XAdvance;
			}
			var clusterWidth = advance + GetEffectiveCharacterSpacing(characterSpacing, advance, clusterContainsTab, _text, indexStart);

			return new(indexStart, indexEnd, glyphStart, glyphEnd, advance, fontDetails, hidden ? 0 : clusterWidth, runIndex, clusterContainsOnlyWhitespace, clusterContainsTab, false);
		}
	}

	private static readonly Lazy<ISpellCheckingService?> _spellCheckingService = new(() =>
	{
		if (ApiExtensibility.CreateInstance<ISpellCheckingService>(typeof(UnicodeText), out var service))
		{
			return service;
		}
		else
		{
			typeof(UnicodeText).LogWarn()?.Warn($"No implementation of {nameof(ISpellCheckingService)} was found. Spell checking will be disabled. To enable spell checking, add the 'SpellChecking' UnoFeature.");
			return null;
		}
	});
	internal static ISpellCheckingService? SpellCheckingServiceOverrideForTesting { get; set; }
	private static ISpellCheckingService? SpellCheckingService
		=> SpellCheckingServiceOverrideForTesting ?? _spellCheckingService.Value;

	private static readonly Brush _blackBrush = new SolidColorBrush(Colors.Black);
	private static readonly Dictionary<int, HashSet<IFontCacheUpdateListener>> _codepointToListeners = new();
	private static readonly Dictionary<string, HashSet<IFontCacheUpdateListener>> _fontFamilyToListeners = new();
	private readonly string _text;
	private readonly List<(float prefixSummedHeight, Line line)> _xyTable;
	// The clusters of the lines, one line after another, each line's in visual order; read with GetCluster. A layout of
	// a shaping it can reuse shares the shaping's clusters, in logical order, and places them with _placements.
	private readonly Cluster[] _clusters;
	private readonly PlacedCluster[]? _placements;
	private readonly List<Cluster>? _ellipses;
	// For each of the lines' clusters, the width of its line up to it, it included.
	private readonly float[] _prefixSummedWidths;
	private readonly TextAlignment _textAlignment;
	private readonly FontDetails _defaultFontDetails;
	private readonly List<Line> _lines;
	private readonly int _firstResumedLine;
	private readonly float? _endingNewLineLineHeight;
	private readonly float _endingLineContentTop;
	private readonly float _endingLineBaselineOffset;
	private readonly ParagraphLayoutInfo? _endingParagraphLayout;
	// List markers shaped and measured during layout, reused by every paint.
	private readonly Dictionary<(IFont font, string text), MarkerShape>? _markerShapes;
	private readonly TextAlignment? _endingParagraphAlignment;
	private readonly Brush? _defaultForeground;
	private readonly bool _alignmentIncludesTrailingWhitespace;
	private readonly bool _rtl;
	// The element's FlowDirection, as opposed to _rtl, the base direction detected from the text.
	private readonly bool _flowRightToLeft;
	private readonly List<(int start, int end, Hyperlink hyperlink)> _hyperlinkRanges;
	// Lazy: word boundaries feed selection/word-navigation/spell-check, never measure — computing them (an ICU
	// break-iterator pass) on every Text change is pure waste for labels that are only ever rendered.
	// (Boxed because this is a readonly struct, and shared by the layouts of one ShapedText.)
	private readonly global::System.Runtime.CompilerServices.StrongBox<List<int>?> _wordBoundaries;

	private List<int> WordBoundaries => _wordBoundaries.Value ??= _text.Length == 0 ? [] : GetWords(_text);
	// The index among the lines' clusters of each one, in logical order, which is the text's: a line's come after the
	// line before.
	private readonly int[] _clustersInLogicalOrder;
	// The shaping's, shared by its layouts; the glyphs of this layout's ellipses are kept apart, null without one.
	private readonly List<Glyph> _glyphs;
	private readonly List<Glyph>? _ellipsisGlyphs;
	private readonly List<(int end, FlowDirection direction)> _bidiBreaks;
	private readonly List<RunBreak> _runBreaks;
	private readonly List<(int correctionStart, int correctionEnd)?>? _corrections;
	// Keyed by the cluster's text index; null for plain text.
	private readonly Dictionary<int, InlineObjectInfo>? _inlineObjects;
	private readonly Dictionary<int, global::Microsoft.UI.Text.TabLeader>? _tabLeaders;
	private readonly Size _availableSize;
	private readonly bool _layoutUsesAvailableWidth;
	private readonly bool _layoutUsesAvailableHeight;
	// The available sizes for which every size comparison of this layout comes out the same (see TryReuseForSize).
	// Widths are compared as floats, as the line breaking compares them.
	private readonly float _minWidth;
	private readonly float _maxWidthExclusive;
	private readonly double _minHeight;
	private readonly double _maxHeightExclusive;
	// The shaping this layout was made from, for the next layout of the same text to reuse; null when it can't be reused.
	private readonly ShapedText? _shapedText;

	internal unsafe UnicodeText(
		Size availableSize,
		IEnumerable<Inline> inlines, // only leaf nodes; custom layouts may stream a bounded reusable inline
		FontDetails defaultFontDetails, // only used for a final empty line, otherwise the FontDetails are read from the inline
		int maxLines,
		float lineHeight,
		LineStackingStrategy lineStackingStrategy,
		TextLineBounds textLineBounds,
		FlowDirection flowDirection, // the caller must not be mirrored for it (see UIElement.GetFlowDirectionTransform)
		TextAlignment? textAlignment, // relative to flowDirection; null to determine from text.
		TextWrapping textWrapping,
		TextTrimming textTrimming,
		bool isSpellCheckEnabled,
		IFontCacheUpdateListener fontListener,
		bool includeTrailingWhitespaceInMeasurement,
		float defaultTabStop,
		ParagraphLayoutInfo? endingParagraphLayout,
		TextAlignment? endingParagraphAlignment,
		Brush? defaultForeground,
		bool alignmentIncludesTrailingWhitespace,
		bool ignoreTrailingCharacterSpacing,
		out Size calculatedSize,
		ShapingCache? shapingCache = null,
		bool suppressEndingNewLineLine = false,
		in UnicodeTextOptions options = default,
		IParsedText? previousLayout = null) // the layout this one replaces, whose shaping is reused if made from the same inputs; null not to keep this one's
	{
		CI.Assert(maxLines >= 0);
		var resumeIndex = options.ResumeIndex;
		var forcedEllipsisLine = options.ForcedEllipsisLine ?? -1;
		var trimmingWidth = options.TrimmingWidth ?? (float)availableSize.Width;
		var inlineContainers = options.InlineContainers;
		_endingParagraphLayout = endingParagraphLayout;
		_endingParagraphAlignment = endingParagraphAlignment;
		_defaultForeground = defaultForeground;
		_alignmentIncludesTrailingWhitespace = alignmentIncludesTrailingWhitespace;
		_flowRightToLeft = flowDirection is FlowDirection.RightToLeft;
		if (textAlignment is TextAlignment.DetectFromContent)
		{
			textAlignment = null;
		}
		var tabStopWidth = defaultTabStop > 0 ? defaultTabStop : FallbackTabStopWidth;

		ShapedText shaped;
		ShapedText.FreshShaping? fresh;
		// The size of an InlineUIContainer is measured when shaping, so a shaping that holds one isn't reused.
		if (previousLayout is not null && inlines is Inline[] inlineArray && inlineContainers is null)
		{
			shaped = ShapedText.GetOrCreate(previousLayout is UnicodeText previous ? previous._shapedText : null, inlineArray, flowDirection, fontListener, shapingCache, options.PreviousLayoutIsCurrent, out fresh);
			_shapedText = shaped.IsReusable ? shaped : null;
		}
		else
		{
			shaped = ShapedText.CreateOnce(inlines, flowDirection, fontListener, shapingCache, inlineContainers, resumeIndex, out fresh);
			_shapedText = null;
		}
		using var freshBiDi = fresh?.BiDi ?? default;

		_text = shaped.Text;
		_hyperlinkRanges = shaped.HyperlinkRanges;
		_runBreaks = shaped.RunBreaks;
		_wordBoundaries = shaped.WordBoundaries;
		var inlineObjects = shaped.InlineObjects;
		var paragraphAlignments = shaped.ParagraphAlignments;
		var paragraphLayouts = shaped.ParagraphLayouts;
		if ((uint)resumeIndex > (uint)_text.Length)
		{
			ThrowResumeIndexOutsideText(resumeIndex, _text.Length);
		}
		if (_text.Length == 0)
		{
			_lines = [];
			_firstResumedLine = 0;
			_defaultFontDetails = defaultFontDetails;
			_rtl = flowDirection is FlowDirection.RightToLeft;
			_textAlignment = textAlignment ?? TextAlignment.Left;
			var (naturalHeight, naturalBaseline) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, defaultFontDetails, false, true);
			_endingNewLineLineHeight = endingParagraphLayout is null
				? naturalHeight
				: ApplyLineSpacingRule(naturalHeight, endingParagraphLayout);
			_endingLineContentTop = endingParagraphLayout?.SpaceBefore ?? 0;
			_endingLineBaselineOffset = naturalBaseline + (_endingNewLineLineHeight.Value - naturalHeight) / 2;
			calculatedSize = new Size(
				GetParagraphLeftInset(endingParagraphLayout, firstLine: true) + GetParagraphRightInset(endingParagraphLayout, firstLine: true),
				_endingLineContentTop + _endingNewLineLineHeight.Value + (endingParagraphLayout?.SpaceAfter ?? 0));
			_availableSize = availableSize;
			_layoutUsesAvailableWidth = _rtl // caret placement
				|| AlignmentDependsOnWidth(_textAlignment)
				|| endingParagraphAlignment is not null
				|| endingParagraphLayout is not null;
			_xyTable = [];
			_clusters = [];
			_placements = null;
			_ellipses = null;
			_prefixSummedWidths = [];
			_inlineObjects = null;
			_tabLeaders = null;
			_clustersInLogicalOrder = [];
			_glyphs = shaped.Glyphs;
			_ellipsisGlyphs = null;
			_bidiBreaks = [];
			(_minWidth, _maxWidthExclusive, _minHeight, _maxHeightExclusive) = (0, float.PositiveInfinity, 0, double.PositiveInfinity);
			return;
		}

		var lineOpportunityBreaks = shaped.GetLineOpportunityBreaks(textWrapping, textTrimming);
		if (resumeIndex > 0)
		{
			// The line before the resume index ends there, as it did in the layout that broke there. The breaks are the
			// shaping's, shared with other layouts of the text, so this layout takes a copy.
			var resumeBreak = lineOpportunityBreaks.BinarySearch(resumeIndex);
			if (resumeBreak < 0)
			{
				lineOpportunityBreaks = new List<int>(lineOpportunityBreaks);
				lineOpportunityBreaks.Insert(~resumeBreak, resumeIndex);
			}
		}
		_bidiBreaks = shaped.BidiBreaks;
		var trivialLtr = shaped.TrivialLtr;
		_rtl = shaped.Rtl;
		textAlignment ??= shaped.AlignmentFromText;
		// The per-line reordering below reads the paragraph bidi, which isn't kept with the shaping (it's native): a fresh
		// shaping has just opened one, otherwise it is opened again here.
		using var reusedShapingBiDi = trivialLtr || fresh is not null ? default : ParagraphBiDi.Create(_text, _runBreaks, flowDirection);
		var bidi = fresh is not null ? freshBiDi.Handle : reusedShapingBiDi.Handle;
		// Null when ICU reads _text itself; otherwise the index in ICU's text of each index in _text (see ParagraphBiDi.Create).
		var textToBidi = fresh is not null ? freshBiDi.TextToBidi : reusedShapingBiDi.TextToBidi;

		ParagraphBidiResolvedForTests?.Invoke(_text.Length);

		_glyphs = shaped.Glyphs;
		// Line breaking changes the clusters (tab widths, justification), so the layout breaks a pooled copy into lines (a
		// fresh shaping's own buffer), then keeps the clusters of the lines in visual order (see _clusters).
		Cluster[] clusterBreaks;
		int clusterBreakCount;
		if (fresh is { } freshShaping)
		{
			(clusterBreaks, clusterBreakCount) = (freshShaping.Clusters, freshShaping.ClusterCount);
		}
		else
		{
			var shapedClusters = shaped.Clusters;
			clusterBreakCount = shapedClusters.Length;
			clusterBreaks = ArrayPool<Cluster>.Shared.Rent(clusterBreakCount);
			shapedClusters.AsSpan().CopyTo(clusterBreaks);
		}

		if (resumeIndex > 0 && resumeIndex < _text.Length)
		{
			ValidateResumeIndex(_text, clusterBreaks.AsSpan(0, clusterBreakCount), resumeIndex);
		}

		Dictionary<int, global::Microsoft.UI.Text.TabLeader>? tabLeaders = null;
		// Narrowed by each size comparison below that can change the layout (see TryReuseForSize). Starting at 0, they never
		// take a negative size (arranged with a Padding larger than the final size), which is laid out again.
		float minWidth = 0, maxWidthExclusive = float.PositiveInfinity;
		double minHeight = 0, maxHeightExclusive = double.PositiveInfinity;
		var lines = new List<Line>();
		{ // line breaking
			float lineWidth = 0;
			float lineWidthWithoutTrailingSpaces = 0;
			int currentLineEnd = -1;
			var currentLineClusterLast = -1;
			FontDetails? maxHeightFontDetailsInCurrentLine = null;
			// a "chunk" is a contiguous sequence of clusters with no line breaking opportunities that is being tested as a potential addition to the current line.
			float chunkUnderTestWidth = 0;
			float chunkUnderTestTrailingSpaceWidth = 0;
			bool chunkUnderTestContainsOnlyWhitespace = true;
			FontDetails? maxHeightFontDetailsInChunkUnderTest = null;
			// Paragraph layout indent tracking: effective width = availableSize.Width - indents
			int paragraphLayoutIndex = 0;
			bool isFirstLineOfCurrentParagraph = true;
			float effectiveAvailableWidth = (float)availableSize.Width;
			var text = _text;
			float GetEffectiveAvailableWidth(ParagraphLayoutInfo layout, bool firstLine)
				=> Math.Max(0, (float)availableSize.Width
					- GetParagraphLeftInset(layout, firstLine)
					- GetParagraphRightInset(layout, firstLine));
			if (paragraphLayouts is not null && paragraphLayouts.Count > 0)
			{
				var pl = paragraphLayouts[0].layout;
				effectiveAvailableWidth = GetEffectiveAvailableWidth(pl, firstLine: true);
			}
			var currentClusterBreak = 0;
			// The clusters are passed, not captured: the loop below would read a captured local from memory.
			(float width, global::Microsoft.UI.Text.TabLeader leader) GetTabMetrics(float currentX, Cluster[] clusters, int clusterEnd, int tabCluster)
			{
				var layout = paragraphLayouts is not null && paragraphLayouts.Count > 0
					? paragraphLayouts[paragraphLayoutIndex].layout
					: null;
				if (layout?.Tabs.Length > 0)
				{
					float? fullFieldWidth = null;
					float? decimalFieldWidth = null;
					foreach (var tab in layout.Tabs)
					{
						var fieldWidth = tab.Alignment switch
						{
							global::Microsoft.UI.Text.TabAlignment.Center => (fullFieldWidth ??= MeasureFollowingTabField(clusters, clusterEnd, tabCluster, stopAtDecimal: false)) / 2,
							global::Microsoft.UI.Text.TabAlignment.Right => fullFieldWidth ??= MeasureFollowingTabField(clusters, clusterEnd, tabCluster, stopAtDecimal: false),
							global::Microsoft.UI.Text.TabAlignment.Decimal => decimalFieldWidth ??= MeasureFollowingTabField(clusters, clusterEnd, tabCluster, stopAtDecimal: true),
							_ => 0,
						};
						var width = tab.Position - currentX - fieldWidth;
						if (width > 0)
						{
							return (width, tab.Leader);
						}
					}
				}

				return (((int)(currentX / tabStopWidth) + 1) * tabStopWidth - currentX, global::Microsoft.UI.Text.TabLeader.Spaces);
			}

			float MeasureFollowingTabField(Cluster[] clusters, int clusterEnd, int tabCluster, bool stopAtDecimal)
			{
				var width = 0f;
				var count = 0;
				// Bound lookahead so malformed or very large documents cannot turn one tab into an
				// unbounded layout scan. Bar tabs use left-tab placement because UnicodeText has no
				// independent paragraph-rule primitive.
				for (var index = tabCluster + 1; index < clusterEnd && count++ < 4096; index++)
				{
					ref readonly var cluster = ref clusters[index];
					if (cluster.containsTab || IsLineBreak(text, cluster.end))
					{
						break;
					}
					if (stopAtDecimal)
					{
						var clusterText = text.AsSpan(cluster.start, cluster.end - cluster.start);
						if (clusterText.IndexOfAny('.', ',') >= 0)
						{
							break;
						}
					}
					width += cluster.width;
				}
				return width;
			}
			// After emitting a line, update effective width for paragraph indents.
			void UpdateEffectiveWidthAfterLine(int lineEnd)
			{
				if (paragraphLayouts is null)
				{
					return;
				}
				// Advance paragraph layout index if needed
				while (paragraphLayoutIndex < paragraphLayouts.Count - 1 && paragraphLayouts[paragraphLayoutIndex].end <= lineEnd)
				{
					paragraphLayoutIndex++;
				}
				isFirstLineOfCurrentParagraph = global::Microsoft.UI.Text.TextUnitNavigation.IsParagraphBreakAt(text, lineEnd);
				var pl = paragraphLayouts[paragraphLayoutIndex].layout;
				effectiveAvailableWidth = GetEffectiveAvailableWidth(pl, isFirstLineOfCurrentParagraph);
			}
			for (var lineOpportunityBreakIndex = 0; lineOpportunityBreakIndex < lineOpportunityBreaks.Count; lineOpportunityBreakIndex++)
			{
				while (currentClusterBreak < clusterBreakCount && clusterBreaks[currentClusterBreak].end <= lineOpportunityBreaks[lineOpportunityBreakIndex])
				{
					ref var currentCluster = ref clusterBreaks[currentClusterBreak];
					var oldValues = (chunkUnderTestWidth, chunkUnderTestTrailingSpaceWidth, maxHeightFontDetailsInChunkUnderTest, chunkUnderTestContainsOnlyWhitespace);

					var tabMetrics = currentCluster.containsTab
						? GetTabMetrics(lineWidth + chunkUnderTestWidth, clusterBreaks, clusterBreakCount, currentClusterBreak)
						: default;
					var clusterWidth = currentCluster.containsTab
						? tabMetrics.width
						: currentCluster.width;

					chunkUnderTestWidth += clusterWidth;
					if (currentCluster is { containsOnlyWhitespace: true, containsTab: false })
					{
						chunkUnderTestTrailingSpaceWidth += clusterWidth;
					}
					else
					{
						chunkUnderTestTrailingSpaceWidth = 0;
					}

					chunkUnderTestContainsOnlyWhitespace &= currentCluster is { containsOnlyWhitespace: true, containsTab: false };

					if (maxHeightFontDetailsInChunkUnderTest is null || maxHeightFontDetailsInChunkUnderTest.LineHeight < currentCluster.fontDetails.LineHeight)
					{
						maxHeightFontDetailsInChunkUnderTest = currentCluster.fontDetails;
					}

					// The text before the resume index was laid out by a previous layout, so it never wraps here.
					var beforeResumeIndex = resumeIndex > 0 && currentCluster.end <= resumeIndex;
					if (textWrapping is TextWrapping.Wrap && !beforeResumeIndex && IsGreater(chunkUnderTestWidth - chunkUnderTestTrailingSpaceWidth, effectiveAvailableWidth, ref minWidth, ref maxWidthExclusive))
					{
						// The chunk being built can't fit on an empty line on its own — we have to break mid-chunk.
						// If it can fit on a line, then it will be moved as a whole to the next line during the
						// line breaking opportunity check below.
						if (currentLineEnd != -1)
						{
							// If anything is already committed on the current line, flush it first so the chunk starts on a fresh line.
							var (currentLineH, currentLineB) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, maxHeightFontDetailsInCurrentLine!, lines.Count == 0, false);
							lines.Add(new Line(lines.Count == 0 ? 0 : lines[^1].end, currentLineEnd, lines.Count == 0 ? 0 : lines[^1].clusterLast + 1, currentLineClusterLast, lineWidth, lineWidthWithoutTrailingSpaces, currentLineH, currentLineB));
							UpdateEffectiveWidthAfterLine(currentLineEnd);
						}

						float width;
						float widthWithoutTrailingSpaces;
						FontDetails fontDetails;
						int end;
						int clusterLast;
						if (oldValues.maxHeightFontDetailsInChunkUnderTest is null) // this cluster is the only cluster in the chunk
						{
							width = chunkUnderTestWidth;
							widthWithoutTrailingSpaces = chunkUnderTestWidth - chunkUnderTestTrailingSpaceWidth;
							fontDetails = maxHeightFontDetailsInChunkUnderTest;
							end = currentCluster.end;
							clusterLast = currentClusterBreak;
							if (currentCluster.containsTab)
							{
								// commit the final computed width of this tab stop
								currentCluster.width = clusterWidth;
								if (tabMetrics.leader != global::Microsoft.UI.Text.TabLeader.Spaces)
								{
									(tabLeaders ??= new())[currentCluster.start] = tabMetrics.leader;
								}
							}
						}
						else
						{
							width = oldValues.chunkUnderTestWidth;
							widthWithoutTrailingSpaces = oldValues.chunkUnderTestWidth - oldValues.chunkUnderTestTrailingSpaceWidth;
							fontDetails = oldValues.maxHeightFontDetailsInChunkUnderTest!;
							end = currentCluster.start;
							clusterLast = currentClusterBreak - 1;
						}

						var (h, b) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, fontDetails, lines.Count == 0, false);
						lines.Add(new Line(lines.Count == 0 ? 0 : lines[^1].end, end, lines.Count == 0 ? 0 : lines[^1].clusterLast + 1, clusterLast, width, widthWithoutTrailingSpaces, h, b));
						UpdateEffectiveWidthAfterLine(end);
						lineWidth = 0;
						lineWidthWithoutTrailingSpaces = 0;
						currentLineEnd = -1;
						currentLineClusterLast = -1;
						maxHeightFontDetailsInCurrentLine = null;
						chunkUnderTestWidth = 0;
						chunkUnderTestTrailingSpaceWidth = 0;
						chunkUnderTestContainsOnlyWhitespace = true;
						maxHeightFontDetailsInChunkUnderTest = null;

						if (oldValues.maxHeightFontDetailsInChunkUnderTest is null)
						{
							currentClusterBreak++;
							continue;
						}
						lineOpportunityBreakIndex--;
						break;
					}

					// cannot break line mid cluster, so only consider this a line break opportunity if the cluster ends with a line break opportunity
					// A mandatory line break cannot occur mid cluster
					// WinUI can always break after tabs, even in scenarios where ICU doesn't consider it a line break opportunity, so we follow suit
					if (currentCluster.end == lineOpportunityBreaks[lineOpportunityBreakIndex] || currentCluster.containsTab)
					{
						// The width only matters, and so only narrows the reuse range, where the line can break.
						if (textWrapping is not TextWrapping.NoWrap
							&& currentLineEnd != -1
							&& !beforeResumeIndex
							&& IsGreater(lineWidth + chunkUnderTestWidth - chunkUnderTestTrailingSpaceWidth, effectiveAvailableWidth, ref minWidth, ref maxWidthExclusive))
						{
							var (h, b) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, maxHeightFontDetailsInCurrentLine!, lines.Count == 0, false);
							lines.Add(new Line(lines.Count == 0 ? 0 : lines[^1].end, currentLineEnd, lines.Count == 0 ? 0 : lines[^1].clusterLast + 1, currentLineClusterLast, lineWidth, lineWidthWithoutTrailingSpaces, h, b));
							UpdateEffectiveWidthAfterLine(currentLineEnd);
							lineWidth = 0;
							lineWidthWithoutTrailingSpaces = 0;
							maxHeightFontDetailsInCurrentLine = null;
							currentLineEnd = -1;
							currentLineClusterLast = -1;
							if (currentCluster.containsTab) // each "chunk" contains at most one tab, and always at the end
							{
								// recalculate the width of the tab
								chunkUnderTestWidth -= clusterWidth;
								tabMetrics = GetTabMetrics(chunkUnderTestWidth, clusterBreaks, clusterBreakCount, currentClusterBreak);
								clusterWidth = tabMetrics.width;
								chunkUnderTestWidth += clusterWidth;
							}
						}

						currentLineEnd = currentCluster.end;
						currentLineClusterLast = currentClusterBreak;
						lineWidth += chunkUnderTestWidth;
						if (!chunkUnderTestContainsOnlyWhitespace)
						{
							lineWidthWithoutTrailingSpaces = lineWidth - chunkUnderTestTrailingSpaceWidth;
						}
						if (maxHeightFontDetailsInCurrentLine is null || maxHeightFontDetailsInCurrentLine.LineHeight < maxHeightFontDetailsInChunkUnderTest.LineHeight)
						{
							maxHeightFontDetailsInCurrentLine = maxHeightFontDetailsInChunkUnderTest;
						}

						chunkUnderTestWidth = 0;
						chunkUnderTestTrailingSpaceWidth = 0;
						chunkUnderTestContainsOnlyWhitespace = true;
						maxHeightFontDetailsInChunkUnderTest = null;

						if (currentCluster.containsTab) // each "chunk" contains at most one tab, and always at the end
						{
							// commit the final computed width of this tab stop
							currentCluster.width = clusterWidth;
							if (tabMetrics.leader != global::Microsoft.UI.Text.TabLeader.Spaces)
							{
								(tabLeaders ??= new())[currentCluster.start] = tabMetrics.leader;
							}
						}

						// The text end is flushed below, as the last line.
						if (IsLineBreak(_text, currentCluster.end)
							|| (currentCluster.end == resumeIndex && resumeIndex < _text.Length))
						{
							var (h, b) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, maxHeightFontDetailsInCurrentLine, lines.Count == 0, false);
							lines.Add(new Line(lines.Count == 0 ? 0 : lines[^1].end, currentLineEnd, lines.Count == 0 ? 0 : lines[^1].clusterLast + 1, currentLineClusterLast, lineWidth, lineWidthWithoutTrailingSpaces, h, b));
							UpdateEffectiveWidthAfterLine(currentLineEnd);
							lineWidth = 0;
							lineWidthWithoutTrailingSpaces = 0;
							maxHeightFontDetailsInCurrentLine = null;
							currentLineEnd = -1;
							currentLineClusterLast = -1;
						}

						if (currentCluster.end == _text.Length && currentLineEnd != -1)
						{
							var (h, b) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, maxHeightFontDetailsInCurrentLine ?? defaultFontDetails, lines.Count == 0, true);
							lines.Add(new Line(lines.Count == 0 ? 0 : lines[^1].end, currentLineEnd, lines.Count == 0 ? 0 : lines[^1].clusterLast + 1, currentLineClusterLast, lineWidth, lineWidthWithoutTrailingSpaces, h, b));
						}
					}

					currentClusterBreak++;
				}
			}
		}

		if (shaped.HasBaselineOffsets)
		{
			AdjustLinesForBaselineOffsets(lines, clusterBreaks, _runBreaks);
		}
		if (inlineObjects is not null)
		{
			AdjustLinesForInlineObjects(lines, clusterBreaks, inlineObjects);
		}
		if (paragraphAlignments is not null)
		{
			ApplyParagraphAlignments(lines, paragraphAlignments);
		}
		if (paragraphLayouts is not null)
		{
			ApplyParagraphLayouts(lines, paragraphLayouts, _text);
		}
		if (ignoreTrailingCharacterSpacing)
		{
			RemoveTrailingCharacterSpacing(lines, clusterBreaks, _text, _runBreaks, inlineObjects);
		}
		ApplyParagraphJustification(lines, clusterBreaks, _text, (float)availableSize.Width, textAlignment!.Value);

		var firstResumedLine = 0;
		while (resumeIndex > 0 && firstResumedLine < lines.Count && lines[firstResumedLine].start < resumeIndex)
		{
			firstResumedLine++;
		}
		if (options.ForcedEllipsisLine is { } forcedLine && forcedLine < firstResumedLine)
		{
			ThrowForcedEllipsisLineBeforeResume(forcedLine, firstResumedLine);
		}

		var textEndsInLineBreak = IsLineBreak(_text, _text.Length);
		// Lines that do not fit the available height are dropped below, so the height only matters past one line.
		_layoutUsesAvailableHeight = lines.Count + (textEndsInLineBreak ? 1 : 0) > 1;
		var (terminalNaturalHeight, terminalNaturalBaseline) = GetLineHeightAndBaselineOffset(textLineBounds, lineStackingStrategy, lineHeight, defaultFontDetails, false, true);
		var terminalEffectiveHeight = endingParagraphLayout is null
			? terminalNaturalHeight
			: ApplyLineSpacingRule(terminalNaturalHeight, endingParagraphLayout);
		var terminalBlockHeight = (endingParagraphLayout?.SpaceBefore ?? 0)
			+ terminalEffectiveHeight
			+ (endingParagraphLayout?.SpaceAfter ?? 0);
		float totalHeight = 0;
		int nextTrimPointLookupStart = 0;
		var endedEarly = false;
		List<Glyph>? ellipsisGlyphs = null;
		// The ellipsis of each line that has one, in line order: it follows the line's last cluster.
		List<Cluster>? ellipses = null;
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			totalHeight += GetLineBlockHeight(line);
			var nextLineHeight = lineIndex < lines.Count - 1
				? GetLineBlockHeight(lines[lineIndex + 1])
				: textEndsInLineBreak
					? terminalBlockHeight
					: 0;
			var actualLineCount = lines.Count + (textEndsInLineBreak ? 1 : 0);
			var isEarlyLastLine = (maxLines > 0 && maxLines < actualLineCount && lineIndex == maxLines - 1)
				|| (lineIndex < actualLineCount - 1 && IsGreater(nextLineHeight + totalHeight, availableSize.Height, ref minHeight, ref maxHeightExclusive))
				|| lineIndex == forcedEllipsisLine;

			var lineWidth = line.width;
			var lastClusterIncludedInLine = line.clusterLast;
			var trimAvailableWidth = line.paragraphLayout is { } trimPl
				? Math.Max(0, trimmingWidth
					- GetParagraphLeftInset(trimPl, line.isFirstLineOfParagraph)
					- GetParagraphRightInset(trimPl, line.isFirstLineOfParagraph))
				: trimmingWidth;
			if (textTrimming is TextTrimming.CharacterEllipsis or TextTrimming.WordEllipsis
				&& lineIndex >= firstResumedLine // the unwrapped lines of a previous layout
				&& (isEarlyLastLine || IsGreater(line.widthWithoutTrailingSpaces, trimAvailableWidth, ref minWidth, ref maxWidthExclusive)))
			{
				IEnumerable<int> possibleTrimPoints;
				if (textTrimming is TextTrimming.WordEllipsis)
				{
					(possibleTrimPoints, nextTrimPointLookupStart) = EnumeratePossibleWordTrimmingBreaks(line, clusterBreaks, lineOpportunityBreaks, nextTrimPointLookupStart);
				}
				else
				{
					possibleTrimPoints = EnumeratePossibleCharacterTrimmingBreaks(line);
				}

				using var enumerator = possibleTrimPoints.GetEnumerator();
				var hasMore = enumerator.MoveNext();
				while (hasMore)
				{
					var trimPoint = enumerator.Current;
					hasMore = enumerator.MoveNext();

					// don't add ellipsis after white space, include the whitespace in the trimmed-out portion instead
					while (clusterBreaks[trimPoint] is { containsOnlyWhitespace: true, containsTab: false } && clusterBreaks[trimPoint].start > line.start)
					{
						trimPoint--;
						if (hasMore && enumerator.Current == trimPoint)
						{
							hasMore = enumerator.MoveNext();
						}
					}

					while (lastClusterIncludedInLine != trimPoint)
					{
						lineWidth -= clusterBreaks[lastClusterIncludedInLine].width;
						lastClusterIncludedInLine--;
					}

					var trimFontDetails = clusterBreaks[trimPoint].fontDetails;
					if (!trimFontDetails.FontHandle.ContainsGlyph(HorizontalEllipsis[0]))
					{
						trimFontDetails = GetFallbackFont(HorizontalEllipsis[0], trimFontDetails.FontSize, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, fontListener, out _) ?? trimFontDetails;
					}
					// This can be cached and reused across trim points, but it's not expected to be a hotspot.
					var trimGlyphRun = trimFontDetails.FontHandle.Shape(HorizontalEllipsis, TextDirection.LeftToRight);
					float ellipsisWidth = 0;
					for (var i = 0; i < trimGlyphRun.Count; i++)
					{
						ellipsisWidth += trimGlyphRun.Advances[i];
					}
					if (!hasMore || !IsGreater(lineWidth + ellipsisWidth, trimAvailableWidth, ref minWidth, ref maxWidthExclusive))
					{
						(trimPoint, lineWidth) = KeepOverflowingObject(inlineObjects, line, clusterBreaks, trimPoint, lineWidth);

						ellipsisGlyphs ??= new List<Glyph>(trimGlyphRun.Count);
						var ellipsisGlyphStart = ellipsisGlyphs.Count;
						for (var i = 0; i < trimGlyphRun.Count; i++)
						{
							ellipsisGlyphs.Add(new Glyph(trimGlyphRun.Glyphs[i], trimGlyphRun.Advances[i], trimGlyphRun.Offsets[i].X, trimGlyphRun.Offsets[i].Y));
						}

						var ellipsisCluster = new Cluster(
							clusterBreaks[trimPoint].end,
							isEarlyLastLine ? _text.Length : line.end,
							ellipsisGlyphStart,
							ellipsisGlyphs.Count,
							ellipsisWidth,
							trimFontDetails,
							ellipsisWidth,
							-1,
							false,
							false,
							line.paragraphLayout?.RightToLeft ?? _rtl);
						(ellipses ??= []).Add(ellipsisCluster);
						lines[lineIndex] = line = line with { clusterLast = trimPoint, widthWithoutTrailingSpaces = lineWidth + ellipsisWidth, width = lineWidth + ellipsisWidth, hasEllipsis = true, end = ellipsisCluster.end };
						break;
					}
				}
			}

			if (isEarlyLastLine)
			{
				lines = lines[..(lineIndex + 1)];
				endedEarly = true;
				break;
			}
		}
		_ellipsisGlyphs = ellipsisGlyphs;

		var hasEndingParagraphLine = !suppressEndingNewLineLine
			&& !endedEarly
			&& lines[^1].end == _text.Length
			&& textEndsInLineBreak;
		if (hasEndingParagraphLine)
		{
			_endingNewLineLineHeight = terminalEffectiveHeight;
			_endingLineBaselineOffset = terminalNaturalBaseline + (terminalEffectiveHeight - terminalNaturalHeight) / 2;
		}
		else
		{
			_endingNewLineLineHeight = null;
			_endingLineBaselineOffset = 0;
		}

		float maxLineWidth = 0;
		Dictionary<(IFont font, string text), MarkerShape>? markerShapes = null;
		// The clusters of the lines kept: a layout that ended early keeps only some of the text's, and a trimmed line
		// keeps some of its own and an ellipsis.
		var keptClusterCount = 0;
		foreach (ref readonly var line in CollectionsMarshal.AsSpan(lines))
		{
			keptClusterCount += line.clusterLast - line.clusterStart + (line.hasEllipsis ? 2 : 1);
		}
		// Only the line breaking changes clusters, and only their width, so a layout of a shaping it can reuse places the
		// shaping's clusters rather than copy them; a shaping used once is the layout's own.
		var sharedClusters = _shapedText?.Clusters;
		var clusters = sharedClusters is null ? new Cluster[keptClusterCount] : null;
		var placements = sharedClusters is null ? null : new PlacedCluster[keptClusterCount];
		var clustersInLogicalOrder = new int[keptClusterCount];
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			var paragraphLeft = line.paragraphLayout is { } widthLayout
				? GetParagraphLeftInset(widthLayout, line.isFirstLineOfParagraph)
				: 0;
			var paragraphRight = line.paragraphLayout is { } rightLayout ? GetParagraphRightInset(rightLayout, line.isFirstLineOfParagraph) : 0;
			var measuredLineRight = paragraphLeft + (includeTrailingWhitespaceInMeasurement ? line.width : line.widthWithoutTrailingSpaces) + paragraphRight;
			if (line is { isFirstLineOfParagraph: true, paragraphLayout: { IsList: true, MarkerText.Length: > 0 } markerLayout })
			{
				var markerBounds = GetMarkerShape(ref markerShapes, clusterBreaks[line.clusterStart].fontDetails.FontHandle, markerLayout.MarkerText).Ink;
				var markerAnchor = GetParagraphMarkerAnchor(markerLayout, (float)availableSize.Width);
				var markerRight = markerLayout.MarkerAlignment switch
				{
					global::Microsoft.UI.Text.MarkerAlignment.Left => markerAnchor + markerBounds.Width,
					global::Microsoft.UI.Text.MarkerAlignment.Center => markerAnchor + markerBounds.Width / 2,
					_ => markerAnchor,
				};
				measuredLineRight = Math.Max(measuredLineRight, (float)markerRight);
			}
			maxLineWidth = Math.Max(maxLineWidth, measuredLineRight);
		}
		if (hasEndingParagraphLine)
		{
			var endingWidth = GetParagraphLeftInset(endingParagraphLayout, firstLine: true)
				+ GetParagraphRightInset(endingParagraphLayout, firstLine: true);
			if (endingParagraphLayout is { IsList: true, MarkerText.Length: > 0 } endingMarkerLayout)
			{
				var markerBounds = GetMarkerShape(ref markerShapes, defaultFontDetails.FontHandle, endingMarkerLayout.MarkerText).Ink;
				var markerAnchor = GetParagraphMarkerAnchor(endingMarkerLayout, (float)availableSize.Width);
				var markerRight = endingMarkerLayout.MarkerAlignment switch
				{
					global::Microsoft.UI.Text.MarkerAlignment.Left => markerAnchor + markerBounds.Width,
					global::Microsoft.UI.Text.MarkerAlignment.Center => markerAnchor + markerBounds.Width / 2,
					_ => markerAnchor,
				};
				endingWidth = Math.Max(endingWidth, (float)markerRight);
			}
			maxLineWidth = Math.Max(maxLineWidth, endingWidth);
		}

		// Each line's clusters, into visual order: each is written once, and the logical-order table points where it lands.
		// One line bidi object (ICU reuses it for each ubidi_setLine) and one set of buffers serve every line.
		var lineBidi = trivialLtr ? IntPtr.Zero : ICU.GetMethod<ICU.ubidi_open>()();
		using var lineBidiDisposable = new DisposableStruct<IntPtr>(static bidi =>
		{
			if (bidi != IntPtr.Zero)
			{
				ICU.GetMethod<ICU.ubidi_close>()(bidi);
			}
		}, lineBidi);
		var ellipsisIndex = 0;
		var lineStart = 0;
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			// The line's clusters in logical order, and its ellipsis.
			var logicalClusters = clusterBreaks.AsSpan(line.clusterStart, line.clusterLast - line.clusterStart + 1);
			var clusterCount = logicalClusters.Length;
			var lineEllipsis = line.hasEllipsis ? ellipsisIndex++ : -1;
			Cluster? ellipsisValue = line.hasEllipsis ? ellipses![lineEllipsis] : null;
			var lineClusterCount = clusterCount + (line.hasEllipsis ? 1 : 0);
			lines[lineIndex] = line with { clusterStart = lineStart, clusterLast = lineStart + lineClusterCount - 1 };

			if (trivialLtr)
			{
				// Pure-LTR line: visual order == logical order, so the ICU line-BiDi reordering is an identity. Shaping
				// leaves every cluster left-to-right.
				if (placements is null)
				{
					logicalClusters.CopyTo(clusters!.AsSpan(lineStart));
				}
				else
				{
					for (var index = 0; index < clusterCount; index++)
					{
						placements[lineStart + index] = new() { cluster = line.clusterStart + index, width = logicalClusters[index].width };
					}
				}
				if (ellipsisValue is { } ltrEllipsis)
				{
					PlaceEllipsis(clusters, placements, lineStart + clusterCount, ltrEllipsis with { rtl = false }, lineEllipsis);
				}
				for (var indexInLine = 0; indexInLine < lineClusterCount; indexInLine++)
				{
					clustersInLogicalOrder[lineStart + indexInLine] = lineStart + indexInLine;
				}
				lineStart += lineClusterCount;
				continue;
			}
			var lineRtl = line.paragraphLayout?.RightToLeft ?? _rtl;
			var limit = ellipsisValue?.start ?? logicalClusters[^1].end;
			// ubidi_setLine rejects a line that crosses an ICU paragraph. Each of those ends at a hard line break (see
			// ParagraphBiDi.Create), so a line lies in one, and in ICU's copy the line ends right after its last
			// character: an embedding character that follows may belong to the next paragraph.
			var bidiLineStart = ToBidiIndex(textToBidi, line.start);
			var bidiLineLimit = limit > line.start ? ToBidiIndex(textToBidi, limit - 1) + 1 : bidiLineStart;
			ICU.GetMethod<ICU.ubidi_setLine>()(bidi, bidiLineStart, bidiLineLimit, lineBidi, out var setLineErrorCode);
			ICU.CheckErrorCode<ICU.ubidi_setLine>(setLineErrorCode);

			// Read before the map: ubidi_getLevels sets the whitespace that ends the line to the paragraph's level (UAX #9
			// L1), and a map read before it can leave that whitespace out of order when an embedding opens inside it.
			var levels = ICU.GetMethod<ICU.ubidi_getLevels>()(lineBidi, out var getLevelsErrorCode);
			ICU.CheckErrorCode<ICU.ubidi_getLevels>(getLevelsErrorCode);
			var levelsSpan = new Span<byte>(levels.ToPointer(), bidiLineLimit - bidiLineStart);

			// Levels that are all even read in logical order, and all odd in reverse: of the reversals UAX #9 rule L2 makes
			// at each level, one at an even level takes the same characters as the odd one beside it. Only a line of both
			// directions needs ICU's map.
			var levelParity = levelsSpan.IsEmpty ? 0 : levelsSpan[0] & 1;
			var bothDirections = false;
			for (var index = 1; index < levelsSpan.Length; index++)
			{
				if ((levelsSpan[index] & 1) != levelParity)
				{
					bothDirections = true;
					break;
				}
			}

			// The ellipsis ends the line on its side: a right-to-left line starts with it.
			var visualStart = line.hasEllipsis && lineRtl ? 1 : 0;

			// visualOrder holds the logical index of the cluster at each visual position; visualPositions is its inverse.
			var visualPositions = ArrayPool<int>.Shared.Rent(clusterCount);
			var visualOrder = ArrayPool<int>.Shared.Rent(clusterCount);
			if (bothDirections)
			{
				// Sorted by the visual index of each cluster's first character, distinct for distinct clusters.
				var logicalToVisualMap = ArrayPool<int>.Shared.Rent(bidiLineLimit - bidiLineStart);
				fixed (int* logicalToVisualMapPtr = logicalToVisualMap)
				{
					ICU.GetMethod<ICU.ubidi_getLogicalMap>()(lineBidi, (IntPtr)logicalToVisualMapPtr, out var getLogicalMapErrorCode);
					ICU.CheckErrorCode<ICU.ubidi_getLogicalMap>(getLogicalMapErrorCode);
				}
				for (var index = 0; index < clusterCount; index++)
				{
					visualPositions[index] = logicalToVisualMap[ToBidiIndex(textToBidi, logicalClusters[index].start) - bidiLineStart];
					visualOrder[index] = index;
				}
				ArrayPool<int>.Shared.Return(logicalToVisualMap);
				visualPositions.AsSpan(0, clusterCount).Sort(visualOrder.AsSpan(0, clusterCount));
			}
			else
			{
				for (var position = 0; position < clusterCount; position++)
				{
					visualOrder[position] = levelParity == 0 ? position : clusterCount - 1 - position;
				}
			}
			for (var position = 0; position < clusterCount; position++)
			{
				var logicalIndex = visualOrder[position];
				visualPositions[logicalIndex] = position + visualStart;
				ref readonly var cluster = ref logicalClusters[logicalIndex];
				var rtl = levelsSpan[ToBidiIndex(textToBidi, cluster.start) - bidiLineStart] % 2 == 1;
				var place = lineStart + position + visualStart;
				if (placements is null)
				{
					clusters![place] = cluster with { rtl = rtl };
				}
				else
				{
					placements[place] = new() { cluster = line.clusterStart + logicalIndex, width = cluster.width, rtl = rtl };
				}
			}
			var ellipsisPosition = lineRtl ? 0 : clusterCount;
			if (ellipsisValue is { } ellipsis)
			{
				PlaceEllipsis(clusters, placements, lineStart + ellipsisPosition, ellipsis, lineEllipsis);
			}

			for (var logicalIndex = 0; logicalIndex < clusterCount; logicalIndex++)
			{
				clustersInLogicalOrder[lineStart + logicalIndex] = lineStart + visualPositions[logicalIndex];
			}
			if (line.hasEllipsis)
			{
				clustersInLogicalOrder[lineStart + clusterCount] = lineStart + ellipsisPosition;
			}
			ArrayPool<int>.Shared.Return(visualPositions);
			ArrayPool<int>.Shared.Return(visualOrder);
			lineStart += lineClusterCount;
		}
		// The references the copy holds are cleared, so the pool doesn't keep fonts alive.
		clusterBreaks.AsSpan(0, clusterBreakCount).Clear();
		ArrayPool<Cluster>.Shared.Return(clusterBreaks);

		static void PlaceEllipsis(Cluster[]? clusters, PlacedCluster[]? placements, int place, in Cluster ellipsis, int ellipsisIndex)
		{
			if (placements is null)
			{
				clusters![place] = ellipsis;
			}
			else
			{
				placements[place] = new() { cluster = ~ellipsisIndex, width = ellipsis.width, rtl = ellipsis.rtl };
			}
		}

		_xyTable = new List<(float prefixSummedHeight, Line line)>(lines.Count);
		var prefixSummedWidths = new float[keptClusterCount];
		float prefixSummedHeight = 0;
		for (var lineIdx = 0; lineIdx < lines.Count; lineIdx++)
		{
			var line = lines[lineIdx];
			prefixSummedHeight += GetLineBlockHeight(line);

			float sumUntilAfterCluster = 0;
			for (var index = line.clusterStart; index <= line.clusterLast; index++)
			{
				sumUntilAfterCluster += placements is null ? clusters![index].width : placements[index].width;
				prefixSummedWidths[index] = sumUntilAfterCluster;
			}

			_xyTable.Add((prefixSummedHeight, line));
		}
		_clusters = sharedClusters ?? clusters!;
		_placements = placements;
		_ellipses = placements is null ? null : ellipses;
		_clustersInLogicalOrder = clustersInLogicalOrder;
		_prefixSummedWidths = prefixSummedWidths;

		_lines = lines;
		_firstResumedLine = Math.Min(firstResumedLine, lines.Count);
		_markerShapes = markerShapes;
		_inlineObjects = inlineObjects;
		_tabLeaders = tabLeaders;
		_defaultFontDetails = defaultFontDetails;
		_textAlignment = textAlignment!.Value;
		_corrections = isSpellCheckEnabled ? SpellCheckingService?.SpellCheck(WordBoundaries, _text) : null;
		// Use _xyTable's final prefixSummedHeight which includes paragraph spacing
		var finalHeight = _xyTable.Count > 0 ? _xyTable[^1].prefixSummedHeight : 0;
		_endingLineContentTop = hasEndingParagraphLine
			? finalHeight + (endingParagraphLayout?.SpaceBefore ?? 0)
			: 0;
		if (hasEndingParagraphLine)
		{
			finalHeight += (endingParagraphLayout?.SpaceBefore ?? 0)
				+ _endingNewLineLineHeight!.Value
				+ (endingParagraphLayout?.SpaceAfter ?? 0);
		}
		calculatedSize = new Size(maxLineWidth, finalHeight);
		_availableSize = availableSize;
		_layoutUsesAvailableWidth = textWrapping != TextWrapping.NoWrap
			|| textTrimming != TextTrimming.None
			|| _rtl
			|| AlignmentDependsOnWidth(_textAlignment)
			|| paragraphAlignments is not null
			|| paragraphLayouts is not null
			|| endingParagraphAlignment is not null
			|| endingParagraphLayout is not null;
		if (_textAlignment is TextAlignment.Justify || paragraphAlignments is not null || paragraphLayouts is not null || endingParagraphLayout is not null)
		{
			// Justification, paragraph insets and list markers read the width itself.
			(minWidth, maxWidthExclusive) = ((float)availableSize.Width, MathF.BitIncrement((float)availableSize.Width));
		}
		(_minWidth, _maxWidthExclusive, _minHeight, _maxHeightExclusive) = (minWidth, maxWidthExclusive, minHeight, maxHeightExclusive);
	}

	/// <summary>The same layout at another available size (see <see cref="TryReuseForSize"/>).</summary>
	/// <remarks>
	/// Shares everything with <paramref name="layout"/> except the spell-check squiggles, which drawing computes at the
	/// available size. Nothing else depends on it: the word boundaries come from the text, and drawing, hit-testing, the
	/// caret and the selection compute their alignment offset from <see cref="_availableSize"/> when they run.
	/// </remarks>
	private UnicodeText(in UnicodeText layout, Size availableSize)
	{
		this = layout;
		_availableSize = availableSize;
		_spellCheckSquiggles = new();
	}

	/// <summary>
	/// This layout at another available size, if laying the text out at that size would break, trim and truncate the lines
	/// exactly as this one did. Only the alignment, which reads the size when drawing and hit-testing, then changes.
	/// </summary>
	internal bool TryReuseForSize(Size availableSize, out UnicodeText layout)
	{
		if (IsInReuseRange((float)availableSize.Width, _minWidth, _maxWidthExclusive)
			&& IsInReuseRange(availableSize.Height, _minHeight, _maxHeightExclusive))
		{
			layout = new UnicodeText(this, availableSize);
			return true;
		}

		layout = default;
		return false;
	}

	// No upper bound when no comparison overflowed: an infinite size then compares the same.
	private static bool IsInReuseRange(double value, double min, double maxExclusive)
		=> value >= min && (value < maxExclusive || double.IsPositiveInfinity(maxExclusive));

	/// <summary>
	/// <paramref name="value"/> &gt; <paramref name="limit"/>, narrowing [<paramref name="min"/>, <paramref name="maxExclusive"/>)
	/// to the limits that give the same answer.
	/// </summary>
	private static bool IsGreater(float value, float limit, ref float min, ref float maxExclusive)
	{
		if (value > limit)
		{
			maxExclusive = Math.Min(maxExclusive, value);
			return true;
		}

		min = Math.Max(min, value);
		return false;
	}

	/// <inheritdoc cref="IsGreater(float, float, ref float, ref float)"/>
	private static bool IsGreater(double value, double limit, ref double min, ref double maxExclusive)
	{
		if (value > limit)
		{
			maxExclusive = Math.Min(maxExclusive, value);
			return true;
		}

		min = Math.Max(min, value);
		return false;
	}

	// For tests: the widths TryReuseForSize accepts, and whether two layouts are one layout at different sizes.
	internal (float Min, float MaxExclusive) ReusableWidths => (_minWidth, _maxWidthExclusive);

	internal bool SharesLinesWith(in UnicodeText other) => ReferenceEquals(_lines, other._lines);

	// For tests: whether this layout keeps its shaping for the next one, and whether two layouts were made from one shaping.
	internal bool KeepsShaping => _shapedText is not null;

	internal bool SharesShapingWith(in UnicodeText other) => _shapedText is not null && ReferenceEquals(_shapedText, other._shapedText);

	// Appends a placeholder character the size of the hosted element. U+FFFC breaks on both sides (line break class CB).
	private static Dictionary<int, InlineObjectInfo> AppendInlineContainer(InlineUIContainer container, Func<InlineUIContainer, InlineObjectInfo?> measure, int resumeIndex, FlowDirection flowDirection, StringBuilder text, Dictionary<int, InlineObjectInfo>? inlineObjects, List<int> scriptBreaks, List<(int end, FontDetails fontDetails)> fontBreaks, List<RunBreak> runBreaks)
	{
		var objectStart = text.Length;
		text.Append(ObjectReplacementCharacter[0]);
		inlineObjects ??= new();
		// One before the resume index was laid out by a previous layout.
		inlineObjects[objectStart] = (objectStart >= resumeIndex ? measure(container) : null) ?? _emptyInlineObject;
		scriptBreaks.Add(objectStart + 1);
		fontBreaks.Add((objectStart + 1, container.FontInfo));
		runBreaks.Add(new RunBreak(objectStart + 1, container.Foreground, flowDirection, TextDecorations.None, 0, null));
		return inlineObjects;
	}

	/// <summary>
	/// Takes the current foreground of the inlines this was laid out from, in the same order. Only drawing reads a
	/// run's brush, so a brush change needs no layout. <paramref name="withContainers"/> says whether the layout was
	/// given <see cref="UnicodeTextOptions.InlineContainers"/>, which give each container a run of its own.
	/// </summary>
	internal void UpdateForegrounds(IEnumerable<Inline> inlines, bool withContainers)
	{
		var i = 0;
		foreach (var inline in inlines)
		{
			if (string.IsNullOrEmpty(inline.GetText()) && !(withContainers && inline is InlineUIContainer))
			{
				continue;
			}

			if (i == _runBreaks.Count)
			{
				break;
			}

			_runBreaks[i] = _runBreaks[i] with { foreground = inline.Foreground };
			i++;
		}

		CI.Assert(i == _runBreaks.Count);
	}

	/// <summary>
	/// Whether laying the same text out in <paramref name="availableSize"/> would give this exact result, because the
	/// dimensions that differ from the size this was parsed with are not ones the layout depends on.
	/// </summary>
	internal bool IsLayoutValidFor(Size availableSize)
		=> (!_layoutUsesAvailableWidth || availableSize.Width == _availableSize.Width)
		&& (!_layoutUsesAvailableHeight || availableSize.Height == _availableSize.Height);

	// The option checks throw from these helpers, which keep the throws out of the constructor: as it grows, its loops
	// get slower.
	private static void ThrowResumeIndexOutsideText(int resumeIndex, int length)
		=> throw new ArgumentOutOfRangeException("options", $"{nameof(UnicodeTextOptions.ResumeIndex)} {resumeIndex} is outside the text (length {length}).");

	// A previous layout never starts a line inside a cluster, or between the two halves of a CRLF.
	private static void ValidateResumeIndex(string text, ReadOnlySpan<Cluster> clusters, int resumeIndex)
	{
		if (!IsClusterEnd(clusters, resumeIndex) || (text[resumeIndex - 1] == '\r' && text[resumeIndex] == '\n'))
		{
			throw new ArgumentException($"{nameof(UnicodeTextOptions.ResumeIndex)} {resumeIndex} is inside a cluster or a line break; a layout resumes only where a line can start.", "options");
		}
	}

	private static void ThrowForcedEllipsisLineBeforeResume(int forcedEllipsisLine, int firstResumedLine)
		=> throw new ArgumentOutOfRangeException("options", $"{nameof(UnicodeTextOptions.ForcedEllipsisLine)} {forcedEllipsisLine} is before the first resumed line, {firstResumedLine}.");

	private static bool IsClusterEnd(ReadOnlySpan<Cluster> clusters, int index)
	{
		foreach (ref readonly var cluster in clusters)
		{
			if (cluster.start >= index)
			{
				break;
			}
			if (cluster.end == index)
			{
				return true;
			}
		}
		return false;
	}

	private static readonly global::System.Buffers.SearchValues<char> _hardLineBreaks = global::System.Buffers.SearchValues.Create("\n\v\f\r\u0085\u2028\u2029");

	// A line ends only at a cluster's end, and HarfBuzz joins a continuation character (a combining mark, a variation
	// selector, a tag character) to the cluster before it, even a line break's; the line would then run past ICU's paragraph
	// end. Continuations aren't ASCII, so a run is ended after a hard break wherever a non-ASCII character follows it
	// (where that character's script differs from the break's, the run already ends there).
	private static void EndShapingRunsAtHardBreaks(string text, bool allAscii, List<int> scriptBreaks)
	{
		if (allAscii)
		{
			return;
		}

		List<int>? runEnds = null;
		var start = 0;
		int index;
		while (start < text.Length && (index = text.AsSpan(start).IndexOfAny(_hardLineBreaks)) >= 0)
		{
			var end = start + index + 1;
			if (text[end - 1] == '\r' && end < text.Length && text[end] == '\n')
			{
				end++;
			}
			if (end < text.Length && text[end] >= 0x80 && !_hardLineBreaks.Contains(text[end]))
			{
				(runEnds ??= new()).Add(end);
			}
			start = end;
		}

		if (runEnds is not null)
		{
			MergeSortedBreaks(scriptBreaks, runEnds);
		}
	}

	// Merges two ascending lists into the first one, in one pass, keeping each position once.
	// In place, from the back: breaks grows by added's count and fills from its end, then closes the gap a shared
	// position leaves.
	private static void MergeSortedBreaks(List<int> breaks, List<int> added)
	{
		var i = breaks.Count - 1;
		var j = added.Count - 1;
		CollectionsMarshal.SetCount(breaks, breaks.Count + added.Count);
		var merged = CollectionsMarshal.AsSpan(breaks);
		var k = merged.Length;
		while (j >= 0)
		{
			if (i >= 0 && merged[i] >= added[j])
			{
				if (merged[i] == added[j])
				{
					j--;
				}
				merged[--k] = merged[i--];
			}
			else
			{
				merged[--k] = added[j--];
			}
		}

		// merged[0..i] were in place already; the rest starts at k.
		var gap = k - (i + 1);
		if (gap > 0)
		{
			merged[k..].CopyTo(merged[(i + 1)..]);
			CollectionsMarshal.SetCount(breaks, breaks.Count - gap);
		}
	}

	// Printable ASCII (plus tab) has no mandatory line breaks and needs no ICU break analysis for NoWrap text.
	private static bool IsAsciiWithoutLineBreaks(string text)
	{
		foreach (var c in text)
		{
			if ((c >= 0x7F || c < 0x20) && c != '\t')
			{
				return false;
			}
		}

		return true;
	}

	// Line Services never breaks an object, so a collapsed line keeps the object it overflows at, and the ellipsis follows it.
	// Returns the values rather than taking them by reference, so the constructor's locals stay out of memory.
	private static (int trimPoint, float lineWidth) KeepOverflowingObject(Dictionary<int, InlineObjectInfo>? inlineObjects, Line line, Cluster[] clusters, int trimPoint, float lineWidth)
	{
		if (inlineObjects is null)
		{
			return (trimPoint, lineWidth);
		}

		// The whitespace the trim moved back over sits before the object, so the object is still where the line ran out.
		var width = 0f;
		for (var next = trimPoint + 1; next <= line.clusterLast; next++)
		{
			width += clusters[next].width;
			if (inlineObjects.ContainsKey(clusters[next].start))
			{
				return (next, lineWidth + width);
			}

			if (!clusters[next].containsOnlyWhitespace)
			{
				break;
			}
		}

		return (trimPoint, lineWidth);
	}

	private static IEnumerable<int> EnumeratePossibleCharacterTrimmingBreaks(Line line)
	{
		for (var i = line.clusterLast; ; i--)
		{
			if (i == line.clusterStart)
			{
				// As in WinUI, a line never trims to nothing: with no room, it keeps its first cluster, a leading space
				// too, and the ellipsis. A line of one cluster isn't trimmed.
				if (i != line.clusterLast)
				{
					yield return i;
				}

				yield break;
			}

			yield return i;
		}
	}

	private static (IEnumerable<int> possibleTrimPoints, int nextLookupStart) EnumeratePossibleWordTrimmingBreaks(Line line, Cluster[] clusters, List<int> lineBreakOpportunities, int lineBreakOpportunitiesLookupStart)
	{
		var possibleTrimPoints = new Stack<int>();
		var currentCluster = line.clusterStart;
		for (var currentlineBreakOpportunity = lineBreakOpportunities[lineBreakOpportunitiesLookupStart];
			 lineBreakOpportunitiesLookupStart < lineBreakOpportunities.Count && (currentlineBreakOpportunity = lineBreakOpportunities[lineBreakOpportunitiesLookupStart]) <= line.end;
			 lineBreakOpportunitiesLookupStart++)
		{
			while (clusters[currentCluster].end < currentlineBreakOpportunity)
			{
				currentCluster++;
			}

			if (clusters[currentCluster].end == currentlineBreakOpportunity)
			{
				possibleTrimPoints.Push(currentCluster);
			}
		}

		return (possibleTrimPoints, lineBreakOpportunitiesLookupStart);
	}

	private static int ToBidiIndex(int[]? textToBidi, int index) => textToBidi is null ? index : textToBidi[index];

	// The number of characters of the text before an index in ICU's copy of it.
	private static int ToTextIndex(int[] textToBidi, int textLength, int bidiIndex)
	{
		var index = Array.BinarySearch(textToBidi, 0, textLength + 1, bidiIndex);
		return index >= 0 ? index : ~index;
	}

	// ICU lists the runs in visual order, but the shaping walks them with the other breaks in the order of the text.
	// Sorted rather than read with ubidi_getLogicalRun, which searches the runs from the first on each call.
	private static void SortInTextOrder(List<(int end, FlowDirection direction)> bidiBreaks)
		=> CollectionsMarshal.AsSpan(bidiBreaks).Sort(static (x, y) => x.end.CompareTo(y.end));

	// Walks the intersection of run, script, bidi and font breaks without materializing a list of shaping runs.
	private struct ShapingRunEnumerator
	{
		private readonly List<RunBreak> _runBreaks;
		private readonly List<int> _scriptBreaks;
		private readonly List<(int end, FlowDirection direction)> _bidiBreaks;
		private readonly List<(int end, FontDetails fontDetails)> _fontBreaks;
		private int _runBreakIndex;
		private int _scriptBreakIndex;
		private int _bidiBreakIndex;
		private int _fontBreakIndex;
		private int _start;

		public ShapingRunEnumerator(
			List<RunBreak> runBreaks,
			List<int> scriptBreaks,
			List<(int end, FlowDirection direction)> bidiBreaks,
			List<(int end, FontDetails fontDetails)> fontBreaks)
		{
			_runBreaks = runBreaks;
			_scriptBreaks = scriptBreaks;
			_bidiBreaks = bidiBreaks;
			_fontBreaks = fontBreaks;
			Current = default;
		}

		public (int start, int end, FontDetails fontDetails, FlowDirection direction, int runIndex) Current { get; private set; }

		public readonly ShapingRunEnumerator GetEnumerator() => this;

		public bool MoveNext()
		{
			while (_runBreakIndex < _runBreaks.Count)
			{
				var runIndex = _runBreakIndex;
				var nextRunBreak = _runBreaks[runIndex].end;
				var nextScriptBreak = _scriptBreaks[_scriptBreakIndex];
				var nextBidiBreak = _bidiBreaks[_bidiBreakIndex].end;
				var nextFontBreak = _fontBreaks[_fontBreakIndex].end;
				var nextBreak = Math.Min(Math.Min(nextRunBreak, nextScriptBreak), Math.Min(nextBidiBreak, nextFontBreak));
				var fontDetails = _fontBreaks[_fontBreakIndex].fontDetails;
				var direction = _bidiBreaks[_bidiBreakIndex].direction;

				if (nextBreak == nextRunBreak)
				{
					_runBreakIndex++;
				}
				if (nextBreak == nextScriptBreak)
				{
					_scriptBreakIndex++;
				}
				if (nextBreak == nextBidiBreak)
				{
					_bidiBreakIndex++;
				}
				if (nextBreak == nextFontBreak)
				{
					_fontBreakIndex++;
				}

				if (nextBreak > _start)
				{
					Current = (_start, nextBreak, fontDetails, direction, runIndex);
					_start = nextBreak;
					return true;
				}
			}

			return false;
		}
	}

	private static int GetOrdinalHash(ReadOnlySpan<char> text)
	{
		unchecked
		{
			var hash = (int)2166136261;
			foreach (var character in text)
			{
				hash = (hash ^ character) * 16777619;
			}
			return hash;
		}
	}

	// TOM kerning applies from a point-size threshold (0 = off); runs without one (TextBlock) keep the font's default kerning.
	private static ShapingOptions GetShapingOptions(FontDetails fontDetails, float? kerningThreshold, string? languageTag, global::Microsoft.UI.Text.TextScript textScript, bool smallCaps)
	{
		var fontSizeInPoints = fontDetails.FontSize * 72f / 96f;
		return new ShapingOptions
		{
			DisableKerning = kerningThreshold is { } threshold && (threshold <= 0 || fontSizeInPoints < threshold),
			SmallCaps = smallCaps,
			Language = string.IsNullOrEmpty(languageTag) ? null : languageTag,
			Script = GetScriptTag(textScript),
		};
	}

	private static string? GetScriptTag(global::Microsoft.UI.Text.TextScript textScript)
		=> textScript switch
		{
			global::Microsoft.UI.Text.TextScript.Ansi => "Latn",
			global::Microsoft.UI.Text.TextScript.EastEurope => "Latn",
			global::Microsoft.UI.Text.TextScript.Cyrillic => "Cyrl",
			global::Microsoft.UI.Text.TextScript.Greek => "Grek",
			global::Microsoft.UI.Text.TextScript.Turkish => "Latn",
			global::Microsoft.UI.Text.TextScript.Hebrew => "Hebr",
			global::Microsoft.UI.Text.TextScript.Arabic => "Arab",
			global::Microsoft.UI.Text.TextScript.Baltic => "Latn",
			global::Microsoft.UI.Text.TextScript.Vietnamese => "Latn",
			global::Microsoft.UI.Text.TextScript.Thai => "Thai",
			global::Microsoft.UI.Text.TextScript.ShiftJis => "Jpan",
			global::Microsoft.UI.Text.TextScript.GB2312 => "Hans",
			global::Microsoft.UI.Text.TextScript.Hangul => "Hang",
			global::Microsoft.UI.Text.TextScript.Big5 => "Hant",
			global::Microsoft.UI.Text.TextScript.Armenian => "Armn",
			global::Microsoft.UI.Text.TextScript.Syriac => "Syrc",
			global::Microsoft.UI.Text.TextScript.Thaana => "Thaa",
			global::Microsoft.UI.Text.TextScript.Devanagari => "Deva",
			global::Microsoft.UI.Text.TextScript.Bengali => "Beng",
			global::Microsoft.UI.Text.TextScript.Gurmukhi => "Guru",
			global::Microsoft.UI.Text.TextScript.Gujarati => "Gujr",
			global::Microsoft.UI.Text.TextScript.Oriya => "Orya",
			global::Microsoft.UI.Text.TextScript.Tamil => "Taml",
			global::Microsoft.UI.Text.TextScript.Telugu => "Telu",
			global::Microsoft.UI.Text.TextScript.Kannada => "Knda",
			global::Microsoft.UI.Text.TextScript.Malayalam => "Mlym",
			global::Microsoft.UI.Text.TextScript.Sinhala => "Sinh",
			global::Microsoft.UI.Text.TextScript.Lao => "Laoo",
			global::Microsoft.UI.Text.TextScript.Tibetan => "Tibt",
			global::Microsoft.UI.Text.TextScript.Myanmar => "Mymr",
			global::Microsoft.UI.Text.TextScript.Georgian => "Geor",
			global::Microsoft.UI.Text.TextScript.Jamo => "Hang",
			global::Microsoft.UI.Text.TextScript.Ethiopic => "Ethi",
			global::Microsoft.UI.Text.TextScript.Cherokee => "Cher",
			global::Microsoft.UI.Text.TextScript.Aboriginal => "Cans",
			global::Microsoft.UI.Text.TextScript.Ogham => "Ogam",
			global::Microsoft.UI.Text.TextScript.Runic => "Runr",
			global::Microsoft.UI.Text.TextScript.Khmer => "Khmr",
			global::Microsoft.UI.Text.TextScript.Mongolian => "Mong",
			global::Microsoft.UI.Text.TextScript.Braille => "Brai",
			global::Microsoft.UI.Text.TextScript.Yi => "Yiii",
			global::Microsoft.UI.Text.TextScript.Limbu => "Limb",
			global::Microsoft.UI.Text.TextScript.TaiLe => "Tale",
			global::Microsoft.UI.Text.TextScript.NewTaiLue => "Talu",
			global::Microsoft.UI.Text.TextScript.SylotiNagri => "Sylo",
			global::Microsoft.UI.Text.TextScript.Kharoshthi => "Khar",
			global::Microsoft.UI.Text.TextScript.Kayahli => "Kali",
			global::Microsoft.UI.Text.TextScript.Glagolitic => "Glag",
			global::Microsoft.UI.Text.TextScript.Lisu => "Lisu",
			global::Microsoft.UI.Text.TextScript.Vai => "Vaii",
			global::Microsoft.UI.Text.TextScript.NKo => "Nkoo",
			global::Microsoft.UI.Text.TextScript.Osmanya => "Osma",
			global::Microsoft.UI.Text.TextScript.PhagsPa => "Phag",
			global::Microsoft.UI.Text.TextScript.Gothic => "Goth",
			global::Microsoft.UI.Text.TextScript.Deseret => "Dsrt",
			global::Microsoft.UI.Text.TextScript.Tifinagh => "Tfng",
			_ => null,
		};

	// Wave metrics in units of fontSize / 12: half-period and half-height of the zigzag.
	private const float SpellCheckSquigglyStepScale = 3;
	private const float SpellCheckSquigglyAmplitudeScale = 1;

	// One misspelled word's wave on one line, in the text's own coordinates.
	private readonly record struct SpellCheckSquiggle(float Left, float Right, float MidY, float Scale);

	private readonly global::System.Runtime.CompilerServices.StrongBox<List<SpellCheckSquiggle>?> _spellCheckSquiggles = new();

	// Shared by the draws without squiggles; never written.
	private static readonly List<SpellCheckSquiggle> _noSquiggles = new();

	// A long wave is drawn as repeats of one chunk this many periods wide: one small shape a backend can cache and
	// cull per chunk, rather than a path as long as the word (a 100K-character word made one of 18M edges).
	private const int SpellCheckSquiggleChunkPeriods = 40;

	public void DrawSpellCheckSquiggles(IDrawingSession session, Color color)
	{
		foreach (var squiggle in _spellCheckSquiggles.Value ?? [])
		{
			var chunkWidth = 2 * SpellCheckSquigglyStepScale * squiggle.Scale * SpellCheckSquiggleChunkPeriods;
			if (squiggle.Right - squiggle.Left <= 2 * chunkWidth)
			{
				DrawSpellCheckSquiggle(session, color, squiggle, squiggle.Left, squiggle.Right, fromMidline: true);
				continue;
			}

			// Every chunk after the first starts and ends on the same crest, so they share one geometry and meet
			// where the single path would have passed; their round caps overlap into its round join.
			var x = squiggle.Left + chunkWidth;
			DrawSpellCheckSquiggle(session, color, squiggle, squiggle.Left, x, fromMidline: true);
			var count = (int)((squiggle.Right - x) / chunkWidth);
			using (var chunk = BuildSpellCheckSquiggleStroke(squiggle, 0, chunkWidth, fromMidline: false))
			{
				var instances = global::System.Buffers.ArrayPool<PathInstance>.Shared.Rent(count);
				for (var i = 0; i < count; i++)
				{
					instances[i] = new PathInstance(chunk, new Vector2(x + i * chunkWidth, 0));
				}

				session.DrawPaths(instances.AsSpan(0, count), color);
				global::System.Buffers.ArrayPool<PathInstance>.Shared.Return(instances, clearArray: true);
			}

			x += count * chunkWidth;

			if (x < squiggle.Right)
			{
				DrawSpellCheckSquiggle(session, color, squiggle, x, squiggle.Right, fromMidline: false);
			}
		}
	}

	private static void DrawSpellCheckSquiggle(IDrawingSession session, Color color, SpellCheckSquiggle squiggle, float left, float right, bool fromMidline)
	{
		using var stroke = BuildSpellCheckSquiggleStroke(squiggle, left, right, fromMidline);
		session.DrawPath(stroke, color);
	}

	private static IGeometry BuildSpellCheckSquiggleStroke(SpellCheckSquiggle squiggle, float left, float right, bool fromMidline)
	{
		using var path = BuildSpellCheckSquigglyPath(squiggle.MidY, left, right, squiggle.Scale, fromMidline);
		// Widened here rather than handed to StrokePath, which implies flat caps: the wave has round joins and caps.
		return path.GetStrokeFillGeometry(new StrokeStyle
		{
			Thickness = squiggle.Scale,
			StartCap = StrokeCap.Round,
			EndCap = StrokeCap.Round,
			LineJoin = StrokeJoin.Round,
		});
	}

	/// <summary>
	/// Builds a single continuous spell-check zigzag from <paramref name="left"/> to <paramref name="right"/>.
	/// The wave phase is anchored at the left edge and the trailing partial half-wave is truncated by
	/// interpolation instead of snapping back to the midline, so the wave stays regular no matter where it ends.
	/// <paramref name="fromMidline"/> false starts on the lower crest instead, where the wave is after any whole
	/// number of periods.
	/// </summary>
	private static IGeometry BuildSpellCheckSquigglyPath(float midY, float left, float right, float scale, bool fromMidline = true)
	{
		var step = SpellCheckSquigglyStepScale * scale;
		var amplitude = SpellCheckSquigglyAmplitudeScale * scale;

		var path = GeometryFactory.Current.CreatePathBuilder();
		var x = left;
		var lastY = fromMidline ? midY : midY + amplitude;
		path.MoveTo(new Vector2(x, lastY));
		var up = true;
		while (x + step < right)
		{
			x += step;
			lastY = midY + (up ? -amplitude : amplitude);
			path.LineTo(new Vector2(x, lastY));
			up = !up;
		}

		if (x < right)
		{
			var targetY = midY + (up ? -amplitude : amplitude);
			path.LineTo(new Vector2(right, lastY + (targetY - lastY) * ((right - x) / step)));
		}

		return path.Build();
	}

	// firstLine/lineCount exist for paragraphs broken across a page break. TextBlock never pages, so
	// they are always the full range here.
	public void Draw(UIElement owner, in Visual.PaintingSession session,
		(int index, CompositionBrush brush, float thickness)? caret, // null to skip drawing a caret
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		int firstLine = 0,
		int lineCount = int.MaxValue)
	{
		global::System.Diagnostics.Debug.Assert(firstLine == 0 && lineCount == int.MaxValue, "TextBlock does not page its content.");
		Draw(owner, session, caret, highlighters, compositionRange, false, null);
	}

	internal void Draw(UIElement owner, in Visual.PaintingSession session,
		(int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		bool suppressBackplate,
		Color? foregroundOverride)
		=> DrawLines(owner, session, null, caret, highlighters, compositionRange, suppressBackplate, foregroundOverride);

	/// <summary>
	/// How <see cref="DrawLines"/> draws a line. <see cref="GetLineDraw"/> gives the values that draw it where
	/// <see cref="Draw"/> does.
	/// </summary>
	/// <param name="Line">The line, numbered as in <see cref="GetLineInfo"/>.</param>
	/// <param name="Translation">How far the line's contents move from where the layout puts them (the
	/// <see cref="UnicodeTextLineInfo"/> coordinates), on both axes. Zero draws the line where <see cref="Draw"/> does.</param>
	/// <param name="BandTop">The top of the band that the line's character background, highlight, selection and
	/// high-contrast fills and its caret cover, where it is drawn: <see cref="Translation"/> doesn't move it.</param>
	/// <param name="BandHeight">The height of that band.</param>
	internal readonly record struct LineDraw(int Line, Vector2 Translation, float BandTop, float BandHeight);

	/// <summary>Draws a line where <see cref="Draw"/> does: no translation, and the line box as the band.</summary>
	internal LineDraw GetLineDraw(int lineIndex)
	{
		var info = GetLineInfo(lineIndex);
		return new LineDraw(lineIndex, Vector2.Zero, info.Top, info.Height);
	}

	// The glyphs of one font in one color, drawn as one glyph run per chunk of lines: a recording replayed clipped can
	// then skip the chunks outside the clip, while a renderer that pays per run (WebGPU) draws few of them.
	private sealed class GlyphBatch
	{
		public const int LinesPerRun = 32;

		public readonly List<ushort> Glyphs = new();
		public readonly List<Vector2> Positions = new();
		// Where each run's glyphs start.
		public readonly List<int> RunStarts = new();
		public int LastLine = -1;
		public int RunFirstLine = -1;
		public float FontSize;

		// Called before the glyphs of a cluster on that line are added.
		public void OnLine(int line)
		{
			if (line == LastLine)
			{
				return;
			}

			if (RunStarts.Count == 0 || line < RunFirstLine || line - RunFirstLine >= LinesPerRun)
			{
				RunStarts.Add(Glyphs.Count);
				RunFirstLine = line;
			}

			LastLine = line;
		}

		public void Clear(bool trim)
		{
			DrawBuffers.Reset(Glyphs, trim);
			DrawBuffers.Reset(Positions, trim);
			DrawBuffers.Reset(RunStarts, trim);
			LastLine = RunFirstLine = -1;
		}
	}

	// The working collections of a draw. Painting runs on every invalidation, often once per paragraph, so the UI thread
	// reuses one set instead of allocating it per call; a nested draw gets its own.
	private sealed class DrawBuffers
	{
		public readonly RangeSlicer<(CompositionBrush? background, Brush foreground)> Highlights = new(0, 0);
		// Keyed by the packed ARGB color: Color isn't IEquatable, so a Color key would box on every lookup.
		public readonly Dictionary<(uint color, bool outline), Dictionary<IFont, GlyphBatch>> Glyphs = new();
		public readonly List<TextDecorationDrawInfo> TextDecorations = new();
		public readonly List<(float x1, float x2, float top, float thickness, Color color)> TextDecorationLines = new();
		public readonly Dictionary<(int wordIndex, int lineIndex, float scale), (float left, float right, float y)> SpellCheckUnderlines = new();
		public readonly List<(float x1, float x2, float y, Color color)> CompositionUnderlines = new();
		private readonly Stack<Dictionary<IFont, GlyphBatch>> _freeFontMaps = new();
		private readonly Stack<GlyphBatch> _freeBatches = new();
		public bool InUse;

		public Dictionary<IFont, GlyphBatch> RentFontMap() => _freeFontMaps.Count > 0 ? _freeFontMaps.Pop() : new();

		public GlyphBatch RentBatch(float fontSize)
		{
			var batch = _freeBatches.Count > 0 ? _freeBatches.Pop() : new GlyphBatch();
			batch.FontSize = fontSize;
			return batch;
		}

		public void Clear()
		{
			// A draw that fits an ordinary page lets go of what a larger one grew the buffers to, the batches it didn't use
			// included. A larger draw keeps them all: the batches it rents next time come back in another order.
			var glyphCount = 0;
			foreach (var fontMap in Glyphs.Values)
			{
				foreach (var batch in fontMap.Values)
				{
					glyphCount += batch.Glyphs.Count;
				}
			}

			var trim = glyphCount <= MaxKeptCapacity;
			if (trim)
			{
				foreach (var idle in _freeBatches)
				{
					idle.Clear(trim);
				}
			}

			foreach (var fontMap in Glyphs.Values)
			{
				foreach (var batch in fontMap.Values)
				{
					batch.Clear(trim);
					_freeBatches.Push(batch);
				}

				fontMap.Clear();
				_freeFontMaps.Push(fontMap);
			}

			Glyphs.Clear();
			Reset(TextDecorations, trim);
			Reset(TextDecorationLines, trim);
			Reset(CompositionUnderlines, trim);
			SpellCheckUnderlines.Clear();
			if (trim && SpellCheckUnderlines.EnsureCapacity(0) > MaxKeptCapacity)
			{
				SpellCheckUnderlines.TrimExcess();
			}
		}

		// The buffers keep the capacity of an ordinary page of text, about 16K glyphs (32 KB of ids and 128 KB of
		// positions). What a larger draw grew them to stays while draws keep needing it, as when a long text is repainted,
		// and goes after the first draw that fits: regrowing it on every paint would allocate more.
		private const int MaxKeptCapacity = 16 * 1024;

		public static void Reset<T>(List<T> list, bool trim)
		{
			list.Clear();
			if (trim && list.Capacity > MaxKeptCapacity)
			{
				list.Capacity = 0;
			}
		}
	}

	[ThreadStatic]
	private static DrawBuffers? _drawBuffers;

	private static uint PackColor(Color color) => (uint)color.A << 24 | (uint)color.R << 16 | (uint)color.G << 8 | color.B;

	private static Color UnpackColor(uint color) => Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

	/// <summary>
	/// Draws the given lines, each at its own position. Null draws every line where the layout put it, as
	/// <see cref="Draw"/> does.
	/// </summary>
	internal void DrawLines(UIElement owner, in Visual.PaintingSession session,
		IReadOnlyList<LineDraw>? lines,
		(int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		bool suppressBackplate,
		Color? foregroundOverride)
	{
		var buffers = _drawBuffers ??= new DrawBuffers();
		if (buffers.InUse)
		{
			buffers = new DrawBuffers();
		}

		buffers.InUse = true;
		try
		{
			DrawLines(owner, session, lines, caret, highlighters, compositionRange, suppressBackplate, foregroundOverride, buffers);
		}
		finally
		{
			buffers.Clear();
			buffers.InUse = false;
		}
	}

	private void DrawLines(UIElement owner, in Visual.PaintingSession session,
		IReadOnlyList<LineDraw>? lines,
		(int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		bool suppressBackplate,
		Color? foregroundOverride,
		DrawBuffers buffers)
	{
		var useHighContrastAdjustment = owner.UseHighContrastAdjustment();
		var effectiveOpacity = useHighContrastAdjustment && session.Opacity > 0
			? 1f
			: session.Opacity;
		var (highContrastForeground, highContrastBackground, highContrastSelectionForeground, highContrastSelectionBackground) =
			useHighContrastAdjustment
				? owner.GetHighContrastTextColors()
				: default;
		var highContrastBackplateColor = useHighContrastAdjustment
			? WithOpacity(highContrastBackground, effectiveOpacity)
			: default;

		var highlighterSlicer = buffers.Highlights;
		highlighterSlicer.Reset(0, _text.Length);
		SolidColorBrush? defaultHighlighterForeground = null;
		SolidColorBrush? defaultHighlighterBackground = null;
		var defaultHighlighterBrushesResolved = false;
		foreach (var highlighter in highlighters)
		{
			foreach (var range in highlighter.Ranges)
			{
				if (range.Length != 0 && range.StartIndex < _text.Length && _text.Length > 0)
				{
					// Like WinUI, an unset brush takes the theme's TextControlHighlighter{Foreground,Background}.
					if (!defaultHighlighterBrushesResolved && (highlighter.Background is null || highlighter.Foreground is null))
					{
						TextHighlightRenderer.GetDefaultHighlighterBrushes(out defaultHighlighterForeground, out defaultHighlighterBackground);
						defaultHighlighterBrushesResolved = true;
					}

					highlighterSlicer.Mark(
						Math.Min(range.StartIndex, _text.Length),
						Math.Min(range.StartIndex + range.Length, _text.Length),
						((highlighter.Background ?? defaultHighlighterBackground)?.GetOrCreateCompositionBrush(Compositor.GetSharedCompositor()),
							highlighter.Foreground ?? defaultHighlighterForeground ?? _blackBrush));
				}
			}
		}

		var colorAndOutlineToFontToGlyphs = buffers.Glyphs;
		var textDecorations = buffers.TextDecorations;
		List<(float x1, float x2, float baseline, Color color, FontDetails font, global::Microsoft.UI.Text.TabLeader leader)>? tabLeaders = null;
		var spellCheckUnderlines = buffers.SpellCheckUnderlines;
		var compositionUnderlines = buffers.CompositionUnderlines;
		List<(IImage image, object key, Rect destination)>? inlineObjectImages = null;
		var textDecorationLines = buffers.TextDecorationLines;

		Rect? caretRect = default;

		var runBreakIndex = 0;
		var wordBoundariesIndex = 0;
		var highlighterSlices = highlighterSlicer.GetSegments();
		var highlighterIndex = 0;
		Rect? pendingHighContrastBackplate = null;
		// Most clusters take the batch of the one before them, and every cluster of a line its line's values.
		GlyphBatch? lastBatch = null;
		(uint color, bool outline, IFont? font) lastBatchKey = default;
		var cachedLineIndex = -1;
		float cachedLineTop = 0, cachedLineAlignment = 0;
		// Selection and highlight fills of adjacent clusters, drawn as one rectangle.
		Rect? pendingSelection = null;
		CompositionBrush? pendingSelectionBrush = null;
		// With explicit lines, the clusters of one line after another, each line at its own place.
		var lineDrawIndex = -1;
		var previousLineStart = -1;
		var lineClustersEnd = lines is null ? _clustersInLogicalOrder.Length : 0;
		LineDraw lineDraw = default;
		LineDraw? endingLineDraw = null;
		// The line of the cluster drawn: the explicit line, or else the one whose clusters the index reached.
		var clusterLineIndex = 0;
		for (var clusterIndex = 0; ; clusterIndex++)
		{
			while (lines is not null && clusterIndex >= lineClustersEnd && ++lineDrawIndex < lines.Count)
			{
				lineDraw = lines[lineDrawIndex];
				if (lineDraw.Line >= _lines.Count)
				{
					endingLineDraw = lineDraw;
					continue;
				}

				(clusterIndex, lineClustersEnd) = (GetFirstClusterOfLine(lineDraw.Line), GetFirstClusterOfLine(lineDraw.Line + 1));
				clusterLineIndex = lineDraw.Line;
				// The lines may come in any order. The indices only move forward, so lines in order continue where the
				// previous one ended, and a line that starts at or before the previous one's start scans from the beginning.
				if (clusterIndex <= previousLineStart)
				{
					(highlighterIndex, runBreakIndex, wordBoundariesIndex) = (0, 0, 0);
				}

				previousLineStart = clusterIndex;
			}
			if (clusterIndex >= lineClustersEnd)
			{
				break;
			}

			var visualIndex = _clustersInLogicalOrder[clusterIndex];
			var cluster = GetCluster(visualIndex);
			while (highlighterSlices[highlighterIndex].End <= cluster.start)
			{
				highlighterIndex++;
			}

			var highlighter = highlighterSlices[highlighterIndex];

			while (_runBreaks[runBreakIndex].end <= cluster.start)
			{
				runBreakIndex++;
			}

			// Word boundaries only place spell-check squiggles; computing them runs ICU word breaking on the first draw.
			if (_corrections is not null)
			{
				while (WordBoundaries[wordBoundariesIndex] <= cluster.start)
				{
					wordBoundariesIndex++;
				}
			}

			if (lines is null)
			{
				while (clusterIndex >= GetFirstClusterOfLine(clusterLineIndex + 1))
				{
					clusterLineIndex++;
				}
			}
			var lineIndex = clusterLineIndex;
			var line = _lines[lineIndex];
			if (lineIndex != cachedLineIndex)
			{
				(cachedLineIndex, cachedLineTop, cachedLineAlignment) = (lineIndex, GetLineContentTop(lineIndex), GetAlignmentOffsetForLine(line));
			}
			var y = cachedLineTop;
			var unalignedX = visualIndex == line.clusterStart
				? 0
				: _prefixSummedWidths[visualIndex - 1];
			// The x of the line's left edge, and the band its fills and caret cover.
			float alignmentOffset, bandTop, bandHeight;
			if (lines is null)
			{
				(alignmentOffset, bandTop, bandHeight) = (cachedLineAlignment, y, line.lineHeight);
			}
			else
			{
				y += lineDraw.Translation.Y;
				(alignmentOffset, bandTop, bandHeight) = (cachedLineAlignment + lineDraw.Translation.X, lineDraw.BandTop, lineDraw.BandHeight);
			}
			var positionAcc = new Vector2(unalignedX + alignmentOffset, y + line.baselineOffset);
			var fontDetails = cluster.fontDetails;
			var clusterHidden = GetRunHidden(cluster, _runBreaks);
			var clusterBaselineOffset = GetRunBaselineOffset(cluster, _runBreaks);
			var shouldRenderCluster = !clusterHidden && !cluster.containsTab
				&& (!cluster.containsOnlyWhitespace || FeatureConfiguration.TextBlock.RenderWhiteSpace);

			if (!clusterHidden && GetInlineObject(cluster, _inlineObjects) is { } inlineObject)
			{
				if (inlineObject.Image is { } image)
				{
					var imageY = GetInlineObjectTop(inlineObject, line.lineHeight, line.baselineOffset);
					(inlineObjectImages ??= new()).Add((
						image,
						inlineObject.ImageKey ?? image,
						new Rect(
							unalignedX + alignmentOffset,
							y + imageY,
							inlineObject.Width,
							inlineObject.Height)));
				}
			}
			else if (shouldRenderCluster)
			{
				var color = GetForegroundColor(_runBreaks[runBreakIndex].foreground);
				var key = (PackColor(color), GetRunOutline(cluster, _runBreaks));
				if (lastBatch is not { } batch
					|| lastBatchKey.color != key.Item1
					|| lastBatchKey.outline != key.Item2
					|| !ReferenceEquals(lastBatchKey.font, fontDetails.FontHandle))
				{
					if (!colorAndOutlineToFontToGlyphs.TryGetValue(key, out var fontToGlyphs))
					{
						colorAndOutlineToFontToGlyphs[key] = fontToGlyphs = buffers.RentFontMap();
					}
					if (!fontToGlyphs.TryGetValue(fontDetails.FontHandle, out batch))
					{
						fontToGlyphs[fontDetails.FontHandle] = batch = buffers.RentBatch(fontDetails.FontSize);
					}
					(lastBatch, lastBatchKey) = (batch, (key.Item1, key.Item2, fontDetails.FontHandle));
				}
				batch.OnLine(lineIndex);
				var glyphs = batch.Glyphs;
				var positions = batch.Positions;

				var characterSpacing = GetClusterCharacterSpacing(cluster, _runBreaks, _text);
				foreach (ref readonly var glyph in GetGlyphs(cluster))
				{
					glyphs.Add(glyph.GlyphId);
					positions.Add(new Vector2(positionAcc.X + glyph.XOffset, positionAcc.Y + glyph.YOffset - clusterBaselineOffset));
					positionAcc.X += glyph.XAdvance;
				}
				positionAcc.X += characterSpacing;
			}
			else if (!clusterHidden
				&& cluster.containsTab
				&& GetTabLeader(cluster) is var tabLeader
				&& tabLeader != global::Microsoft.UI.Text.TabLeader.Spaces
				&& cluster.width > 0)
			{
				(tabLeaders ??= new()).Add((
					unalignedX + alignmentOffset,
					unalignedX + alignmentOffset + cluster.width,
					positionAcc.Y,
					GetForegroundColor(_runBreaks[runBreakIndex].foreground),
					fontDetails,
					tabLeader));
			}

			Color GetForegroundColor(Brush? runForeground)
				=> foregroundOverride ?? (useHighContrastAdjustment
					? WithOpacity(
						highlighter.Value.background is not null
							? highContrastSelectionForeground
							: highContrastForeground,
						effectiveOpacity)
					: BrushToColor(
						highlighter.Value.foreground is { } h ? h : runForeground,
						effectiveOpacity));

			// Floor every edge and +1 the trailing edges so adjacent background
			// rects always overlap by 1 px, preventing antialiased-edge seams.
			var backgroundRect = new Rect(
				new Point(MathF.Floor(unalignedX + alignmentOffset), MathF.Floor(bandTop)),
				new Point(MathF.Floor(unalignedX + alignmentOffset + cluster.width) + 1, MathF.Floor(bandTop + bandHeight) + 1));
			if (!clusterHidden && !useHighContrastAdjustment && _runBreaks[runBreakIndex].background is { } characterBackground)
			{
				FlushSelection(session.Session, ref pendingSelection, pendingSelectionBrush, effectiveOpacity);
				session.Session.DrawRect(backgroundRect, WithOpacity(characterBackground, effectiveOpacity));
			}
			if (useHighContrastAdjustment
				&& !suppressBackplate
				&& shouldRenderCluster
				&& highlighter.Value.background is null)
			{
				if (pendingHighContrastBackplate is { } pending
					&& CanMergeHighContrastBackplates(pending, backgroundRect))
				{
					pendingHighContrastBackplate = new Rect(
						new Point(Math.Min(pending.Left, backgroundRect.Left), pending.Top),
						new Point(Math.Max(pending.Right, backgroundRect.Right), pending.Bottom));
				}
				else
				{
					FlushHighContrastBackplate(session.Session, ref pendingHighContrastBackplate, highContrastBackplateColor);
					pendingHighContrastBackplate = backgroundRect;
				}
			}
			else if (useHighContrastAdjustment)
			{
				FlushHighContrastBackplate(session.Session, ref pendingHighContrastBackplate, highContrastBackplateColor);
			}

			if (!clusterHidden && highlighter.Value.background is { } selectionBackground)
			{
				if (useHighContrastAdjustment)
				{
					session.Session.DrawRect(backgroundRect, WithOpacity(highContrastSelectionBackground, effectiveOpacity));
				}
				else if (effectiveOpacity >= 1 && selectionBackground is CompositionColorBrush { Color.A: 255 })
				{
					// Opaque, so one rectangle covers exactly the pixels of the clusters' overlapping ones.
					if (pendingSelection is { } pending
						&& ReferenceEquals(pendingSelectionBrush, selectionBackground)
						&& AreAdjacent(pending, backgroundRect))
					{
						pendingSelection = new Rect(
							new Point(Math.Min(pending.Left, backgroundRect.Left), pending.Top),
							new Point(Math.Max(pending.Right, backgroundRect.Right), pending.Bottom));
					}
					else
					{
						FlushSelection(session.Session, ref pendingSelection, pendingSelectionBrush, effectiveOpacity);
						(pendingSelection, pendingSelectionBrush) = (backgroundRect, selectionBackground);
					}
				}
				else
				{
					FlushSelection(session.Session, ref pendingSelection, pendingSelectionBrush, effectiveOpacity);
					selectionBackground.TryPaint(session.Session, effectiveOpacity, backgroundRect);
				}
			}

			if (!clusterHidden && _corrections?[wordBoundariesIndex] is { } correction)
			{
				var correctionIndexBase = wordBoundariesIndex == 0 ? 0 : WordBoundaries[wordBoundariesIndex - 1];
				if (correctionIndexBase + correction.correctionStart <= cluster.start && correctionIndexBase + correction.correctionEnd >= cluster.end)
				{
					// Only widen this word's underline span here; one continuous squiggly per word is
					// built and drawn after the cluster loop. Building a small zigzag per cluster
					// restarts the wave phase and snaps back to the midline at every cluster boundary,
					// which renders as an irregular scribble. A word wrapped across lines (or switching
					// fonts via fallback) gets one wave per (line, font) span.
					var scale = fontDetails.FontSize / 12.0f;
					// The wave's top edge (midline - amplitude - half the stroke) sits on the font's descent, so it
					// clears the descenders. That is below the line box; the owning TextBox draws the squiggles in a
					// layer clipped to its padding box rather than to the text (see SpellCheckSquiggles).
					var amplitude = SpellCheckSquigglyAmplitudeScale * scale;
					var underlineY = y + line.baselineOffset + fontDetails.FontHandle.Descent + amplitude + scale / 2;
					var underlineLeftX = unalignedX + alignmentOffset;
					var underlineRightX = underlineLeftX + cluster.width;
					spellCheckUnderlines[(wordBoundariesIndex, lineIndex, scale)] =
						spellCheckUnderlines.TryGetValue((wordBoundariesIndex, lineIndex, scale), out var span)
							? (Math.Min(span.left, underlineLeftX), Math.Max(span.right, underlineRightX), underlineY)
							: (underlineLeftX, underlineRightX, underlineY);
				}
			}

			if (!clusterHidden && compositionRange is var (compStart, compLen) && compLen > 0)
			{
				var compEnd = compStart + compLen;
				if (cluster.start < compEnd && cluster.end > compStart)
				{
					// Place the underline just below the baseline
					var underlineY = y + line.baselineOffset + fontDetails.FontSize / 6.0f;
					var underlineLeftX = unalignedX + alignmentOffset;
					var underlineRightX = underlineLeftX + cluster.width;
					var foreColor = useHighContrastAdjustment
						? WithOpacity(
							highlighter.Value.background is not null
								? highContrastSelectionForeground
								: highContrastForeground,
							effectiveOpacity)
						: BrushToColor(_runBreaks[runBreakIndex].foreground, effectiveOpacity);
					compositionUnderlines.Add((underlineLeftX, underlineRightX, underlineY, foreColor));
				}
			}

			var runDecorations = _runBreaks[runBreakIndex].decorations;
			var underline = _runBreaks[runBreakIndex].underlineType
				?? ((runDecorations & TextDecorations.Underline) != 0
					? global::Microsoft.UI.Text.UnderlineType.Single
					: global::Microsoft.UI.Text.UnderlineType.None);
			var hasUnderline = underline is not global::Microsoft.UI.Text.UnderlineType.None and not global::Microsoft.UI.Text.UnderlineType.Undefined
				&& (underline != global::Microsoft.UI.Text.UnderlineType.Words || !cluster.containsOnlyWhitespace);
			if (!clusterHidden && (runDecorations != TextDecorations.None || hasUnderline))
			{
				// Underline/strikethrough are filled rects whose top edge sits at baseline + the font's
				// decoration position and whose height is the font's decoration thickness, matching
				// DWriteTextRenderer::DrawUnderline/DrawStrikethrough, which offset the baseline by
				// DWRITE_UNDERLINE.offset and hand D2DTextDrawingContext::DrawLine a { 0, 0, width,
				// thickness } rect. The font's metrics report the same top-edge offsets (-post.underlinePosition
				// and -OS/2.yStrikeoutPosition scaled to the em size), so they are used as-is.

				// WinUI/DWrite do not decorate collapsed line-trailing whitespace, so clamp the line to the
				// visible content extent (widthWithoutTrailingSpaces, the same width the alignment uses).
				// Trailing whitespace is on the right for LTR and on the left for RTL.
				// TOM decorations retain the rich edit story's trailing whitespace instead of TextBlock's collapsed tail.
				var decorationWidth = _runBreaks[runBreakIndex].underlineType.HasValue
					? line.width
					: line.widthWithoutTrailingSpaces;
				float contentLeftX, contentRightX;
				if (_rtl)
				{
					contentRightX = alignmentOffset + line.width;
					contentLeftX = contentRightX - decorationWidth;
				}
				else
				{
					contentLeftX = alignmentOffset;
					contentRightX = contentLeftX + decorationWidth;
				}

				var decorationLeftX = Math.Max(unalignedX + alignmentOffset, contentLeftX);
				var decorationRightX = Math.Min(unalignedX + alignmentOffset + cluster.width, contentRightX);

				if (decorationRightX > decorationLeftX)
				{
					var decorationBaseline = y + line.baselineOffset - clusterBaselineOffset;
					// The decoration follows the run's foreground, or the high-contrast foreground when the
					// backplate is active, matching D2DTextDrawingContext::HWRenderLines which resolves the
					// line brush through GetAlternativeForegroundBrush. Unlike glyphs, it is not affected by
					// a TextHighlighter foreground, since WinUI keeps the run brush on the decoration line.
					var decorationColor = foregroundOverride ?? (useHighContrastAdjustment
						? WithOpacity(highContrastForeground, effectiveOpacity)
						: BrushToColor(_runBreaks[runBreakIndex].foreground, effectiveOpacity));
					var decorationMetrics = fontDetails.FontHandle;
					var fallbackThickness = Math.Max(1f, fontDetails.FontSize * FallbackDecorationThicknessRatio);

					if (hasUnderline && underline is global::Microsoft.UI.Text.UnderlineType.Single or global::Microsoft.UI.Text.UnderlineType.Words)
					{
						AddDecoration(
							textDecorationLines,
							decorationLeftX,
							decorationRightX,
							decorationBaseline + (decorationMetrics.UnderlinePosition ?? fontDetails.FontSize * FallbackUnderlinePositionRatio),
							decorationMetrics.UnderlineThickness ?? fallbackThickness,
							decorationColor);
					}
					else if (hasUnderline)
					{
						textDecorations.Add(new TextDecorationDrawInfo(
							decorationLeftX,
							decorationRightX,
							decorationBaseline + (decorationMetrics.UnderlinePosition ?? fontDetails.FontSize * FallbackUnderlinePositionRatio),
							decorationMetrics.UnderlineThickness ?? fallbackThickness,
							fontDetails.FontSize,
							decorationColor,
							underline));
					}

					if ((runDecorations & TextDecorations.Strikethrough) != 0)
					{
						AddDecoration(
							textDecorationLines,
							decorationLeftX,
							decorationRightX,
							decorationBaseline + (decorationMetrics.StrikeoutPosition ?? fontDetails.FontSize * FallbackStrikethroughPositionRatio),
							decorationMetrics.StrikeoutThickness ?? fallbackThickness,
							decorationColor);
					}
				}
			}

			if (caret is var (caretIndex, _, caretThickness))
			{
				if (caretIndex >= cluster.start && caretIndex < cluster.end)
				{
					caretRect = cluster.rtl
						? new Rect(new Point(cluster.width + alignmentOffset + unalignedX - caretThickness, bandTop), new Point(cluster.width + alignmentOffset + unalignedX, bandTop + bandHeight))
						: new Rect(new Point(alignmentOffset + unalignedX, bandTop), new Point(alignmentOffset + unalignedX + caretThickness, bandTop + bandHeight));
				}
				else if (_endingNewLineLineHeight is null && caretIndex >= cluster.start && clusterIndex == _clustersInLogicalOrder.Length - 1)
				{
					caretRect = cluster.rtl
						? new Rect(new Point(alignmentOffset + unalignedX - caretThickness, bandTop), new Point(alignmentOffset + unalignedX, bandTop + bandHeight))
						: new Rect(new Point(cluster.width + alignmentOffset + unalignedX, bandTop), new Point(cluster.width + alignmentOffset + unalignedX + caretThickness, bandTop + bandHeight));
				}
			}
		}

		var drawingSession = session.Session;

		FlushSelection(drawingSession, ref pendingSelection, pendingSelectionBrush, effectiveOpacity);
		FlushHighContrastBackplate(drawingSession, ref pendingHighContrastBackplate, highContrastBackplateColor);

		// WinUI renders the decoration lines before the glyphs (D2DTextDrawingContext::HWRender calls
		// HWRenderLines then HWRenderGlyphTextures), so a decoration never covers the text it belongs to.
		DrawTextDecorations(drawingSession, textDecorations);
		foreach (var (x1, x2, top, thickness, color) in textDecorationLines)
		{
			drawingSession.DrawRect(new Rect(new Point(x1, top), new Point(x2, top + thickness)), color);
		}

		// Outline glyphs are assembled into a path (drawn neutrally); color glyphs (emoji) become images.
		foreach (var ((color, outline), fontToGlyphs) in colorAndOutlineToFontToGlyphs)
		{
			var paintColor = UnpackColor(color);
			foreach (var (font, batch) in fontToGlyphs)
			{
				var allGlyphs = CollectionsMarshal.AsSpan(batch.Glyphs);
				var allPositions = CollectionsMarshal.AsSpan(batch.Positions);
				for (var run = 0; run < batch.RunStarts.Count; run++)
				{
					var start = batch.RunStarts[run];
					var end = run + 1 < batch.RunStarts.Count ? batch.RunStarts[run + 1] : allGlyphs.Length;
					var glyphSpan = allGlyphs[start..end];
					var positionSpan = allPositions[start..end];

					if (outline)
					{
						drawingSession.StrokeGlyphRun(font, glyphSpan, positionSpan, 0, paintColor, Math.Max(1, batch.FontSize / 24));
					}
					else
					{
						drawingSession.DrawGlyphRun(font, glyphSpan, positionSpan, 0, paintColor);
					}
				}
			}
		}

		DrawTabLeaders(drawingSession, tabLeaders);

		// Draw paragraph list markers on the first visual line of each paragraph
		DrawParagraphMarkers(
			session,
			lines,
			foregroundOverride ?? (useHighContrastAdjustment ? WithOpacity(highContrastForeground, effectiveOpacity) : null));

		if (inlineObjectImages is not null)
		{
			foreach (var (image, key, destination) in inlineObjectImages)
			{
				GlyphRunRenderer.DrawImage(drawingSession, image, key, destination, effectiveOpacity);
			}
		}

		List<SpellCheckSquiggle>? squiggles = null;
		foreach (var ((_, _, scale), (left, right, midY)) in spellCheckUnderlines)
		{
			(squiggles ??= new(spellCheckUnderlines.Count)).Add(new SpellCheckSquiggle(left, right, midY, scale));
		}
		_spellCheckSquiggles.Value = squiggles ?? _noSquiggles;

		foreach (var (x1, x2, underlineY, color) in compositionUnderlines)
		{
			drawingSession.DrawLine(
				new Vector2(x1, underlineY),
				new Vector2(x2, underlineY),
					color, 1);
		}

		if (caretRect is null && caret?.index == _text.Length && (lines is null || endingLineDraw is not null)) // ending new line or empty text
		{
			var (alignmentOffset, top, height) = endingLineDraw is { } ending
				? (GetAlignmentOffsetForLine(null) + ending.Translation.X, ending.BandTop, ending.BandHeight)
				: (GetAlignmentOffsetForLine(null), _endingLineContentTop, _endingNewLineLineHeight ?? _defaultFontDetails.LineHeight);
			caretRect = IsLineRightToLeft(null)
				? new Rect(new Point(alignmentOffset - caret.Value.thickness, top), new Point(alignmentOffset, top + height))
				: new Rect(new Point(alignmentOffset, top), new Point(alignmentOffset + caret.Value.thickness, top + height));
		}

		if (caretRect is not null)
		{
			caret!.Value.brush.TryPaint(session.Session, effectiveOpacity, caretRect.Value);
		}
	}

	// A marker moves with its line.
	private void DrawParagraphMarkers(in Visual.PaintingSession session, IReadOnlyList<LineDraw>? lines, Color? foregroundOverride)
	{
		var runBreakIndex = 0;
		var previousLineStart = -1;
		for (var i = 0; i < (lines?.Count ?? _lines.Count + 1); i++)
		{
			var lineIndex = lines?[i].Line ?? i;
			var (dx, dy) = lines is null ? (0f, 0f) : (lines[i].Translation.X, lines[i].Translation.Y);
			if (lineIndex >= _lines.Count)
			{
				if (_endingNewLineLineHeight is not null
					&& _endingParagraphLayout is { MarkerText.Length: > 0 } endingLayout)
				{
					DrawParagraphMarker(
						session,
						endingLayout,
						_defaultFontDetails.FontHandle,
						(float)_availableSize.Width,
						dx,
						_endingLineContentTop + _endingLineBaselineOffset + dy,
						_defaultForeground,
						foregroundOverride);
				}
				continue;
			}

			var line = _lines[lineIndex];
			if (!line.isFirstLineOfParagraph
				|| line.paragraphLayout is not { MarkerText.Length: > 0 } layout)
			{
				continue;
			}

			// As in DrawLines: lines in order continue the scan, and a line at or before the previous one starts it again.
			if (line.start <= previousLineStart)
			{
				runBreakIndex = 0;
			}

			previousLineStart = line.start;
			while (runBreakIndex < _runBreaks.Count - 1 && _runBreaks[runBreakIndex].end <= line.start)
			{
				runBreakIndex++;
			}

			var font = GetCluster(line.clusterStart).fontDetails.FontHandle;
			DrawParagraphMarker(
				session,
				layout,
				font,
				(float)_availableSize.Width,
				dx,
				GetLineContentTop(lineIndex) + line.baselineOffset + dy,
				_runBreaks[runBreakIndex].foreground,
				foregroundOverride);
		}
	}

	// The index in _clustersInLogicalOrder of a line's first cluster, or of the end for the line after the last: a line's
	// clusters take the same places there as among the lines' clusters.
	private int GetFirstClusterOfLine(int lineIndex)
		=> lineIndex < _lines.Count ? _lines[lineIndex].clusterStart : _clustersInLogicalOrder.Length;

	private sealed record MarkerShape(ushort[] Glyphs, Vector2[] Positions, Rect Ink);

	private static MarkerShape GetMarkerShape(ref Dictionary<(IFont font, string text), MarkerShape>? cache, IFont font, string text)
	{
		if (cache?.TryGetValue((font, text), out var shape) is true)
		{
			return shape;
		}

		var (glyphs, positions) = GlyphRunRenderer.Layout(font, text);
		shape = new MarkerShape(glyphs, positions, GlyphRunRenderer.MeasureInk(font, glyphs, positions));
		(cache ??= new())[(font, text)] = shape;
		return shape;
	}

	private void DrawParagraphMarker(
		in Visual.PaintingSession session,
		ParagraphLayoutInfo layout,
		IFont font,
		float totalWidth,
		float dx,
		float baseline,
		Brush? foreground,
		Color? foregroundOverride)
	{
		var cache = _markerShapes;
		var (glyphs, positions, markerBounds) = GetMarkerShape(ref cache, font, layout.MarkerText!);
		var markerAnchor = GetParagraphMarkerAnchor(layout, totalWidth);
		var markerLeft = layout.MarkerAlignment switch
		{
			global::Microsoft.UI.Text.MarkerAlignment.Left => markerAnchor,
			global::Microsoft.UI.Text.MarkerAlignment.Center => markerAnchor - markerBounds.Width / 2,
			_ => markerAnchor - markerBounds.Width,
		};
		session.Session.Save();
		session.Session.Translate((float)(markerLeft - markerBounds.Left) + dx, 0);
		session.Session.DrawGlyphRun(font, glyphs, positions, baseline, foregroundOverride ?? BrushToColor(foreground, session.Opacity));
		session.Session.Restore();
	}

	private static void DrawTextDecorations(IDrawingSession session, List<TextDecorationDrawInfo> decorations)
	{
		foreach (var decoration in decorations)
		{
			var thickness = Math.Max(0.5f, decoration.Thickness);
			if (IsThickUnderline(decoration.Style))
			{
				thickness = Math.Max(2, thickness * 2);
			}
			else if (decoration.Style == global::Microsoft.UI.Text.UnderlineType.Thin)
			{
				thickness = Math.Max(0.5f, thickness / 2);
			}

			switch (decoration.Style)
			{
				case global::Microsoft.UI.Text.UnderlineType.Double:
					var separation = Math.Max(1, thickness * 1.5f);
					DrawDecorationLine(session, decoration, thickness, -separation / 2);
					DrawDecorationLine(session, decoration, thickness, separation / 2);
					break;
				case global::Microsoft.UI.Text.UnderlineType.Wave:
				case global::Microsoft.UI.Text.UnderlineType.HeavyWave:
					DrawWave(session, decoration, thickness, 0);
					break;
				case global::Microsoft.UI.Text.UnderlineType.DoubleWave:
					DrawWave(session, decoration, thickness, -Math.Max(1, thickness));
					DrawWave(session, decoration, thickness, Math.Max(1, thickness));
					break;
				// Dash intervals are in multiples of the stroke thickness.
				case global::Microsoft.UI.Text.UnderlineType.Dotted:
				case global::Microsoft.UI.Text.UnderlineType.ThickDotted:
					DrawDashedLine(session, decoration, thickness, [1, 2], StrokeCap.Round);
					break;
				case global::Microsoft.UI.Text.UnderlineType.Dash:
				case global::Microsoft.UI.Text.UnderlineType.ThickDash:
					DrawDashedLine(session, decoration, thickness, [4, 2], StrokeCap.Butt);
					break;
				case global::Microsoft.UI.Text.UnderlineType.DashDot:
				case global::Microsoft.UI.Text.UnderlineType.ThickDashDot:
					DrawDashedLine(session, decoration, thickness, [4, 2, 1, 2], StrokeCap.Butt);
					break;
				case global::Microsoft.UI.Text.UnderlineType.DashDotDot:
				case global::Microsoft.UI.Text.UnderlineType.ThickDashDotDot:
					DrawDashedLine(session, decoration, thickness, [4, 2, 1, 2, 1, 2], StrokeCap.Butt);
					break;
				case global::Microsoft.UI.Text.UnderlineType.LongDash:
				case global::Microsoft.UI.Text.UnderlineType.ThickLongDash:
					DrawDashedLine(session, decoration, thickness, [8, 3], StrokeCap.Butt);
					break;
				default:
					DrawDecorationLine(session, decoration, thickness, 0);
					break;
			}
		}
	}

	private static void DrawTabLeaders(
		IDrawingSession session,
		List<(float x1, float x2, float baseline, Color color, FontDetails font, global::Microsoft.UI.Text.TabLeader leader)>? leaders)
	{
		if (leaders is null)
		{
			return;
		}

		foreach (var (x1, x2, baseline, color, fontDetails, leader) in leaders)
		{
			if (leader is global::Microsoft.UI.Text.TabLeader.Lines or global::Microsoft.UI.Text.TabLeader.ThickLines)
			{
				var strokeWidth = leader == global::Microsoft.UI.Text.TabLeader.ThickLines ? 2 : 1;
				session.DrawLine(new Vector2(x1, baseline + 1), new Vector2(x2, baseline + 1), color, strokeWidth);
				continue;
			}

			var text = leader switch
			{
				global::Microsoft.UI.Text.TabLeader.Dots => ".",
				global::Microsoft.UI.Text.TabLeader.Dashes => "-",
				global::Microsoft.UI.Text.TabLeader.Equals => "=",
				_ => string.Empty,
			};
			if (text.Length == 0)
			{
				continue;
			}

			var font = fontDetails.FontHandle;
			var (glyphs, positions) = GlyphRunRenderer.Layout(font, text, out var textAdvance);
			var advance = Math.Max(1, textAdvance);
			var leaderGlyphs = new List<ushort>();
			var leaderPositions = new List<Vector2>();
			for (var x = x1; x + advance <= x2 && x - x1 < advance * 4096; x += advance)
			{
				for (var i = 0; i < glyphs.Length; i++)
				{
					leaderGlyphs.Add(glyphs[i]);
					leaderPositions.Add(positions[i] + new Vector2(x, baseline));
				}
			}

			session.DrawGlyphRun(font, CollectionsMarshal.AsSpan(leaderGlyphs), CollectionsMarshal.AsSpan(leaderPositions), 0, color);
		}
	}

	private static void DrawDecorationLine(IDrawingSession session, TextDecorationDrawInfo decoration, float thickness, float yOffset)
		=> session.DrawLine(new Vector2(decoration.X1, decoration.Y + yOffset), new Vector2(decoration.X2, decoration.Y + yOffset), decoration.Color, thickness);

	private static void DrawDashedLine(IDrawingSession session, TextDecorationDrawInfo decoration, float thickness, float[] dashArray, StrokeCap cap)
	{
		var builder = GeometryFactory.Current.CreatePathBuilder();
		builder.MoveTo(new Vector2(decoration.X1, decoration.Y));
		builder.LineTo(new Vector2(decoration.X2, decoration.Y));
		using var path = builder.Build();
		var dashes = new float[dashArray.Length];
		for (var i = 0; i < dashArray.Length; i++)
		{
			dashes[i] = dashArray[i] * thickness;
		}

		using var stroke = path.GetStrokeFillGeometry(new StrokeStyle
		{
			Thickness = thickness,
			StartCap = cap,
			EndCap = cap,
			DashCap = cap,
			DashArray = dashes,
		});
		session.DrawPath(stroke, decoration.Color);
	}

	private static void DrawWave(IDrawingSession session, TextDecorationDrawInfo decoration, float thickness, float yOffset)
	{
		var amplitude = Math.Max(1, decoration.FontSize / 12);
		var step = amplitude * 2;
		var builder = GeometryFactory.Current.CreatePathBuilder();
		builder.MoveTo(new Vector2(decoration.X1, decoration.Y + yOffset));
		var x = decoration.X1;
		var up = true;
		var segments = 0;
		while (x + step < decoration.X2 && segments++ < 4096)
		{
			x += step;
			builder.LineTo(new Vector2(x, decoration.Y + yOffset + (up ? -amplitude : amplitude)));
			up = !up;
		}
		builder.LineTo(new Vector2(decoration.X2, decoration.Y + yOffset));
		using var path = builder.Build();
		session.StrokePath(path, decoration.Color, thickness);
	}

	private static bool IsThickUnderline(global::Microsoft.UI.Text.UnderlineType style)
		=> style is global::Microsoft.UI.Text.UnderlineType.Thick
			or global::Microsoft.UI.Text.UnderlineType.HeavyWave
			or global::Microsoft.UI.Text.UnderlineType.ThickDash
			or global::Microsoft.UI.Text.UnderlineType.ThickDashDot
			or global::Microsoft.UI.Text.UnderlineType.ThickDashDotDot
			or global::Microsoft.UI.Text.UnderlineType.ThickDotted
			or global::Microsoft.UI.Text.UnderlineType.ThickLongDash;

	// Decorations are collected per cluster, but abutting antialiased rects leave a seam where they
	// meet, so contiguous segments of the same line are merged. WinUI has the same granularity: LS and
	// DWrite emit one decoration rect per run per line, not per cluster. Only the last two entries can
	// match, since a run with both decorations appends them in pairs.
	private static void AddDecoration(List<(float x1, float x2, float top, float thickness, Color color)> decorations, float x1, float x2, float top, float thickness, Color color)
	{
		const float joinTolerance = 0.01f;

		for (var i = decorations.Count - 1; i >= 0 && i >= decorations.Count - 2; i--)
		{
			var previous = decorations[i];
			if (previous.top != top || previous.thickness != thickness || previous.color != color)
			{
				continue;
			}

			if (Math.Abs(previous.x2 - x1) <= joinTolerance)
			{
				decorations[i] = (previous.x1, Math.Max(previous.x2, x2), top, thickness, color);
				return;
			}

			if (Math.Abs(x2 - previous.x1) <= joinTolerance)
			{
				decorations[i] = (Math.Min(x1, previous.x1), previous.x2, top, thickness, color);
				return;
			}
		}

		decorations.Add((x1, x2, top, thickness, color));
	}

	public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(int correctionStart, int correctionEnd)
	{
		if (SpellCheckingService is { } spellCheckingService)
		{
			return spellCheckingService.GetSpellCheckSuggestions(_text, WordBoundaries, correctionStart, correctionEnd);
		}
		else
		{
			return null;
		}
	}

	internal IReadOnlyList<RichEditSpellingAnnotationInfo> GetSpellingAnnotations()
	{
		if (_corrections is null || WordBoundaries.Count == 0)
		{
			return Array.Empty<RichEditSpellingAnnotationInfo>();
		}

		var annotations = new List<RichEditSpellingAnnotationInfo>();
		var wordStart = 0;
		for (var i = 0; i < WordBoundaries.Count; i++)
		{
			var wordEnd = WordBoundaries[i];
			if (i < _corrections.Count && _corrections[i] is { } correction)
			{
				var start = Math.Clamp(wordStart + correction.correctionStart, wordStart, wordEnd);
				var end = Math.Clamp(wordStart + correction.correctionEnd, start, wordEnd);
				if (end > start)
				{
					var suggestions = GetSpellCheckSuggestions(start, end)?.suggestions;
					annotations.Add(new RichEditSpellingAnnotationInfo(
						start,
						end,
						_text.Substring(start, end - start),
						suggestions is { Count: > 0 } ? suggestions.ToArray() : Array.Empty<string>()));
				}
			}

			wordStart = wordEnd;
		}

		return annotations;
	}

	private static Color BrushToColor(Brush? brush, float opacity)
	{
		var color = Colors.Black;
		if (brush is SolidColorBrush scb)
		{
			var scbColor = scb.Color;
			color = Color.FromArgb(
				(byte)(scbColor.A * scb.Opacity * opacity),
				scbColor.R,
				scbColor.G,
				scbColor.B);
		}
		else if (brush is GradientBrush gb)
		{
			var gbColor = gb.FallbackColorWithOpacity;
			color = Color.FromArgb(
				(byte)(gbColor.A * opacity),
				gbColor.R,
				gbColor.G,
				gbColor.B);
		}
		else if (brush is XamlCompositionBrushBase xcbb)
		{
			var gbColor = xcbb.FallbackColorWithOpacity;
			color = Color.FromArgb(
				(byte)(gbColor.A * opacity),
				gbColor.R,
				gbColor.G,
				gbColor.B);
		}

		return color;
	}

	private static Color WithOpacity(Color color, float opacity) =>
		Color.FromArgb((byte)(color.A * opacity), color.R, color.G, color.B);

	// Selection fills merge only when they touch or overlap on the same band, so the merged rectangle covers exactly their
	// pixels.
	private static bool AreAdjacent(Rect current, Rect next) =>
		next.Top == current.Top
		&& next.Bottom == current.Bottom
		&& next.Left <= current.Right
		&& next.Right >= current.Left;

	private static bool CanMergeHighContrastBackplates(Rect current, Rect next) =>
		Math.Abs(current.Top - next.Top) <= 1f
		&& Math.Abs(current.Bottom - next.Bottom) <= 1f
		&& next.Left <= current.Right + 1
		&& next.Right >= current.Left - 1;

	private static void FlushSelection(IDrawingSession drawingSession, ref Rect? pendingSelection, CompositionBrush? brush, float opacity)
	{
		if (pendingSelection is { } selection)
		{
			brush?.TryPaint(drawingSession, opacity, selection);
			pendingSelection = null;
		}
	}

	private static void FlushHighContrastBackplate(IDrawingSession drawingSession, ref Rect? pendingBackplate, Color color)
	{
		if (pendingBackplate is { } backplate)
		{
			drawingSession.DrawRect(backplate, color);
			pendingBackplate = null;
		}
	}


	private static Hyperlink? TryGetHyperLink(Inline inline)
	{
		DependencyObject? parent = inline;
		while (parent is TextElement textElement)
		{
			if (parent is Hyperlink hyperlink)
			{
				return hyperlink;
			}
			parent = textElement.GetParent() as DependencyObject;
		}

		return null;
	}

	public Rect GetRectForIndex(int index)
	{
		index = Math.Min(index, _text.Length);

		if (index == 0)
		{
			double alignmentOffset = string.IsNullOrEmpty(_text) ? GetAlignmentOffsetForLine(null) : GetAlignmentOffsetForLine(_lines[0]);
			return new Rect(
				alignmentOffset,
				string.IsNullOrEmpty(_text) ? _endingLineContentTop : GetLineContentTop(0),
				0,
				string.IsNullOrEmpty(_text) ? _endingNewLineLineHeight ?? _defaultFontDetails.LineHeight : _lines[0].lineHeight);
		}

		if (index == _text.Length)
		{
			var (alignmentOffset, lineWidth, height, y) = _endingNewLineLineHeight is { } endingNewLineLineHeight
				? (GetAlignmentOffsetForLine(null), 0, endingNewLineLineHeight, _endingLineContentTop)
				: (GetAlignmentOffsetForLine(_lines[^1]), _lines[^1].width, _lines[^1].lineHeight, GetLineContentTop(_lines.Count - 1));
			return IsLineRightToLeft(_lines[^1]) ?
				new Rect(alignmentOffset, y, 0, height) :
				new Rect(alignmentOffset + lineWidth, y, 0, height);
		}
		else
		{
			return GetClusterRect(GetClusterIndexAt(index));
		}
	}

	public TextGeometryPositionInfo GetGeometryPosition(int adjustedIndex)
	{
		var index = Math.Clamp(adjustedIndex, 0, _text.Length);
		if (_text.Length == 0 || index == _text.Length)
		{
			var caretRect = GetRectForIndex(index) with { Width = 0 };
			var finalKind = TextGeometryPositionKind.Caret
				| TextGeometryPositionKind.FinalEndOfParagraph
				| TextGeometryPositionKind.TrailingEdge;
			if (_text.Length > 0 && IsLineRightToLeft(_lines[^1]))
			{
				finalKind |= TextGeometryPositionKind.RightToLeft;
			}

			return new TextGeometryPositionInfo(caretRect, caretRect, finalKind);
		}

		var clusterIndex = GetClusterIndexAt(index);
		var cluster = GetCluster(clusterIndex);
		var characterRect = GetClusterRect(clusterIndex);
		var clusterLength = Math.Max(1, cluster.end - cluster.start);
		var logicalOffset = Math.Clamp(index - cluster.start, 0, clusterLength);
		var fraction = (double)logicalOffset / clusterLength;
		var caretX = cluster.rtl
			? characterRect.Right - (characterRect.Width * fraction)
			: characterRect.Left + (characterRect.Width * fraction);
		var kind = TextGeometryPositionKind.Text | TextGeometryPositionKind.Caret;
		if (GetInlineObject(cluster, _inlineObjects) is not null)
		{
			kind |= TextGeometryPositionKind.InlineObject;
		}
		if (cluster.rtl)
		{
			kind |= TextGeometryPositionKind.RightToLeft;
		}
		if (logicalOffset == 0)
		{
			kind |= TextGeometryPositionKind.LeadingEdge;
		}
		else if (logicalOffset == clusterLength)
		{
			kind |= TextGeometryPositionKind.TrailingEdge;
		}

		return new TextGeometryPositionInfo(
			characterRect,
			new Rect(caretX, characterRect.Y, 0, characterRect.Height),
			kind);
	}

	private Cluster GetClusterAt(int index) => GetCluster(GetClusterIndexAt(index));

	// One of the lines' clusters (see _clusters).
	private Cluster GetCluster(int index)
	{
		if (_placements is not { } placements)
		{
			return _clusters[index];
		}

		var placed = placements[index];
		var cluster = placed.cluster >= 0 ? _clusters[placed.cluster] : _ellipses![~placed.cluster];
		return cluster with { width = placed.width, rtl = placed.rtl };
	}

	private int GetClusterStart(int index)
	{
		if (_placements is not { } placements)
		{
			return _clusters[index].start;
		}

		var cluster = placements[index].cluster;
		return cluster >= 0 ? _clusters[cluster].start : _ellipses![~cluster].start;
	}

	// The index among the lines' clusters of the last cluster that starts at or before the index: the logical order sorts
	// the clusters by their start.
	private int GetClusterIndexAt(int index)
	{
		var (low, high) = (0, _clustersInLogicalOrder.Length - 1);
		while (low <= high)
		{
			var middle = low + ((high - low) >> 1);
			var start = GetClusterStart(_clustersInLogicalOrder[middle]);
			if (start == index)
			{
				return _clustersInLogicalOrder[middle];
			}

			if (start < index)
			{
				low = middle + 1;
			}
			else
			{
				high = middle - 1;
			}
		}

		return _clustersInLogicalOrder[Math.Max(0, low - 1)];
	}

	// The line that holds one of the lines' clusters: the lines hold them one after another.
	private int GetLineOfCluster(int clusterIndex)
	{
		var (low, high) = (0, _lines.Count - 1);
		while (low < high)
		{
			var middle = low + ((high - low + 1) >> 1);
			if (_lines[middle].clusterStart <= clusterIndex)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}

		return low;
	}

	// The width of a line's clusters up to each one, in visual order.
	private ReadOnlySpan<float> GetPrefixSummedWidths(in Line line)
		=> _prefixSummedWidths.AsSpan(line.clusterStart, line.clusterLast - line.clusterStart + 1);

	private Rect GetClusterRect(int clusterIndex)
	{
		var lineIndex = GetLineOfCluster(clusterIndex);
		var line = _lines[lineIndex];
		var alignmentOffset = GetAlignmentOffsetForLine(line);
		var y = GetLineContentTop(lineIndex);
		var unalignedX = clusterIndex == line.clusterStart
			? (IsLineRightToLeft(line) ? line.width : 0)
			: _prefixSummedWidths[clusterIndex - 1];
		var width = _placements is { } placements ? placements[clusterIndex].width : _clusters[clusterIndex].width;
		return new Rect(alignmentOffset + unalignedX, y, width, line.lineHeight);
	}

	public double GetBaselineForIndex(int index)
	{
		index = Math.Clamp(index, 0, _text.Length);
		if (_text.Length == 0)
		{
			return _endingLineContentTop + _endingLineBaselineOffset;
		}

		if (index == _text.Length && _endingNewLineLineHeight is not null)
		{
			return _endingLineContentTop + _endingLineBaselineOffset;
		}

		var lineIndex = GetLineAt(index).lineIndex;
		var line = _lines[lineIndex];
		var lineTop = GetLineContentTop(lineIndex);
		return lineTop + line.baselineOffset;
	}

	public int VisualLineCount => Math.Max(1, _lines.Count + (_endingNewLineLineHeight is null ? 0 : 1));

	public TextVisualLineInfo GetVisualLine(int lineIndex)
	{
		if ((uint)lineIndex >= (uint)VisualLineCount)
		{
			throw new ArgumentOutOfRangeException(nameof(lineIndex));
		}

		if (lineIndex < _lines.Count)
		{
			var line = _lines[lineIndex];
			var top = GetLineContentTop(lineIndex);
			return new TextVisualLineInfo(
				line.start,
				line.end - line.start,
				lineIndex,
				new Rect(GetAlignmentOffsetForLine(line), top, line.width, line.lineHeight),
				top + line.baselineOffset,
				lineIndex == 0,
				lineIndex == VisualLineCount - 1);
		}

		var start = _lines.Count == 0 ? 0 : _lines[^1].end;
		var height = _endingNewLineLineHeight ?? _defaultFontDetails.LineHeight;
		return new TextVisualLineInfo(
			start,
			_text.Length - start,
			lineIndex,
			new Rect(GetAlignmentOffsetForLine(null), _endingLineContentTop, 0, height),
			_endingLineContentTop + _endingLineBaselineOffset,
			lineIndex == 0,
			true);
	}

	public int GetIndexAt(Point p, bool ignoreEndingNewLine, bool extendedSelection)
	{
		if (_text.Length == 0)
		{
			return extendedSelection ? 0 : -1;
		}

		var contentBottom = _endingNewLineLineHeight is { } endingHeight
			? _endingLineContentTop + endingHeight + (_endingParagraphLayout?.SpaceAfter ?? 0)
			: _xyTable[^1].prefixSummedHeight;
		var isAboveContent = p.Y < 0;
		var isBelowContent = p.Y >= contentBottom;
		if (!extendedSelection && (isAboveContent || isBelowContent))
		{
			return -1;
		}

		if (!isBelowContent && p.Y >= _xyTable[^1].prefixSummedHeight)
		{
			// On the empty line after a trailing line break, whose only caret stop is the end of the text.
			return extendedSelection ? _text.Length : -1;
		}

		int lineIndex;
		if (isAboveContent)
		{
			lineIndex = 0;
		}
		else if (isBelowContent)
		{
			lineIndex = _xyTable.Count - 1;
			var lastLine = _lines[^1];
			var lastLineRtl = IsLineRightToLeft(lastLine);
			var lastLineAlignmentOffset = GetAlignmentOffsetForLine(lastLine);
			if (lastLineRtl && p.X > lastLineAlignmentOffset + lastLine.width || !lastLineRtl && p.X < lastLineAlignmentOffset)
			{
				// corner case: bottom left (or bottom right if rtl) of the box, we can either go to the beginning or the end.
				// we match winui and go to the beginning.

				return 0;
			}

			return _text.Length - (ignoreEndingNewLine && _endingNewLineLineHeight is null ? TrailingCRLFInLine(lastLine) : 0);
		}
		else
		{
			lineIndex = _xyTable.BinarySearch(
				((float)p.Y, default),
				Comparer<(float prefixSummedHeight, Line line)>.Create(
					static (a, b) => a.prefixSummedHeight.CompareTo(b.prefixSummedHeight)));

			if (lineIndex < 0)
			{
				lineIndex = ~lineIndex;
			}
			else if (lineIndex < _xyTable.Count - 1)
			{
				lineIndex++;
			}
		}

		var line = _xyTable[lineIndex].line;
		var alignmentOffset = GetAlignmentOffsetForLine(line);

		if (p.X < alignmentOffset)
		{
			return extendedSelection
				? (IsLineRightToLeft(line) ? line.end - (ignoreEndingNewLine ? TrailingCRLFInLine(line) : 0) : line.start)
				: -1;
		}

		if (p.X >= alignmentOffset + line.width)
		{
			return extendedSelection
				? (IsLineRightToLeft(line) ? line.start : line.end - (ignoreEndingNewLine ? TrailingCRLFInLine(line) : 0))
				: -1;
		}

		var prefixSummedWidths = GetPrefixSummedWidths(line);
		var clusterIndex = prefixSummedWidths.BinarySearch((float)p.X - GetAlignmentOffsetForLine(line));

		if (clusterIndex < 0)
		{
			clusterIndex = ~clusterIndex;
		}

		var cluster = GetCluster(line.clusterStart + clusterIndex);
		var right = prefixSummedWidths[clusterIndex];
		var left = right - cluster.width;
		var closerToLeftEdge = p.X - GetAlignmentOffsetForLine(line) - left < right - (p.X - GetAlignmentOffsetForLine(line));
		var index = cluster.rtl
			? closerToLeftEdge ? cluster.end : cluster.start
			: closerToLeftEdge ? cluster.start : cluster.end;
		return index - (ignoreEndingNewLine && line.end == index ? TrailingCRLFInLine(line) : 0);
	}

	public Hyperlink? GetHyperlinkAt(Point point)
	{
		var index = GetIndexAt(point, false, false);
		if (index == -1)
		{
			return null;
		}

		if (_hyperlinkRanges.Count == 0)
		{
			return null;
		}

		var rangeIndex = _hyperlinkRanges.BinarySearch(
			(index, 0, null!),
			Comparer<(int start, int length, Hyperlink hyperlink)>.Create(static (a, b) => a.start.CompareTo(b.start)));

		if (rangeIndex < 0)
		{
			rangeIndex = ~rangeIndex - 1;
		}

		if (rangeIndex < 0)
		{
			return null;
		}

		var range = _hyperlinkRanges[rangeIndex];
		return index >= range.start && index < range.end ? range.hyperlink : null;
	}

	/// <param name="right">when on a word boundary, decides whether to return the left or the right word</param>
	public (int start, int length) GetWordAt(int index, bool right)
	{
		if (index == 0)
		{
			if (WordBoundaries.Count == 0)
			{
				return (0, 0);
			}
			else
			{
				return (0, WordBoundaries[0]);
			}
		}
		else if (index == _text.Length)
		{
			if (WordBoundaries.Count == 1)
			{
				return (0, _text.Length);
			}
			else
			{
				return (WordBoundaries[^2], _text.Length - WordBoundaries[^2]);
			}
		}
		else
		{
			var prevBoundary = 0;
			foreach (var boundary in WordBoundaries)
			{
				if (index < boundary || boundary == index && !right)
				{
					return (prevBoundary, boundary - prevBoundary);
				}
				prevBoundary = boundary;
			}
			throw new UnreachableException();
		}
	}

	public (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index)
	{
		if (_text.Length == 0 || _lines.Count == 0)
		{
			return (0, 0, true, true, 0);
		}
		if (index >= _lines[^1].end)
		{
			if (_endingNewLineLineHeight is not null)
			{
				return (_lines[^1].end, _text.Length - _lines[^1].end, false, true, _lines.Count);
			}
			else
			{
				return (_lines[^1].start, _lines[^1].end - _lines[^1].start, _lines.Count == 1, true, _lines.Count - 1);
			}
		}

		var lineIndex = _lines.BinarySearch(
			new Line { end = index + 1 },
			Comparer<Line>.Create(static (a, b) => a.end.CompareTo(b.end)));

		if (lineIndex < 0)
		{
			lineIndex = ~lineIndex;
		}

		var line = _lines[lineIndex];
		return (line.start, line.end - line.start, lineIndex == 0, _endingNewLineLineHeight is null && lineIndex == _lines.Count - 1, lineIndex);
	}

	public bool IsBaseDirectionRightToLeft => _rtl;

	/// <summary>The first line at or after <see cref="UnicodeTextOptions.ResumeIndex"/>; the line count when none is.</summary>
	internal int FirstResumedLine => _firstResumedLine;

	internal int LineCount => _lines.Count;

	internal readonly record struct ClusterForTests(int Start, int End, bool RightToLeft, float X, float Width, ushort[] Glyphs);

	internal readonly record struct LineForTests(int Start, int End, float Width, float WidthWithoutTrailingSpaces, float Height, float Baseline, bool HasEllipsis, ClusterForTests[] Clusters);

	// A line's clusters in visual order, with their x in the layout's coordinates.
	internal LineForTests GetLineForTests(int lineIndex)
	{
		var line = _lines[lineIndex];
		var alignmentOffset = GetAlignmentOffsetForLine(line);
		var clusters = new List<ClusterForTests>();
		var x = alignmentOffset;
		for (var index = line.clusterStart; index <= line.clusterLast; index++)
		{
			var cluster = GetCluster(index);
			var clusterGlyphs = GetGlyphs(cluster);
			var glyphs = new ushort[clusterGlyphs.Length];
			for (var i = 0; i < glyphs.Length; i++)
			{
				glyphs[i] = clusterGlyphs[i].GlyphId;
			}
			clusters.Add(new(cluster.start, cluster.end, cluster.rtl, x, cluster.width, glyphs));
			x += cluster.width;
		}
		return new(line.start, line.end, line.width, line.widthWithoutTrailingSpaces, line.lineHeight, line.baselineOffset, line.hasEllipsis, clusters.ToArray());
	}

	// The paragraph's bidi runs as the shaping reads them: the end of each run in the text, and its direction.
	internal IReadOnlyList<(int end, FlowDirection direction)> BidiRunsForTests => _bidiBreaks;

	// The alignment the layout used, relative to the FlowDirection it was laid out with (Left = start):
	// a default-aligned TextBox gets one from its content's direction.
	internal TextAlignment TextAlignment => _textAlignment;

	internal Size AvailableSize => _availableSize;

	public float FirstLineBaseline => (float)GetBaselineForIndex(0);

	private static List<int> GetWords(string text)
	{
		var boundaries = new List<int>();
		AppendBoundaries(/* Word */ 1, text, 0, boundaries);
		var ret = new List<int> { boundaries[0] };
		for (var index = 1; index < boundaries.Count; index++)
		{
			var boundary = boundaries[index];

			if (boundary - ret[^1] == 1 && (char.IsPunctuation(text[boundary - 1]) || char.IsSymbol(text[boundary - 1])) && (char.IsPunctuation(text[ret[^1] - 1]) || char.IsSymbol(text[ret[^1] - 1])))
			{
				ret.RemoveAt(ret.Count - 1);
			}
			else if (Enumerable.Range(ret[^1], boundary - ret[^1]).All(c => text[c] == ' ') && !char.IsWhiteSpace(text[ret[^1] - 1]))
			{
				ret.RemoveAt(ret.Count - 1);
			}
			ret.Add(boundary);
		}

		return ret;
	}

	private int TrailingCRLFInLine(Line? line)
	{
		if (_text.Length == 0)
		{
			return 0;
		}
		return global::Microsoft.UI.Text.TextUnitNavigation.GetHardLineBreakLengthEndingAt(
			_text,
			line?.end ?? _text.Length);
	}

	private float GetAlignmentOffsetForLine(Line? line)
	{
		var (lineWidth, lineWidthWithoutTrailingSpaces) = line is null ? (0, 0) : (line.Value.width, line.Value.widthWithoutTrailingSpaces);
		var totalWidth = (float)_availableSize.Width;
		var textAlignment = ToPhysicalAlignment(line?.textAlignment ?? _endingParagraphAlignment ?? _textAlignment);

		// Paragraph indent adjustments: left indent shifts the content area right,
		// right indent narrows the content area from the right. First-line indent
		// adds to (or subtracts from) the left indent on the paragraph's first visual line.
		var pl = line?.paragraphLayout ?? _endingParagraphLayout;
		var firstLine = line?.isFirstLineOfParagraph ?? true;
		var leftIndent = GetParagraphLeftInset(pl, firstLine);
		var rightIndent = GetParagraphRightInset(pl, firstLine);
		if (!float.IsFinite(totalWidth))
		{
			return leftIndent;
		}
		var contentWidth = Math.Max(0, totalWidth - leftIndent - rightIndent);

		var alignmentWidth = _alignmentIncludesTrailingWhitespace ? lineWidth : lineWidthWithoutTrailingSpaces;
		var alignedStart = textAlignment switch
		{
			TextAlignment.Center when alignmentWidth <= contentWidth => leftIndent + (contentWidth - alignmentWidth) / 2,
			TextAlignment.Right when alignmentWidth <= contentWidth => leftIndent + contentWidth - alignmentWidth,
			// An unstretched justified line (the last one) starts where its own text starts, whatever the FlowDirection.
			TextAlignment.Justify when alignmentWidth <= contentWidth && IsLineRightToLeft(line) => leftIndent + contentWidth - alignmentWidth,
			_ => leftIndent,
		};

		// Logical trailing whitespace is visually on the left for RTL lines. When it is excluded from
		// alignment, offset the full glyph run so the visible extent—not the whitespace—hits the target.
		var visualTrailingOffset = !_alignmentIncludesTrailingWhitespace && IsLineRightToLeft(line)
			? lineWidth - lineWidthWithoutTrailingSpaces
			: 0;
		var alignmentOffset = alignedStart - visualTrailingOffset;
		return IsLineRightToLeft(line)
			? Math.Min(alignmentOffset, totalWidth - lineWidth)
			: Math.Max(alignmentOffset, 0);
	}

	// WinUI mirrors a RightToLeft text element, so its Left/Right mean start/end. Lines here are laid out
	// unmirrored (see UIElement.GetFlowDirectionTransform), so map them to visual sides.
	// Paragraph alignments use the element's flow too, so uniform and mixed RichEditBox paragraphs agree.
	private TextAlignment ToPhysicalAlignment(TextAlignment alignment)
		=> _flowRightToLeft
			? alignment switch
			{
				TextAlignment.Left => TextAlignment.Right,
				TextAlignment.Right => TextAlignment.Left,
				_ => alignment,
			}
			: alignment;

	// See GetAlignmentOffsetForLine: only a left-aligned line ignores the available width.
	private bool AlignmentDependsOnWidth(TextAlignment alignment)
		=> ToPhysicalAlignment(alignment) is TextAlignment.Center or TextAlignment.Right or TextAlignment.Justify;

	private bool IsLineRightToLeft(Line? line)
		=> line?.paragraphLayout?.RightToLeft ?? _endingParagraphLayout?.RightToLeft ?? _rtl;

	private static float GetParagraphMarkerAnchor(ParagraphLayoutInfo layout, float totalWidth)
		=> layout.RightToLeft
			? Math.Max(0, totalWidth - Math.Max(0, layout.RightIndent + layout.FirstLineIndent))
			: Math.Max(0, layout.LeftIndent + layout.FirstLineIndent);

	private static float GetParagraphLeftInset(ParagraphLayoutInfo? layout, bool firstLine)
	{
		if (layout is null)
		{
			return 0;
		}

		if (layout.RightToLeft)
		{
			return Math.Max(0, layout.LeftIndent);
		}

		var origin = firstLine ? Math.Max(0, layout.LeftIndent + layout.FirstLineIndent) : Math.Max(0, layout.LeftIndent);
		return firstLine && layout.IsList ? origin + Math.Max(0, layout.ListTab) : origin;
	}

	private static float GetParagraphRightInset(ParagraphLayoutInfo? layout, bool firstLine)
	{
		if (layout is null)
		{
			return 0;
		}

		if (!layout.RightToLeft)
		{
			return Math.Max(0, layout.RightIndent);
		}

		var origin = firstLine ? Math.Max(0, layout.RightIndent + layout.FirstLineIndent) : Math.Max(0, layout.RightIndent);
		return firstLine && layout.IsList ? origin + Math.Max(0, layout.ListTab) : origin;
	}

	private float GetLineContentTop(int lineIndex)
	{
		var line = _lines[lineIndex];
		return _xyTable[lineIndex].prefixSummedHeight - line.lineHeight - GetLineSpaceAfter(line);
	}

	private static float GetLineBlockHeight(Line line)
		=> GetLineSpaceBefore(line) + line.lineHeight + GetLineSpaceAfter(line);

	private static float GetLineSpaceBefore(Line line)
		=> line is { isFirstLineOfParagraph: true, paragraphLayout: { } layout } ? layout.SpaceBefore : 0;

	private static float GetLineSpaceAfter(Line line)
		=> line is { isLastLineOfParagraph: true, paragraphLayout: { } layout } ? layout.SpaceAfter : 0;

	// ICU UScriptCode values.
	private const int UScriptCommon = 0;
	private const int UScriptInherited = 1;

	// The characters HarfBuzz hides in any font (its is_default_ignorable, src/hb-unicode.hh, 14.4.0, the version
	// HarfBuzzSharp ships, less U+180B-U+180E): a font that lacks one still shapes it as a blank, so it
	// stays in the font of the text around it. A fallback font would split the shaping run and, without a blank glyph of
	// its own (Apple's LastResort), draw a box. Unicode's Default_Ignorable_Code_Point isn't used as is: HarfBuzz draws the
	// Hangul fillers (U+115F, U+1160, U+3164, U+FFA0), U+180F and U+1BCA0-U+1BCA3 like any character, and a Mongolian font
	// draws U+180B-U+180E (the free variation selectors and the vowel separator), so those still go to fallback, which
	// finds a font that draws them.
	private static bool IsDefaultIgnorable(int codepoint) => codepoint switch
	{
		0x00AD or 0x034F or 0x061C or 0xFEFF => true,
		>= 0x17B4 and <= 0x17B5 => true,
		>= 0x200B and <= 0x200F => true,
		>= 0x202A and <= 0x202E => true,
		>= 0x2060 and <= 0x206F => true,
		>= 0xFE00 and <= 0xFE0F => true,
		>= 0xFFF0 and <= 0xFFF8 => true,
		>= 0x1D173 and <= 0x1D17A => true,
		>= 0xE0000 and <= 0xE0FFF => true,
		_ => false,
	};

	/// <param name="fontPending">
	/// Whether a font that could take this codepoint is still loading: the listener is then invalidated when it loads,
	/// and the result may change.
	/// </param>
	private static FontDetails? GetFallbackFont(int codepoint, float fontSize, FontWeight fontWeight, FontStretch fontStretch, FontStyle fontStyle, IFontCacheUpdateListener fontListener, out bool fontPending)
	{
		fontPending = false;
		var symbolsFontTask = FontDetailsCache.GetFont(FeatureConfiguration.Font.SymbolsFont, fontSize, fontWeight, fontStretch, fontStyle);
		if (symbolsFontTask.loadedTask.IsCompleted)
		{
			if (symbolsFontTask.loadedTask.IsCompletedSuccessfully
				&& symbolsFontTask.loadedTask.Result is { } symbolsFont
				&& symbolsFont.FontHandle.ContainsGlyph(codepoint))
			{
				return symbolsFont;
			}
		}
		else
		{
			// Once loaded, the symbols font takes the codepoints it has, even from a fallback returned below.
			fontPending = true;
			InvalidateWhenLoaded(_fontFamilyToListeners, FeatureConfiguration.Font.SymbolsFont, symbolsFontTask.loadedTask, fontListener);
		}

		// The provider resolves installed fonts synchronously and defers only when a fallback must be fetched (browser
		// Noto). A synchronously-resolved font is returned immediately; a deferred one registers a listener that
		// re-invalidates the text once it arrives.
		var fallbackFontTask = FontDetailsCache.GetFontForCodepoint(codepoint, fontSize, fontWeight, fontStretch, fontStyle);
		if (fallbackFontTask.IsCompleted)
		{
			return fallbackFontTask.IsCompletedSuccessfully ? fallbackFontTask.Result : null;
		}

		fontPending = true;
		InvalidateWhenLoaded(_codepointToListeners, codepoint, fallbackFontTask, fontListener);
		return null;
	}

	// Kept out of GetFallbackFont: a lambda there allocates its closure on every call, not only when a font is loading.
	private static void InvalidateWhenLoaded<TKey>(Dictionary<TKey, HashSet<IFontCacheUpdateListener>> listenersByKey, TKey key, Task loading, IFontCacheUpdateListener fontListener)
		where TKey : notnull
	{
		if (!listenersByKey.TryGetValue(key, out var listeners))
		{
			listeners = new();
			listenersByKey[key] = listeners;
		}
		if (listeners.Add(fontListener))
		{
			loading.ContinueWith(_ => NativeDispatcher.Main.Enqueue(() =>
			{
				listeners.Remove(fontListener);
				fontListener.Invalidate();
			}));
		}
	}

	// A lone surrogate shows up when an inline boundary splits a pair or a pair arrives one code unit at a time
	// (typing, an IME commit). It reads as U+FFFD so script and font fallback see a valid code point.
	private static int ReadCodepoint(string text, int index, out int length)
	{
		if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
		{
			length = 2;
			return char.ConvertToUtf32(text[index], text[index + 1]);
		}

		length = 1;
		return char.IsSurrogate(text[index]) ? 0xFFFD : text[index];
	}

	private static float GetClusterCharacterSpacing(in Cluster cluster, List<RunBreak> runBreaks, string text)
		=> cluster.runIndex < 0
			? 0
			: GetEffectiveCharacterSpacing(
				CollectionsMarshal.AsSpan(runBreaks)[cluster.runIndex].characterSpacing,
				cluster.glyphAdvance,
				cluster.containsTab,
				text,
				cluster.start);

	// Mirrors lineservicescallbacks.cpp LineServicesGetRunCharacterWidths: zero-advance glyphs and diacritics (not "spaceable") get no
	// spacing, and spacing never takes an advance below zero.
	private static float GetEffectiveCharacterSpacing(float characterSpacing, float advance, bool containsTab, string text, int start)
		=> characterSpacing == 0 || containsTab || advance <= 0 || IsCombiningMark(text, start)
			? 0
			: Math.Max(characterSpacing, -advance);

	private ReadOnlySpan<Glyph> GetGlyphs(in Cluster cluster)
		=> CollectionsMarshal.AsSpan(cluster.runIndex < 0 ? _ellipsisGlyphs : _glyphs)[cluster.glyphStart..cluster.glyphEnd];

	private static bool IsCombiningMark(string text, int index)
		=> index < text.Length
			&& CharUnicodeInfo.GetUnicodeCategory(text, index) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

	private static bool GetRunHidden(in Cluster cluster, List<RunBreak> runBreaks)
		=> cluster.runIndex >= 0 && CollectionsMarshal.AsSpan(runBreaks)[cluster.runIndex].hidden;

	private static float GetRunBaselineOffset(in Cluster cluster, List<RunBreak> runBreaks)
		=> cluster.runIndex < 0 ? 0 : CollectionsMarshal.AsSpan(runBreaks)[cluster.runIndex].baselineOffset;

	private static bool GetRunOutline(in Cluster cluster, List<RunBreak> runBreaks)
		=> cluster.runIndex >= 0 && CollectionsMarshal.AsSpan(runBreaks)[cluster.runIndex].outline;

	// An inline object occupies a single U+FFFC cluster.
	private static InlineObjectInfo? GetInlineObject(in Cluster cluster, Dictionary<int, InlineObjectInfo>? inlineObjects)
		=> inlineObjects is not null && cluster.end == cluster.start + 1 && inlineObjects.TryGetValue(cluster.start, out var inlineObject)
			? inlineObject
			: null;

	private global::Microsoft.UI.Text.TabLeader GetTabLeader(in Cluster cluster)
		=> _tabLeaders is not null && _tabLeaders.TryGetValue(cluster.start, out var leader) ? leader : global::Microsoft.UI.Text.TabLeader.Spaces;

	private static unsafe void AppendBoundaries(int boundaryType, string text, int outputBaseOffset, List<int> list)
	{
		var localeName = CultureInfo.CurrentUICulture.Name;
		fixed (char* locale = &localeName.GetPinnableReference())
		{
			fixed (char* textPtr = &text.GetPinnableReference())
			{
				var breakIterator = ICU.GetBreakIterator(boundaryType, localeName, (IntPtr)locale, (IntPtr)textPtr, text.Length, out var isCached);
				var next = ICU.GetMethod<ICU.ubrk_next>();
				ICU.GetMethod<ICU.ubrk_first>()(breakIterator);
				while (next(breakIterator) is var boundary && boundary != /* UBRK_DONE */ -1)
				{
					list.Add(boundary + outputBaseOffset);
				}

				if (!isCached)
				{
					ICU.CloseBreakIterator(breakIterator);
				}
			}
		}
	}

	private static void AdjustLinesForInlineObjects(List<Line> lines, Cluster[] clusters, Dictionary<int, InlineObjectInfo> inlineObjects)
	{
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			var minTop = 0f;
			var maxBottom = line.lineHeight;
			var (objectsTop, objectsBottom, onlyObjects) = (float.MaxValue, float.MinValue, true);
			for (var index = line.clusterStart; index <= line.clusterLast; index++)
			{
				if (GetInlineObject(clusters[index], inlineObjects) is { } inlineObject)
				{
					var top = GetInlineObjectTop(inlineObject, line.lineHeight, line.baselineOffset);
					minTop = Math.Min(minTop, top);
					maxBottom = Math.Max(maxBottom, top + inlineObject.Height);
					(objectsTop, objectsBottom) = (Math.Min(objectsTop, top), Math.Max(objectsBottom, top + inlineObject.Height));
				}
				else
				{
					onlyObjects = false;
				}
			}

			if (onlyObjects)
			{
				// As in Line Services, a line of objects alone is as tall as they are: no text, so no font metrics.
				(minTop, maxBottom) = (objectsTop, objectsBottom);
			}

			if (onlyObjects || minTop < 0 || maxBottom > line.lineHeight)
			{
				lines[lineIndex] = line with
				{
					lineHeight = maxBottom - minTop,
					baselineOffset = line.baselineOffset - minTop,
				};
			}
		}
	}

	private static void AdjustLinesForBaselineOffsets(List<Line> lines, Cluster[] clusters, List<RunBreak> runBreaks)
	{
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			var minTop = 0f;
			var maxBottom = line.lineHeight;
			for (var index = line.clusterStart; index <= line.clusterLast; index++)
			{
				var clusterBaselineOffset = GetRunBaselineOffset(clusters[index], runBreaks);
				if (clusterBaselineOffset != 0)
				{
					var font = clusters[index].fontDetails.FontHandle;
					minTop = Math.Min(minTop, line.baselineOffset + font.Ascent - clusterBaselineOffset);
					maxBottom = Math.Max(maxBottom, line.baselineOffset + font.Descent - clusterBaselineOffset);
				}
			}

			if (minTop < 0 || maxBottom > line.lineHeight)
			{
				lines[lineIndex] = line with
				{
					lineHeight = maxBottom - minTop,
					baselineOffset = line.baselineOffset - minTop,
				};
			}
		}
	}

	private static void ApplyParagraphAlignments(List<Line> lines, List<(int end, TextAlignment alignment)> paragraphAlignments)
	{
		var alignmentIndex = 0;
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			while (alignmentIndex < paragraphAlignments.Count - 1 && paragraphAlignments[alignmentIndex].end <= line.start)
			{
				alignmentIndex++;
			}

			lines[lineIndex] = line with { textAlignment = paragraphAlignments[alignmentIndex].alignment };
		}
	}

	private static void ApplyParagraphLayouts(List<Line> lines, List<(int end, ParagraphLayoutInfo layout)> paragraphLayouts, string text)
	{
		var layoutIndex = 0;
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			while (layoutIndex < paragraphLayouts.Count - 1 && paragraphLayouts[layoutIndex].end <= line.start)
			{
				layoutIndex++;
			}

			var isFirstLineOfParagraph = lineIndex == 0
				|| global::Microsoft.UI.Text.TextUnitNavigation.IsParagraphBreakAt(text, lines[lineIndex - 1].end);
			var isLastLineOfParagraph = lineIndex == lines.Count - 1
				|| global::Microsoft.UI.Text.TextUnitNavigation.IsParagraphBreakAt(text, line.end);
			var layout = paragraphLayouts[layoutIndex].layout;
			var adjustedLineHeight = ApplyLineSpacingRule(line.lineHeight, layout);
			lines[lineIndex] = line with
			{
				paragraphLayout = layout,
				isFirstLineOfParagraph = isFirstLineOfParagraph,
				isLastLineOfParagraph = isLastLineOfParagraph,
				lineHeight = adjustedLineHeight,
				baselineOffset = line.baselineOffset + (adjustedLineHeight - line.lineHeight) / 2,
			};
		}
	}

	private static void RemoveTrailingCharacterSpacing(List<Line> lines, Cluster[] clusters, string text, List<RunBreak> runBreaks, Dictionary<int, InlineObjectInfo>? inlineObjects)
	{
		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			var contentEnd = line.end - global::Microsoft.UI.Text.TextUnitNavigation.GetHardLineBreakLengthEndingAt(text, line.end);
			if (contentEnd <= line.start)
			{
				continue;
			}

			var terminalIndex = line.clusterLast;
			while (terminalIndex >= line.clusterStart && clusters[terminalIndex].start >= contentEnd)
			{
				terminalIndex--;
			}

			if (terminalIndex < line.clusterStart
				|| clusters[terminalIndex].containsTab
				|| GetInlineObject(clusters[terminalIndex], inlineObjects) is not null
				|| GetRunHidden(clusters[terminalIndex], runBreaks)
				|| GetClusterCharacterSpacing(clusters[terminalIndex], runBreaks, text) == 0)
			{
				continue;
			}

			ref var terminalCluster = ref clusters[terminalIndex];
			var spacing = GetClusterCharacterSpacing(terminalCluster, runBreaks, text);
			terminalCluster.width -= spacing;
			lines[lineIndex] = line with
			{
				width = line.width - spacing,
				widthWithoutTrailingSpaces = terminalCluster.containsOnlyWhitespace
					? line.widthWithoutTrailingSpaces
					: line.widthWithoutTrailingSpaces - spacing,
			};
		}
	}

	private static void ApplyParagraphJustification(List<Line> lines, Cluster[] clusters, string text, float totalWidth, TextAlignment defaultAlignment)
	{
		if (!float.IsFinite(totalWidth))
		{
			return;
		}

		for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			var line = lines[lineIndex];
			if ((line.textAlignment ?? defaultAlignment) != TextAlignment.Justify
				|| lineIndex == lines.Count - 1
				|| global::Microsoft.UI.Text.TextUnitNavigation.IsHardLineBreakAt(text, line.end))
			{
				continue;
			}

			var contentWidth = Math.Max(0, totalWidth
				- GetParagraphLeftInset(line.paragraphLayout, line.isFirstLineOfParagraph)
				- GetParagraphRightInset(line.paragraphLayout, line.isFirstLineOfParagraph));
			var extraWidth = contentWidth - line.widthWithoutTrailingSpaces;
			if (!(extraWidth > 0))
			{
				continue;
			}

			var nonTrailingEnd = line.end - TrailingWhitespaceLength(text, line);
			var stretchableCharacters = 0;
			for (var index = line.clusterStart; index <= line.clusterLast; index++)
			{
				ref readonly var cluster = ref clusters[index];
				if (cluster.end <= line.end
					&& cluster is { containsOnlyWhitespace: true, containsTab: false }
					&& cluster.end <= nonTrailingEnd)
				{
					stretchableCharacters += cluster.end - cluster.start;
				}
			}
			if (stretchableCharacters == 0)
			{
				continue;
			}

			for (var index = line.clusterStart; index <= line.clusterLast; index++)
			{
				ref var cluster = ref clusters[index];
				if (cluster is { containsOnlyWhitespace: true, containsTab: false }
					&& cluster.end <= nonTrailingEnd)
				{
					var share = extraWidth * (cluster.end - cluster.start) / stretchableCharacters;
					cluster.width += share;
				}
			}

			lines[lineIndex] = line with
			{
				width = line.width + extraWidth,
				widthWithoutTrailingSpaces = contentWidth,
			};
		}
	}

	private static int TrailingWhitespaceLength(string text, Line line)
	{
		var position = line.end;
		while (position > line.start && char.IsWhiteSpace(text[position - 1])
			&& !global::Microsoft.UI.Text.TextUnitNavigation.IsHardLineBreakAt(text, position))
		{
			position--;
		}
		return line.end - position;
	}

	private static float ApplyLineSpacingRule(float naturalLineHeight, ParagraphLayoutInfo pl)
	{
		return pl.LineSpacingRule switch
		{
			global::Microsoft.UI.Text.LineSpacingRule.Single => naturalLineHeight,
			global::Microsoft.UI.Text.LineSpacingRule.OneAndHalf => naturalLineHeight * 1.5f,
			global::Microsoft.UI.Text.LineSpacingRule.Double => naturalLineHeight * 2f,
			global::Microsoft.UI.Text.LineSpacingRule.AtLeast => Math.Max(naturalLineHeight, pl.LineSpacing),
			global::Microsoft.UI.Text.LineSpacingRule.Exactly => pl.LineSpacing > 0 ? pl.LineSpacing : naturalLineHeight,
			global::Microsoft.UI.Text.LineSpacingRule.Multiple => pl.LineSpacing > 0 ? naturalLineHeight * pl.LineSpacing : naturalLineHeight,
			global::Microsoft.UI.Text.LineSpacingRule.Percent => pl.LineSpacing > 0 ? naturalLineHeight * pl.LineSpacing / 100f : naturalLineHeight,
			_ => naturalLineHeight,
		};
	}

	private static float GetInlineObjectTop(InlineObjectInfo inlineObject, float lineHeight, float baselineOffset)
		=> inlineObject.VerticalAlignment switch
		{
			global::Microsoft.UI.Text.VerticalCharacterAlignment.Top => 0,
			global::Microsoft.UI.Text.VerticalCharacterAlignment.Bottom => lineHeight - inlineObject.Height,
			_ => baselineOffset - (inlineObject.Ascent > 0 ? inlineObject.Ascent : inlineObject.Height),
		};

	// This method assumes that the FontDetails with the biggest LineHeight is also the one with the biggest ascent.
	// If that assumption is wrong, we will need an additional lazy parameter for the latter.
	private static (float lineHeight, float baselineOffset) GetLineHeightAndBaselineOffset(TextLineBounds textLineBounds, LineStackingStrategy lineStackingStrategy, float lineHeight, FontDetails fontDetailsWithMaxHeightInLine, bool isFirstLine, bool isLastLine)
	{
		// The font's baseline/descent are constrained by TextLineBounds before they drive line stacking.
		var (fontBaseline, fontLineSpacing) = fontDetailsWithMaxHeightInLine.GetTextLineBoundsMetrics(textLineBounds);
		var fontDescent = fontLineSpacing - fontBaseline;

		if (lineStackingStrategy is LineStackingStrategy.MaxHeight || !(lineHeight > 0))
		{
			return (Math.Max(lineHeight, fontLineSpacing), fontBaseline);
		}
		else if (lineStackingStrategy is LineStackingStrategy.BaselineToBaseline)
		{
			if (isFirstLine)
			{
				return (Math.Min(fontLineSpacing, Math.Max(fontBaseline, lineHeight)), fontBaseline);
			}
			else
			{
				if (isLastLine)
				{
					return (lineHeight + fontDescent, lineHeight);
				}
				else
				{
					return (lineHeight, lineHeight);
				}
			}
		}
		else if (lineStackingStrategy is LineStackingStrategy.BlockLineHeight)
		{
			return (lineHeight, lineHeight - fontDescent);
		}
		else
		{
			throw new ArgumentOutOfRangeException(nameof(lineStackingStrategy));
		}
	}


	private static bool IsLineBreak(string text, int indexAfterLineBreakOpportunity)
		=> global::Microsoft.UI.Text.TextUnitNavigation.IsHardLineBreakAt(text, indexAfterLineBreakOpportunity);

	/// <summary>
	/// Returns the absolute text range of the misspelled word at the given text index,
	/// or null if the index is not on a misspelled word.
	/// </summary>
	public (int correctionStart, int correctionEnd)? GetCorrectionAtIndex(int textIndex)
	{
		if (_corrections is null || WordBoundaries.Count == 0 || textIndex < 0 || textIndex > _text.Length)
		{
			return null;
		}

		var wordStart = 0;
		for (var i = 0; i < WordBoundaries.Count; i++)
		{
			var wordEnd = WordBoundaries[i];
			if (textIndex >= wordStart && textIndex < wordEnd)
			{
				if (i < _corrections.Count && _corrections[i] is { } correction)
				{
					// Convert word-relative offsets to absolute (same as rendering at line 1041)
					var absStart = wordStart + correction.correctionStart;
					var absEnd = wordStart + correction.correctionEnd;
					if (textIndex >= absStart && textIndex < absEnd)
					{
						return (absStart, absEnd);
					}
				}
				return null;
			}
			wordStart = wordEnd;
		}
		return null;
	}
}
