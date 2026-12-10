#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Core;
using Windows.Foundation;
using Windows.UI.Text;
using RichEditTextDocument = Microsoft.UI.Text.RichEditTextDocument;

namespace Microsoft.UI.Xaml.Controls;

partial class RichEditBox
{
	private sealed class RichTextLayoutSource : ICustomTextLayout
	{
		private const int MaxCachedResources = 64;
		private readonly RichEditBox _owner;
		private readonly ReusableRichLayoutRun _run = new();
		// Created when first needed: a short plain document needs none of them, and costs what it did on inlines.
		private Dictionary<global::Windows.UI.Color, SolidColorBrush>? _brushes;
		private Dictionary<string, FontFamily>? _fontFamilies;
		private readonly List<RichParagraphLayoutCacheEntry> _paragraphs = new();
		private UnicodeText.ShapingCache? _shapingCache;
		private readonly RichTextFontCacheListener _fontCacheListener;
		private ParagraphListMarkerState _finalListState = new();
		private bool _hadListFormatting;
		private long _textVersion = -1;
		private long _characterFormatVersion = -1;
		private long _paragraphFormatVersion = -1;
		private int _fragmentCount;
		// The document's layout: blocks of whole paragraphs, laid out from the paragraph cache's fragment specs, of which only
		// the ones an edit touched are laid out again. Created at the first layout of a non-empty cache.
		private BlockStack? _stack;
		private StackKey? _stackKey;
		private (double FontScale, bool IgnoreTextScaleFactor)? _runTextScale;
		// The key as the stack takes it (an object), boxed once per change rather than once per layout.
		private object? _boxedStackKey;
		// The inputs of the layout running now, which the feed's block layouts read.
		private TextBlock? _layoutBlock;
		private FontDetails? _layoutFontDetails;
		private Brush? _layoutForeground;

		internal RichTextLayoutSource(RichEditBox owner)
		{
			_owner = owner;
			_fontCacheListener = new RichTextFontCacheListener(this);
		}

		internal int RetainedResourceCount => (_brushes?.Count ?? 0) + (_fontFamilies?.Count ?? 0);

		internal int CachedParagraphCount => _paragraphs.Count;

		internal int FragmentCount => _fragmentCount;

		internal BlockStack? Stack => _stack;

		// Test hook: a feed over the current paragraphs, as the stack's own reads them.
		internal IBlockFeed CreateFeedForTesting() => new RichEditBlockFeed(this);

		internal long ShapingOperationCount => _shapingCache?.ShapeOperationCount ?? 0;

		// Shaped runs kept for laying a block out again (a key change lays out every block): only for a document longer than
		// one block. A shorter one is a single block, which an edit lays out whole anyway.
		private UnicodeText.ShapingCache? BlockShapingCache
			=> _paragraphs.Count > 0 && _paragraphs[^1].End > BlockStack.MinBlockLength ? _shapingCache ??= new() : null;

		internal ParagraphListMarkerState GetFinalListState() => _finalListState.Clone();

		// Math consumes the document's render invalidations without synchronizing the cache, so the cache is dropped and the
		// next rich layout rebuilds it whole rather than applying one partial change to the paragraphs from before math. The
		// block layout goes too: it isn't drawn while math is shown, and leaving math lays every block out again anyway.
		internal void InvalidateParagraphs()
		{
			_paragraphs.Clear();
			(_stack, _stackKey, _boxedStackKey) = (null, null, null);
		}

		internal void Synchronize(
			RichEditTextDocument document,
			IndexedRunCollection<FormatRun> runs,
			IndexedRunCollection<ParagraphRun> paragraphRuns,
			bool renderParagraphAlignments,
			bool renderParagraphLayouts,
			bool hasListFormatting,
			RichEditTextDocument.RenderInvalidation? invalidation)
		{
			var versionsMatch = _textVersion == document.TextVersion
				&& _characterFormatVersion == document.CharacterFormatVersion
				&& _paragraphFormatVersion == document.ParagraphFormatVersion;
			if (versionsMatch && _paragraphs.Count > 0)
			{
				return;
			}

			if (_paragraphs.Count == 0
				|| invalidation is null
				|| invalidation.Value.Full
				|| invalidation.Value.ParagraphSemanticsChanged && (hasListFormatting || _hadListFormatting))
			{
				RebuildAllParagraphs(
					document,
					runs,
					paragraphRuns,
					renderParagraphAlignments,
					renderParagraphLayouts);
			}
			else
			{
				RebuildAffectedParagraphs(
					document,
					runs,
					paragraphRuns,
					renderParagraphAlignments,
					renderParagraphLayouts,
					invalidation.Value);
			}

			UpdateVersions(document);
			_hadListFormatting = hasListFormatting;
		}

