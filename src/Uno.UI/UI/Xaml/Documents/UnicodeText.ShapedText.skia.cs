#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.Text;
using HarfBuzzSharp;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.Buffers;
using Uno.UI;
using Buffer = HarfBuzzSharp.Buffer;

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
		// Font fallback tries the symbols font first.
		private readonly string _symbolsFont;
		private readonly Cluster[]? _clusters;
		private List<int>? _lineOpportunityBreaks;
		private List<int>? _wordBoundaries;

		internal readonly string Text;
		internal readonly List<(int start, int end, Hyperlink hyperlink)> HyperlinkRanges;
		internal readonly List<(int end, Brush? foreground, FlowDirection direction)> RunBreaks;
		internal readonly bool Rtl;
		internal readonly List<(int end, FlowDirection direction)> BidiBreaks;
		// The alignment a layout with no explicit alignment takes from the text: the direction of the first logical bidi run.
		internal readonly TextAlignment AlignmentFromText;
		internal readonly LinkedList<Glyph> Glyphs;

		/// <summary>Whether a later layout can reuse this; text shaped once, or shaped while a font it needs loads, can't.</summary>
		internal bool IsReusable => _inlineStates is not null;

		private ShapedText(
			InlineState[]? inlineStates,
			FlowDirection flowDirection,
			string symbolsFont,
			Cluster[]? clusters,
			string text,
			List<(int start, int end, Hyperlink hyperlink)> hyperlinkRanges,
			List<(int end, Brush? foreground, FlowDirection direction)> runBreaks,
			bool rtl,
			List<(int end, FlowDirection direction)> bidiBreaks,
			TextAlignment alignmentFromText,
			LinkedList<Glyph> glyphs)
		{
			_inlineStates = inlineStates;
			_flowDirection = flowDirection;
			_symbolsFont = symbolsFont;
			_clusters = clusters;
			Text = text;
			HyperlinkRanges = hyperlinkRanges;
			RunBreaks = runBreaks;
			Rtl = rtl;
			BidiBreaks = bidiBreaks;
			AlignmentFromText = alignmentFromText;
			Glyphs = glyphs;
		}

		/// <summary>
		/// What a fresh shaping hands to the layout that asked for it, so that layout doesn't build them again: the open
		/// paragraph bidi, which the layout disposes, and the clusters as a list it may change.
		/// </summary>
		internal readonly record struct FreshShaping(ParagraphBiDi BiDi, LinkedList<Cluster> Clusters);

		internal List<int> LineOpportunityBreaks => _lineOpportunityBreaks ??= GetLineOpportunityBreaks(Text, RunBreaks);

		internal List<int> WordBoundaries => _wordBoundaries ??= GetWords(Text);

		/// <summary>
		/// Returns <paramref name="previous"/> if it was shaped from the same inputs, otherwise shapes the text again.
		/// <paramref name="fresh"/> is set after shaping text that isn't empty, and the caller owns it.
		/// </summary>
		internal static ShapedText GetOrCreate(
			ShapedText? previous,
			Inline[] inlines,
			FlowDirection flowDirection,
			IFontCacheUpdateListener fontListener,
			out FreshShaping? fresh)
		{
			if (previous is not null && previous.Matches(inlines, flowDirection))
			{
				fresh = null;
				return previous;
			}

			return Create(inlines, reusable: true, flowDirection, fontListener, out fresh);
		}

		/// <summary>Shapes text that won't be reused.</summary>
		internal static ShapedText CreateOnce(
			Inline[] inlines,
			FlowDirection flowDirection,
			IFontCacheUpdateListener fontListener,
			out FreshShaping? fresh)
			=> Create(inlines, reusable: false, flowDirection, fontListener, out fresh);

		/// <summary>A copy of the clusters, for a layout to break into lines.</summary>
		internal LinkedList<Cluster> CopyClusters()
			=> new(_clusters ?? throw new InvalidOperationException("Text shaped once has no clusters to copy."));

		// Found in each inline's text on its own: each run break ends the text of one inline.
		private static List<int> GetLineOpportunityBreaks(string text, List<(int end, Brush? foreground, FlowDirection direction)> runBreaks)
		{
			var breaks = new List<int>();
			var start = 0;
			foreach (var (end, _, _) in runBreaks)
			{
				AppendBoundaries(/* Line */ 2, text.Substring(start, end - start), start, breaks);
				start = end;
			}
			return breaks;
		}

		private bool Matches(Inline[] inlines, FlowDirection flowDirection)
		{
			if (_inlineStates is null
				|| _flowDirection != flowDirection
				|| inlines.Length != _inlineStates.Length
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

		/// <param name="reusable">Whether to keep what was read from the inlines, for a later layout to reuse the result.</param>
		private static ShapedText Create(
			Inline[] inlines,
			bool reusable,
			FlowDirection flowDirection,
			IFontCacheUpdateListener fontListener,
			out FreshShaping? fresh)
		{
			fresh = null;
			var symbolsFont = FeatureConfiguration.Font.SymbolsFont;
			var inlineStates = reusable ? new InlineState[inlines.Length] : null;
			var stringBuilder = new StringBuilder();
			var hyperlinkRanges = new List<(int start, int end, Hyperlink hyperlink)>();
			var runBreaks = new List<(int end, Brush? foreground, FlowDirection direction)>();
			var scriptBreaks = new List<int>();
			var fontBreaks = new List<(int end, FontDetails fontDetails)>();
			// Shaping that took a stand-in for a font still loading is redone once that font loads.
			var fontPending = false;

			for (var inlineIndex = 0; inlineIndex < inlines.Length; inlineIndex++)
			{
				var state = InlineState.Read(inlines[inlineIndex], flowDirection);
				if (inlineStates is not null)
				{
					inlineStates[inlineIndex] = state;
				}

				var inlineText = state.Text;
				if (string.IsNullOrEmpty(inlineText))
				{
					continue;
				}

				var inlineStart = stringBuilder.Length;
				stringBuilder.Append(inlineText);

				var currentFontDetails = state.FontInfo;
				int currentScript = 0;
				for (var i = 0; i < inlineText.Length; i += char.IsSurrogate(inlineText, i) ? 2 : 1)
				{
					FontDetails newFontDetails;
					var codepoint = char.ConvertToUtf32(inlineText, i);

					var newScript = ICU.GetMethod<ICU.uscript_getScript>()(char.ConvertToUtf32(inlineText, i), out var errorCode);
					ICU.CheckErrorCode<ICU.uscript_getScript>(errorCode);

					if (newScript != currentScript)
					{
						currentScript = newScript;
						if (i != 0)
						{
							scriptBreaks.Add(inlineStart + i);
						}
					}

					if (!state.FontInfo.SKFont.ContainsGlyph(codepoint))
					{
						newFontDetails = GetFallbackFont(codepoint, (float)state.FontSize, state.FontWeight, state.FontStretch, state.FontStyle, fontListener, out var pending) ?? state.FontInfo;
						fontPending |= pending;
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
				runBreaks.Add((inlineStart + inlineText.Length, state.Foreground, state.Direction));
				fontBreaks.Add((inlineStart + inlineText.Length, currentFontDetails));

				if (state.Hyperlink is { } hyperLink)
				{
					hyperlinkRanges.Add((inlineStart, inlineStart + inlineText.Length, hyperLink));
				}
			}

			var text = stringBuilder.ToString();
			var bidiBreaks = new List<(int end, FlowDirection direction)>();
			var glyphs = new LinkedList<Glyph>();
			if (text.Length == 0)
			{
				return new ShapedText(
					inlineStates, flowDirection, symbolsFont, [], text, hyperlinkRanges, runBreaks,
					flowDirection is FlowDirection.RightToLeft, bidiBreaks, TextAlignment.Left, glyphs);
			}

			TextAlignment? alignmentFromText = null;
			// The paragraph bidi is handed to the layout that caused this shaping, for its per-line reordering.
			var paragraphBiDi = ParagraphBiDi.Create(text, runBreaks, flowDirection);
			var handedOver = false;
			try
			{
				var bidi = paragraphBiDi.Handle;
				var runCount = ICU.GetMethod<ICU.ubidi_countRuns>()(bidi, out var countRunsErrorCode);
				ICU.CheckErrorCode<ICU.ubidi_countRuns>(countRunsErrorCode);
				var rtl = ICU.GetMethod<ICU.ubidi_getParaLevel>()(bidi) is UBIDI_RTL;
				for (var bidiRunIndex = 0; bidiRunIndex < runCount; bidiRunIndex++)
				{
					var level = ICU.GetMethod<ICU.ubidi_getVisualRun>()(bidi, bidiRunIndex, out var logicalStart, out var length);
					CI.Assert(level is UBIDI_LTR or UBIDI_RTL);
					bidiBreaks.Add((logicalStart + length, level is UBIDI_RTL ? FlowDirection.RightToLeft : FlowDirection.LeftToRight));

					if (alignmentFromText is null && logicalStart == 0)
					{
						alignmentFromText = level is UBIDI_RTL ? TextAlignment.Right : TextAlignment.Left;
					}
				}

				var clusterBreaks = new LinkedList<Cluster>();
				foreach (var shapingRun in EnumerateShapingRuns(runBreaks, scriptBreaks, bidiBreaks, fontBreaks))
				{
					using var buffer = new Buffer();
					buffer.AddUtf16(text.AsSpan(shapingRun.start, shapingRun.end - shapingRun.start));
					buffer.GuessSegmentProperties();
					buffer.Direction = shapingRun.direction is FlowDirection.RightToLeft ? Direction.RightToLeft : Direction.LeftToRight;
					shapingRun.fontDetails.Font.Shape(buffer);
					var positions = buffer.GetGlyphPositionSpan();
					var infos = buffer.GetGlyphInfoSpan();
					var count = buffer.Length;

					if (count == 0)
					{
						// Even though textRun is nonempty and fontDetails contains a font that can shape all the characters in it,
						// Font.Shape may still decide to yield 0 glyphs.
						glyphs.AddLast(new Glyph { GlyphPosition = new GlyphPosition(), Codepoint = 0 });
					}
					else
					{
						CI.Assert((buffer.Direction is Direction.LeftToRight && infos[0].Cluster == 0) || (buffer.Direction is Direction.RightToLeft && infos[^1].Cluster == 0));
						if (buffer.Direction is Direction.LeftToRight)
						{
							for (var index = 0; index < infos.Length; index++)
							{
								var info = infos[index];
								var position = positions[index];
								if (index > 0 && info.Cluster != infos[index - 1].Cluster)
								{
									clusterBreaks.AddLast(Cluster.Create(
										text,
										clusterBreaks.Last?.Value.end ?? 0,
										(int)(shapingRun.start + infos[index].Cluster),
										clusterBreaks.Last?.Value.glyphLast?.Next ?? glyphs.First!,
										glyphs.Last!,
										shapingRun.fontDetails));
								}
								glyphs.AddLast(new Glyph { GlyphPosition = position, Codepoint = info.Codepoint });
							}
						}
						else
						{
							for (var index = infos.Length - 1; index >= 0; index--)
							{
								var info = infos[index];
								var position = positions[index];
								if (index < infos.Length - 1 && info.Cluster != infos[index + 1].Cluster)
								{
									clusterBreaks.AddLast(Cluster.Create(
										text,
										clusterBreaks.Last?.Value.end ?? 0,
										(int)(shapingRun.start + infos[index].Cluster),
										clusterBreaks.Last?.Value.glyphLast?.Next ?? glyphs.First!,
										glyphs.Last!,
										shapingRun.fontDetails));
								}
								glyphs.AddLast(new Glyph { GlyphPosition = position, Codepoint = info.Codepoint });
							}
						}

						clusterBreaks.AddLast(Cluster.Create(
							text,
							clusterBreaks.Last?.Value.end ?? 0,
							shapingRun.end,
							clusterBreaks.Last?.Value.glyphLast?.Next ?? glyphs.First!,
							glyphs.Last!,
							shapingRun.fontDetails));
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
					inlineStates, flowDirection, symbolsFont, reusableClusters, text, hyperlinkRanges, runBreaks,
					rtl, bidiBreaks, alignmentFromText ?? (rtl ? TextAlignment.Right : TextAlignment.Left), glyphs);
			}
			finally
			{
				if (!handedOver)
				{
					paragraphBiDi.Dispose();
				}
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
			&& ReferenceEquals(Hyperlink, other.Hyperlink);

		public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Inline), Text, FontInfo);

		internal static InlineState Read(Inline inline, FlowDirection flowDirection)
			=> new(
				inline,
				inline.GetText(),
				inline.FontInfo,
				inline.FontSize,
				inline.FontWeight,
				inline.FontStretch,
				inline.FontStyle,
				inline.Foreground,
				(inline as Run)?.FlowDirection ?? flowDirection,
				TryGetHyperLink(inline));
	}

	/// <summary>An open ICU paragraph bidi, with the text and embedding levels it reads pinned; disposing it closes the bidi, then releases them.</summary>
	private readonly struct ParagraphBiDi : IDisposable
	{
		private readonly byte[]? _embeddingLevels;
		private readonly GCHandle _textPin;
		private readonly GCHandle _embeddingLevelsPin;

		private ParagraphBiDi(IntPtr handle, byte[] embeddingLevels, GCHandle textPin, GCHandle embeddingLevelsPin)
		{
			Handle = handle;
			_embeddingLevels = embeddingLevels;
			_textPin = textPin;
			_embeddingLevelsPin = embeddingLevelsPin;
		}

		internal IntPtr Handle { get; }

		internal static ParagraphBiDi Create(string text, List<(int end, Brush? foreground, FlowDirection direction)> runBreaks, FlowDirection flowDirection)
		{
			var embeddingLevels = ArrayPool<byte>.Shared.Rent(text.Length);
			GCHandle textPin = default, embeddingLevelsPin = default;
			try
			{
				// ICU reads the text and the levels through the pointers setPara stores until the bidi is closed, so they
				// stay pinned until then.
				textPin = GCHandle.Alloc(text, GCHandleType.Pinned);
				embeddingLevelsPin = GCHandle.Alloc(embeddingLevels, GCHandleType.Pinned);
				for (int i = 0; i < runBreaks.Count; i++)
				{
					var (start, count) = i == 0 ? (0, runBreaks[0].end) : (runBreaks[i - 1].end, runBreaks[i].end - runBreaks[i - 1].end);
					var direction = runBreaks[i].direction;
					var level = flowDirection is FlowDirection.LeftToRight
						? (direction is FlowDirection.LeftToRight ? 0 : 1)
						: (direction is FlowDirection.RightToLeft ? 1 : 2); // 2 and not 0 because embedding must increase nesting level when switching direction inside RTL paragraph
					Array.Fill(embeddingLevels, (byte)level, start, count);
				}

				_ = ICU.CreateBiDiAndSetPara(text, 0, text.Length, flowDirection is FlowDirection.RightToLeft ? UBIDI_DEFAULT_RTL : UBIDI_DEFAULT_LTR, out var bidi, embeddingLevels);
				return new ParagraphBiDi(bidi, embeddingLevels, textPin, embeddingLevelsPin);
			}
			catch
			{
				new ParagraphBiDi(IntPtr.Zero, embeddingLevels, textPin, embeddingLevelsPin).Dispose();
				throw;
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

			if (_embeddingLevelsPin.IsAllocated)
			{
				_embeddingLevelsPin.Free();
			}

			if (_embeddingLevels is not null)
			{
				ArrayPool<byte>.Shared.Return(_embeddingLevels);
			}
		}
	}
}