		public IParsedText Create(
			Size availableSize,
			Inline[] inlines,
			FontDetails defaultFontDetails,
			UnicodeText.IFontCacheUpdateListener fontListener,
			Brush? defaultForeground,
			TextAlignment? textAlignment,
			out Size size)
		{
			if (_owner._textBoxView?.DisplayBlock is not { } block)
			{
				size = default;
				return EmptyParsedText.Instance;
			}

			_owner._richLayoutCreateCount++;
			_fontCacheListener.Inner = fontListener;
			textAlignment = GetLayoutAlignment(textAlignment, block.FlowDirection);
			var endingParagraphAlignment = ToFlowRelative(block.EndingParagraphAlignment, block.FlowDirection);
			_run.FontListener = _fontCacheListener;

			// The reusable run sits in no TextBlock.Inlines, so a system text-scale change, which resets the font of every
			// inline in the tree, never reaches it: it resets here, for every path, whole or in blocks.
			var textScale = (CoreServices.Instance.FontScale, Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor);
			if (_runTextScale != textScale)
			{
				_run.InvalidateTextScaleFontInfo();
				_runTextScale = textScale;
			}
			if (_paragraphs.Count == 0)
			{
				return new UnicodeText(
					availableSize,
					EnumerateRuns(block, defaultForeground),
					defaultFontDetails,
					block.MaxLines,
					(float)block.LineHeight,
					block.LineStackingStrategy,
					block.TextLineBounds,
					block.FlowDirection,
					textAlignment,
					block.TextWrapping,
					block.TextTrimming,
					block.IsSpellCheckEnabled,
					_fontCacheListener,
					includeTrailingWhitespaceInMeasurement: true,
					block.DefaultTabStop,
					block.EndingParagraphLayout,
					endingParagraphAlignment,
					defaultForeground,
					block.AlignmentIncludesTrailingWhitespace,
					block.IgnoreTrailingCharacterSpacing,
					out size,
					shapingCache: _shapingCache ??= new(),
					includeLineGap: false,
					options: new UnicodeTextOptions { ParagraphDirectionFromRuns = true });
			}

			var layoutKey = new RichParagraphLayoutKey(
				availableSize.Width,
				block.FontFamily.Source,
				block.FontSize,
				block.FontWeight,
				block.FontStyle,
				block.FontStretch,
				block.CharacterSpacing,
				block.IsTextScaleFactorEnabled,
				defaultFontDetails.FontSize,
				defaultFontDetails.FontScaleX,
				block.LineHeight,
				block.LineStackingStrategy,
				block.TextLineBounds,
				block.FlowDirection,
				textAlignment,
				block.TextWrapping,
				block.TextTrimming,
				block.IsSpellCheckEnabled,
				block.DefaultTabStop,
				block.EndingParagraphLayout,
				block.EndingParagraphAlignment,
				defaultForeground,
				block.AlignmentIncludesTrailingWhitespace,
				block.IgnoreTrailingCharacterSpacing);
			if (_paragraphs[^1].End <= BlockStack.MinBlockLength)
			{
				// A document no longer than one block is laid out whole, without a stack, as a TextBox's one line is: the
				// common short document costs what it did. The stack takes over once the document outgrows a block.
				(_stack, _stackKey, _boxedStackKey) = (null, null, null);
				return new UnicodeText(
					availableSize,
					EnumerateBlockRuns(block, 0, _paragraphs[^1].End, defaultForeground),
					defaultFontDetails,
					block.MaxLines,
					(float)block.LineHeight,
					block.LineStackingStrategy,
					block.TextLineBounds,
					block.FlowDirection,
					textAlignment,
					block.TextWrapping,
					block.TextTrimming,
					block.IsSpellCheckEnabled,
					fontListener,
					includeTrailingWhitespaceInMeasurement: true,
					block.DefaultTabStop,
					block.EndingParagraphLayout,
					endingParagraphAlignment,
					defaultForeground,
					block.AlignmentIncludesTrailingWhitespace,
					block.IgnoreTrailingCharacterSpacing,
					out size,
					includeLineGap: false,
					options: new UnicodeTextOptions { ParagraphDirectionFromRuns = true });
			}

			if (_stack is null)
			{
				_stack = new BlockStack(new RichEditBlockFeed(this));
				_stack.Reset(_paragraphs[^1].End);
			}

			var key = new StackKey(
				layoutKey,
				_stack.FontGeneration,
				UnicodeText.CurrentSpellCheckingService,
				CoreServices.Instance.FontScale,
				Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor,
				CultureInfo.CurrentUICulture.Name);
			if (_stackKey != key)
			{
				_stackKey = key;
				_boxedStackKey = key;
			}

			(_layoutBlock, _layoutFontDetails, _layoutForeground) = (block, defaultFontDetails, defaultForeground);
			try
			{
				return _stack.Layout(availableSize.Width, _boxedStackKey!, textAlignment, fontListener, out size);
			}
			finally
			{
				(_layoutBlock, _layoutFontDetails, _layoutForeground) = (null, null, null);
			}
		}

		// WinUI hands RichEdit the control's TextAlignment relative to the FlowDirection and a paragraph's alignment as it is
		// (TextBoxView.cpp, CTextBoxView::TextAlignmentToParagraphAlignment), and a RichEditBox paragraph without one is on the
		// left whatever its content and FlowDirection (measured). UnicodeText reads every alignment relative to the
		// FlowDirection, so the physical ones are mapped to that.
		private TextAlignment GetLayoutAlignment(TextAlignment? textAlignment, FlowDirection flowDirection)
			=> _owner.ParagraphAlignmentOverride is { } paragraphAlignment
				? ToFlowRelative(paragraphAlignment, flowDirection)!.Value
				: textAlignment is null or TextAlignment.DetectFromContent
					? ToFlowRelative(TextAlignment.Left, flowDirection)!.Value
					: textAlignment.Value;

		private static TextAlignment? ToFlowRelative(TextAlignment? physical, FlowDirection flowDirection)
			=> flowDirection is FlowDirection.RightToLeft
				? physical switch
				{
					TextAlignment.Left => TextAlignment.Right,
					TextAlignment.Right => TextAlignment.Left,
					_ => physical,
				}
				: physical;

		// Every input of a block's layout: the display block's (as before), the font generation (a fallback font that loaded),
		// and the ambient inputs a Run and UnicodeText read from statics: the spell-checking service, the system text scale, its
		// opt-out, and the UI language (the ICU line-break locale).
		private readonly record struct StackKey(
			RichParagraphLayoutKey Layout,
			int FontGeneration,
			object? SpellCheckingService,
			double TextScale,
			bool IgnoreTextScaleFactor,
			string UICulture);

		/// <summary>
		/// The paragraph cache as the stack's feed: a block's text is the fragment specs of its paragraphs, projected through
		/// <see cref="ConfigureRun"/>.
		/// </summary>
		/// <remarks>
		/// The feed contract (<see cref="IBlockFeed"/>) holds because the cache reports a change to the stack only after it has
		/// shifted (<see cref="RebuildAffectedParagraphs"/>), and the stack reads the feed only from its layout.
		/// </remarks>
		private sealed class RichEditBlockFeed : IBlockFeed
		{
			private readonly RichTextLayoutSource _source;

			internal RichEditBlockFeed(RichTextLayoutSource source) => _source = source;

			public int NextParagraphEnd(int index)
			{
				var paragraphs = _source._paragraphs;
				var end = paragraphs[^1].End;
				if (index >= end)
				{
					return end;
				}

				var i = _source.FindParagraphIndex(Math.Max(0, index));
				while (i < paragraphs.Count && paragraphs[i].End <= index)
				{
					i++;
				}

				return i < paragraphs.Count ? paragraphs[i].End : end;
			}

			public IParsedText LayOutBlock(int start, int length, in BlockLayoutRequest request, out Size size)
			{
				var source = _source;
				var block = source._layoutBlock!;
				return new UnicodeText(
					new Size(request.Width, double.PositiveInfinity),
					source.EnumerateBlockRuns(block, start, start + length, source._layoutForeground),
					source._layoutFontDetails!,
					maxLines: 0,
					(float)block.LineHeight,
					block.LineStackingStrategy,
					block.TextLineBounds,
					block.FlowDirection,
					request.Alignment,
					block.TextWrapping,
					block.TextTrimming,
					block.IsSpellCheckEnabled,
					request.FontListener,
					includeTrailingWhitespaceInMeasurement: true,
					block.DefaultTabStop,
					block.EndingParagraphLayout,
					ToFlowRelative(block.EndingParagraphAlignment, block.FlowDirection),
					source._layoutForeground,
					block.AlignmentIncludesTrailingWhitespace,
					block.IgnoreTrailingCharacterSpacing,
					out size,
					shapingCache: source.BlockShapingCache,
					suppressEndingNewLineLine: !request.IsLast,
					includeLineGap: false,
					options: new UnicodeTextOptions { BaseRightToLeft = request.BaseRightToLeft, ParagraphDirectionFromRuns = true });
			}
		}

		// The runs of the paragraphs in [start, end), which a block holds whole.
		private IEnumerable<Inline> EnumerateBlockRuns(TextBlock block, int start, int end, Brush? defaultForeground)
		{
			for (var i = FindParagraphIndex(start); i < _paragraphs.Count && _paragraphs[i].Start < end; i++)
			{
				foreach (var spec in _paragraphs[i].Specs)
				{
					ConfigureRun(block, spec, defaultForeground);
					_owner._richLayoutRunVisitCount++;
					yield return _run;
				}
			}
		}

		private IEnumerable<Inline> EnumerateRuns(TextBlock block, Brush? defaultForeground)
		{
			var document = _owner.Document;
			foreach (var spec in _owner.EnumerateRenderFragmentSpecs(
				document,
				document.FormatRuns,
				document.ParagraphRuns,
				0,
				document.TextLength,
				document.HasMixedParagraphAlignments,
				document.HasVisualParagraphFormatting))
			{
				ConfigureRun(block, spec, defaultForeground);
				_owner._richLayoutRunVisitCount++;
				yield return _run;
			}
		}

		private void RebuildAllParagraphs(
			RichEditTextDocument document,
			IndexedRunCollection<FormatRun> runs,
			IndexedRunCollection<ParagraphRun> paragraphRuns,
			bool renderParagraphAlignments,
			bool renderParagraphLayouts)
		{
			_paragraphs.Clear();
			_paragraphs.AddRange(BuildParagraphs(
				document,
				runs,
				paragraphRuns,
				0,
				document.TextLength,
				renderParagraphAlignments,
				renderParagraphLayouts,
				new ParagraphListMarkerState(),
				out _finalListState));
			_fragmentCount = 0;
			foreach (var paragraph in _paragraphs)
			{
				_fragmentCount += paragraph.Specs.Length;
			}
			_stack?.Reset(_paragraphs[^1].End);
		}

		private void RebuildAffectedParagraphs(
			RichEditTextDocument document,
			IndexedRunCollection<FormatRun> runs,
			IndexedRunCollection<ParagraphRun> paragraphRuns,
			bool renderParagraphAlignments,
			bool renderParagraphLayouts,
			RichEditTextDocument.RenderInvalidation invalidation)
		{
			var oldTextLength = _paragraphs[^1].End;
			var first = FindParagraphIndex(Math.Max(0, invalidation.OldStart - 1));
			var lastProbe = invalidation.OldEnd > invalidation.OldStart
				? invalidation.OldEnd - 1
				: invalidation.OldStart;
			var last = FindParagraphIndex(Math.Min(oldTextLength, lastProbe));
			if (invalidation.ParagraphSemanticsChanged)
			{
				first = Math.Max(0, first - 1);
				last = Math.Min(_paragraphs.Count - 1, last + 1);
			}

			var oldReplaceStart = _paragraphs[first].Start;
			var oldReplaceEnd = _paragraphs[last].End;
			var listState = _paragraphs[first].ListStateBefore.Clone();
			var textLengthDelta = document.TextLength - oldTextLength;
			var mappedStart = MapOldRenderPosition(oldReplaceStart, invalidation, textLengthDelta, mapEnd: false);
			var mappedEnd = MapOldRenderPosition(oldReplaceEnd, invalidation, textLengthDelta, mapEnd: true);
			var newReplaceStart = document.GetParagraphStartForRender(Math.Clamp(mappedStart, 0, document.TextLength));
			int newReplaceEnd;
			if (document.TextLength == 0)
			{
				newReplaceEnd = 0;
			}
			else
			{
				var endProbe = Math.Clamp(Math.Max(newReplaceStart, mappedEnd - 1), 0, document.TextLength - 1);
				newReplaceEnd = document.GetParagraphEndForRender(endProbe);
			}

			var replacement = BuildParagraphs(
				document,
				runs,
				paragraphRuns,
				newReplaceStart,
				newReplaceEnd,
				renderParagraphAlignments,
				renderParagraphLayouts,
				listState,
				out _);
			var removedFragmentCount = 0;
			for (var i = first; i <= last; i++)
			{
				removedFragmentCount += _paragraphs[i].Specs.Length;
			}
			_paragraphs.RemoveRange(first, last - first + 1);
			_paragraphs.InsertRange(first, replacement);
			for (var i = first + replacement.Count; i < _paragraphs.Count; i++)
			{
				_paragraphs[i].Start += textLengthDelta;
			}

			// The cache now holds the new text: the paragraphs from the first rebuilt one to the last are the edit's range,
			// which the stack applies at its next layout (an edit queued before the shift would read stale paragraphs).
			_stack?.Replace(Math.Min(oldReplaceStart, newReplaceStart), oldReplaceEnd, oldReplaceEnd + textLengthDelta);

			var addedFragmentCount = 0;
			foreach (var paragraph in replacement)
			{
				addedFragmentCount += paragraph.Specs.Length;
			}
			_fragmentCount += addedFragmentCount - removedFragmentCount;

			if (!AreParagraphsContiguous(document.TextLength))
			{
				RebuildAllParagraphs(
					document,
					runs,
					paragraphRuns,
					renderParagraphAlignments,
					renderParagraphLayouts);
			}
		}

		private List<RichParagraphLayoutCacheEntry> BuildParagraphs(
			RichEditTextDocument document,
			IndexedRunCollection<FormatRun> runs,
			IndexedRunCollection<ParagraphRun> paragraphRuns,
			int start,
			int end,
			bool renderParagraphAlignments,
			bool renderParagraphLayouts,
			ParagraphListMarkerState listState,
			out ParagraphListMarkerState finalListState)
		{
			var paragraphs = new List<RichParagraphLayoutCacheEntry>();
			if (document.TextLength == 0)
			{
				paragraphs.Add(new RichParagraphLayoutCacheEntry(0, 0, [], SnapshotListState(listState)));
				finalListState = listState.Clone();
				return paragraphs;
			}

			var position = Math.Clamp(start, 0, document.TextLength);
			end = Math.Clamp(end, position, document.TextLength);
			while (position < end)
			{
				var paragraphEnd = Math.Min(end, document.GetParagraphEndForRender(position));
				if (paragraphEnd <= position)
				{
					break;
				}

				var listStateBefore = SnapshotListState(listState);
				var specs = _owner.EnumerateRenderFragmentSpecs(
					document,
					runs,
					paragraphRuns,
					position,
					paragraphEnd,
					renderParagraphAlignments,
					renderParagraphLayouts,
					listState).ToArray();
				paragraphs.Add(new RichParagraphLayoutCacheEntry(
					position,
					paragraphEnd - position,
					specs,
					listStateBefore));
				position = paragraphEnd;
			}

			finalListState = listState.Clone();
			return paragraphs;
		}

		private static readonly ParagraphListMarkerState _noListState = new();

		// The state a paragraph starts from, kept immutable: outside a list it is the shared empty state.
		private static ParagraphListMarkerState SnapshotListState(ParagraphListMarkerState state)
			=> !state.PreviousWasList && state.PreviousLevel == 0 && state.Counters.Count == 0 ? _noListState : state.Clone();

		private int FindParagraphIndex(int position)
		{
			if (_paragraphs.Count == 1)
			{
				return 0;
			}

			var low = 0;
			var high = _paragraphs.Count;
			while (low < high)
			{
				var middle = low + ((high - low) / 2);
				if (_paragraphs[middle].Start <= position)
				{
					low = middle + 1;
				}
				else
				{
					high = middle;
				}
			}

			return Math.Clamp(low - 1, 0, _paragraphs.Count - 1);
		}

		private bool AreParagraphsContiguous(int textLength)
		{
			if (_paragraphs.Count == 0 || _paragraphs[0].Start != 0)
			{
				return false;
			}

			var position = 0;
			foreach (var paragraph in _paragraphs)
			{
				if (paragraph.Start != position)
				{
					return false;
				}
				position = paragraph.End;
			}
			return position == textLength;
		}

		private void UpdateVersions(RichEditTextDocument document)
		{
			_textVersion = document.TextVersion;
			_characterFormatVersion = document.CharacterFormatVersion;
			_paragraphFormatVersion = document.ParagraphFormatVersion;
		}

		// Test hook: the runs the stack lays the document out with, one per fragment in text order, each a copy of what
		// ConfigureRun projects (the reusable run itself changes with every fragment).
		internal List<Run> GetRenderedRunsForTesting(TextBlock block)
		{
			var runs = new List<Run>();
			foreach (var paragraph in _paragraphs)
			{
				foreach (var spec in paragraph.Specs)
				{
					ConfigureRun(block, spec, block.Foreground);
					runs.Add(new Run
					{
						Text = _run.Text,
						IsTextScaleFactorEnabled = _run.IsTextScaleFactorEnabled,
						CharacterBackground = _run.CharacterBackground,
						IsHidden = _run.IsHidden,
						RichEditKerningThreshold = _run.RichEditKerningThreshold,
						RichEditLanguageTag = _run.RichEditLanguageTag,
						RichEditTextScript = _run.RichEditTextScript,
						RichEditSmallCaps = _run.RichEditSmallCaps,
						RichEditOutline = _run.RichEditOutline,
						InlineObject = _run.InlineObject,
						FontWeight = _run.FontWeight,
						FontStyle = _run.FontStyle,
						FontStretch = _run.FontStretch,
						RichEditUnderlineType = _run.RichEditUnderlineType,
						TextDecorations = _run.TextDecorations,
						Foreground = _run.Foreground,
						FontSize = _run.FontSize,
						RichEditBaselineOffset = _run.RichEditBaselineOffset,
						CharacterSpacing = _run.CharacterSpacing,
						FontFamily = _run.FontFamily,
						ParagraphAlignment = _run.ParagraphAlignment,
						ParagraphLayout = _run.ParagraphLayout,
						FlowDirection = _run.FlowDirection,
					});
				}
			}

			return runs;
		}

		// The specs' styles for the math layout (each range's length, fonts and foreground), copied from the projection as
		// values, so a math keystroke allocates no Run per fragment.
		internal MathRunStyle[] ProjectStyleRuns(TextBlock block, IEnumerable<RenderFragmentSpec> specs, Brush? defaultForeground)
		{
			var styles = new List<MathRunStyle>();
			foreach (var spec in specs)
			{
				ConfigureRun(block, spec, defaultForeground);
				styles.Add(new MathRunStyle(_run.Text.Length, _run.FontFamily, _run.FontSize, _run.FontWeight, _run.FontStyle, _run.FontStretch, _run.Foreground));
			}

			return styles.ToArray();
		}

		private void ConfigureRun(TextBlock block, RenderFragmentSpec spec, Brush? defaultForeground)
		{
			var format = spec.CharacterFormat;
			_run.BeginUpdate();
			try
			{
				_run.Text = format.AllCaps
					? ToUpperPreservingUtf16Length(spec.SourceText, format.LanguageTag)
					: spec.SourceText;
				_run.IsTextScaleFactorEnabled = block.IsTextScaleFactorEnabled;
				_run.CharacterBackground = format.Background;
				_run.IsHidden = format.Hidden;
				_run.RichEditKerningThreshold = format.Kerning;
				_run.RichEditLanguageTag = string.IsNullOrEmpty(format.LanguageTag) ? null : format.LanguageTag;
				_run.RichEditTextScript = format.TextScript;
				_run.RichEditSmallCaps = format.SmallCaps && !format.AllCaps;
				_run.RichEditOutline = format.Outline;
				_run.InlineObject = format.InlineImage is { } inlineImage
					? new InlineObjectInfo(
						inlineImage.GetDecodedImage(),
						inlineImage.TextureKey,
						inlineImage.Width,
						inlineImage.Height,
						inlineImage.Ascent,
						inlineImage.VerticalAlignment)
					: null;

				_run.FontWeight = new FontWeight((ushort)Math.Clamp(format.GetEffectiveWeight(_owner.FontWeight.Weight), 0, 999));
				_run.FontStyle = format.GetEffectiveFontStyle(_owner.FontStyle);
				_run.FontStretch = format.GetEffectiveFontStretch(_owner.FontStretch);

				var decorations = TextDecorations.None;
				var hasExplicitUnderline = format.Underline is not global::Microsoft.UI.Text.UnderlineType.None
					and not global::Microsoft.UI.Text.UnderlineType.Undefined;
				if (hasExplicitUnderline || format.Link is not null)
				{
					decorations |= TextDecorations.Underline;
					_run.RichEditUnderlineType = hasExplicitUnderline
						? format.Underline
						: global::Microsoft.UI.Text.UnderlineType.Single;
				}
				else
				{
					_run.RichEditUnderlineType = null;
				}
				if (format.Strikethrough)
				{
					decorations |= TextDecorations.Strikethrough;
				}
				_run.TextDecorations = decorations;

				_run.Foreground = format.Foreground is { } foreground
					? GetBrush(foreground)
					: format.Link is not null
						? GetLinkForeground() ?? defaultForeground ?? _owner.Foreground
						: defaultForeground ?? _owner.Foreground;
				var sourceFontSize = format.Size > 0 ? format.Size * DipsPerPoint : block.FontSize;
				_run.FontSize = format.Superscript || format.Subscript
					? sourceFontSize * ScriptFontScale
					: sourceFontSize;
				_run.RichEditBaselineOffset = format.Position * (float)DipsPerPoint;
				if (format.Superscript || format.Subscript)
				{
					_run.RichEditBaselineOffset += (float)(
						sourceFontSize * (format.Superscript ? SuperscriptOffsetEm : SubscriptOffsetEm));
				}

				if (format.Spacing != 0)
				{
					var fontSizeInPoints = format.Size > 0 ? format.Size : (float)(block.FontSize / DipsPerPoint);
					_run.CharacterSpacing = fontSizeInPoints > 0
						? (int)Math.Round(format.Spacing / fontSizeInPoints * 1000, MidpointRounding.AwayFromZero)
						: 0;
				}
				else
				{
					_run.CharacterSpacing = 0;
				}

				_run.FontFamily = string.IsNullOrEmpty(format.Name)
					? _owner.FontFamily
					: GetFontFamily(format.Name);
				_run.ParagraphAlignment = ToFlowRelative(spec.ParagraphAlignment, block.FlowDirection);
				_run.ParagraphLayout = spec.ParagraphLayout;
				_run.FlowDirection = spec.FlowDirection;
			}
			finally
			{
				_run.EndUpdate();
			}
		}

		private SolidColorBrush GetBrush(global::Windows.UI.Color color)
		{
			_brushes ??= new();
			if (!_brushes.TryGetValue(color, out var brush))
			{
				brush = new SolidColorBrush(color);
				if (_brushes.Count < MaxCachedResources)
				{
					_brushes.Add(color, brush);
				}
			}
			return brush;
		}

		private FontFamily GetFontFamily(string name)
		{
			_fontFamilies ??= new(StringComparer.Ordinal);
			if (!_fontFamilies.TryGetValue(name, out var family))
			{
				family = new FontFamily(name);
				if (_fontFamilies.Count < MaxCachedResources)
				{
					_fontFamilies.Add(name, family);
				}
			}
			return family;
		}

		private Brush? GetLinkForeground()
		{
			var core = CoreServices.Instance;
			var theme = ThemeResolution.ResolveOwnerTheme(_owner);
			return core.LookupThemeResource(theme, "HyperlinkForeground") as Brush
				?? core.LookupThemeResource(theme, "SystemControlHyperlinkTextBrush") as Brush;
		}

		private sealed class RichTextFontCacheListener : UnicodeText.IFontCacheUpdateListener
		{
			private readonly RichTextLayoutSource _owner;

			internal RichTextFontCacheListener(RichTextLayoutSource owner)
			{
				_owner = owner;
			}

			internal UnicodeText.IFontCacheUpdateListener? Inner { get; set; }

			public void Invalidate()
			{
				if (_owner._stack is { } stack)
				{
					// The next layout lays every block out again (the font generation is in the key); the stack tells the
					// display block.
					stack.Invalidate();
					return;
				}

				Inner?.Invalidate();
			}
		}
	}

	private sealed class ReusableRichLayoutRun : Run
	{
		private bool _isUpdating;

		public ReusableRichLayoutRun() => OwnerSetsFlowDirection = true;

		internal UnicodeText.IFontCacheUpdateListener? FontListener { get; set; }

		internal void BeginUpdate() => _isUpdating = true;

		internal void EndUpdate() => _isUpdating = false;

		protected override void OnFontFamilyChanged()
		{
			base.OnFontFamilyChanged();
			if (!_isUpdating)
			{
				FontListener?.Invalidate();
			}
		}
	}
}
