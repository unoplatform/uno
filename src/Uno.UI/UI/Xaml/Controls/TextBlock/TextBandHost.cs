#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The bands of a long <see cref="TextBlock"/>, or of a long page of a <see cref="RichTextBlock"/> or
/// <see cref="RichTextBlockOverflow"/> (<see cref="RichTextPageLines"/>): one band per 32-line chunk of its text (<see cref="UnicodeText.LinesPerChunk"/>),
/// each drawn by child visuals of the text's visual, one per <see cref="TextDrawLayers"/> layer it has something for. The
/// render walk culls them one by one and a change re-records only the bands it touches, so a repaint costs what is
/// visible and what changed, not the whole text. The layers stack as one recording draws: every band's fills, then every
/// band's decorations, then every band's glyphs, then every band's top layer.
/// </summary>
/// <remarks>
/// The host holds every bit of band state, so a <see cref="TextBlock"/> pays nothing for it below the threshold: it finds
/// its host through its visual's first child, band 0's fills (<see cref="Find"/>).
/// </remarks>
internal sealed class TextBandHost
{
	/// <summary>A text of this many visual lines or more is recorded in bands.</summary>
	internal const int BandFromLines = 128;

	/// <summary>A banded text goes back to one recording below this many visual lines.</summary>
	internal const int UnbandBelowLines = 96;

	private const int LinesPerBand = UnicodeText.LinesPerChunk;

	// A change that spans more bands than this advances the layers' generations instead: only the visible bands record
	// either way, and one generation costs the same however many bands it covers.
	private const int MaxBandsInvalidatedOneByOne = 8;

	private static readonly TextDrawLayers[] _layerOrder = [TextDrawLayers.Fills, TextDrawLayers.Decorations, TextDrawLayers.Glyphs, TextDrawLayers.Top];

	private readonly ContainerVisual _visual;
	// One generation and one list per layer, in _layerOrder. A band's visual of a layer is null while the band has nothing
	// for that layer (plain text has no decorations and no top layer), so the walk doesn't visit empty visuals.
	private readonly ContentGeneration[] _generations;
	private readonly List<TextBandVisual?>[] _bands;
	private readonly Action _onFrameRendered;
	private Media.CompositionTarget? _frameRenderedTarget;
	// The target the text visual renders to, as of the last arrange, so invalidations don't walk up the tree for it.
	private Uno.UI.Composition.ICompositionTarget? _target;
	// The geometry's inputs: the parsed text the owner holds (its identity changes with every new layout), the padding, and
	// whether the owner's coordinates are mirrored (TextLayoutView).
	private IParsedText? _parsedText;
	private Thickness _padding;
	private bool _mirrored;
	// Whether the owner's drawing is clipped at the text area's end (TextBlock.CutsLine), as of the last arrange.
	private bool _cutsLine;
	// For a page of a RichTextBlock or its overflow, instead of a parsed text: its lines by paragraph.
	private RichTextPageLines? _page;
	// Per band: where its visuals are, in the text visual's coordinates (whole pixels, so that the offset and the
	// counter-translation cancel exactly and a band draws its lines where one recording does), their size, and the layers
	// the layout has something for.
	private Vector3[] _offsets = [];
	private Vector2[] _sizes = [];
	private TextDrawLayers[] _content = [];
	// Per band, what its lines paint, in the text's coordinates; and the width the text was arranged at. A band's box is
	// never narrower than the text visual (bands only split the text vertically), so culling and damage by a band lose
	// nothing that one recording would draw inside the control, and it reaches further where the ink does.
	private global::Windows.Foundation.Rect[] _ink = [];
	// Per band of a block stack, whether its ink is exact or still the margin a band gets until it first draws; and the
	// bands that drew for the first time in this frame, whose boxes are set to their ink after it.
	private bool[] _exact = [];
	private readonly List<int> _firstDrawn = new();
	private double _width;
	// The band whose top layer draws the caret, -1 for none.
	private int _caretBand = -1;
	// Reused by every band draw, so a draw allocates nothing for the highlights.
	private readonly List<TextHighlighter> _highlighters = new();
	private readonly List<UnicodeText.LineDraw> _lineDraws = new();
	private TextHighlighter? _selectionHighlighter;

	private TextBandHost(ContainerVisual visual)
	{
		_visual = visual;
		_generations = new ContentGeneration[_layerOrder.Length];
		_bands = new List<TextBandVisual?>[_layerOrder.Length];
		for (var layer = 0; layer < _layerOrder.Length; layer++)
		{
			_generations[layer] = new ContentGeneration(visual);
			_bands[layer] = new();
		}
		_onFrameRendered = OnFrameRendered;
	}

	internal int Count => _offsets.Length;

	/// <summary>The lines of the page this host bands, or null for a <see cref="TextBlock"/>.</summary>
	internal RichTextPageLines? Page => _page;

	/// <summary>The selection the bands last drew, to invalidate only the bands a new selection changes.</summary>
	internal TextBlock.Range DrawnSelection { get; set; }

	// Every band drawn, for tests.
	internal List<(int band, TextDrawLayers layer)>? RecordsForTesting { get; set; }

	// The band visuals invalidated one by one, for tests.
	internal int BandInvalidationsForTesting { get; private set; }

	// What the last geometry update did, for tests: the bands whose content it computed again, and the bands it made stale.
	internal (int computed, int firstStale, int lastStale) LastUpdateForTesting { get; private set; }

	// The bands whose ink is exact rather than pending, for tests.
	internal int ExactBandsForTesting => Array.FindAll(_exact, exact => exact).Length;

	// The band visuals the text visual has.
	internal int VisualCount
	{
		get
		{
			var count = 0;
			foreach (var layer in _bands)
			{
				foreach (var visual in layer)
				{
					count += visual is null ? 0 : 1;
				}
			}
			return count;
		}
	}

	internal static TextBandHost? Find(ContainerVisual visual)
	{
		var children = visual.Children.InnerList;
		return children.Count > 0 && children[0] is TextBandVisual band ? band.Host : null;
	}

	/// <summary>
	/// Bands the text, unbands it, or moves its bands, as its visual line count and layout ask. Called after arrange, outside
	/// the render walk. An arrange that brings no new layout and no new padding changes nothing. Returns whether the text is
	/// banded.
	/// </summary>
	internal static bool Update(TextBlock owner, TextVisual visual, IParsedText parsedText, Thickness padding, double width, bool mirrored)
	{
		var host = Find(visual);
		// Long text only, so below the threshold nothing is allocated. An editor's display block bands through its block
		// stack; one laid out whole (a single paragraph, a password box) keeps one recording.
		var lines = parsedText switch
		{
			UnicodeText text when owner.OwningTextBox is null => text.VisualLineCount,
			BlockStackParsedText stack => stack.VisualLineCount,
			_ => 0,
		};
		if (host is null)
		{
			if (lines < BandFromLines)
			{
				return false;
			}

			host = new TextBandHost(visual)
			{
				_target = visual.CompositionTarget,
				_caretBand = -1,
				_width = width,
				_mirrored = mirrored,
				DrawnSelection = owner.Selection,
			};
			host.SetGeometry(owner, parsedText, null, padding);
			host._cutsLine = owner.CutsLine(new TextLayoutView(parsedText, padding, width, mirrored).ContentWidth);
			// The text visual records itself again, empty.
			visual.Compositor.InvalidateRender(visual);
			return true;
		}

		if (lines < UnbandBelowLines)
		{
			host.Release();
			visual.Compositor.InvalidateRender(visual);
			return false;
		}

		host._target = visual.CompositionTarget;
		// The owner keeps the parsed text it was given until a new layout replaces it, so the same reference is the same
		// layout: a parsed text doesn't change after it is made.
		if (mirrored != host._mirrored)
		{
			// Every band's box moves to the other side.
			host._mirrored = mirrored;
			host._width = width;
			host.SetGeometry(owner, parsedText, null, padding);
		}
		else if (padding == host._padding && parsedText is BlockStackParsedText next && host._parsedText is BlockStackParsedText current && !ReferenceEquals(next, current))
		{
			// An edit of a block stack: only the bands of the lines it changed.
			host._width = width;
			host.UpdateGeometry(owner, current, next);
		}
		else if (!ReferenceEquals(parsedText, host._parsedText) || padding != host._padding)
		{
			host._width = width;
			host.SetGeometry(owner, parsedText, null, padding);
		}
		else if (width != host._width)
		{
			// The same layout at another width: the boxes widen or narrow, the recordings stay (a mirrored text's move with
			// its right edge, so its bands record again).
			host._width = width;
			host.SetBoxes();
			host.PlaceAll();
			if (mirrored)
			{
				host.InvalidateLayers(TextDrawLayers.All);
			}
		}

		// Once per arrange, not per band and layer recorded: for a Clip text it walks the lines.
		var cutsLine = owner.CutsLine(new TextLayoutView(parsedText, padding, width, mirrored).ContentWidth);
		if (cutsLine != host._cutsLine)
		{
			host._cutsLine = cutsLine;
			host.InvalidateLayers(TextDrawLayers.All);
		}
		return true;
	}

	/// <summary>
	/// Bands a page of a <see cref="RichTextBlock"/> or <see cref="RichTextBlockOverflow"/> as laid out and drawn after its
	/// arrange (<see cref="RichTextPageLines.UpdateBands"/>), or gives its bands the page's new lines: every band records
	/// again when next visible. The page's own offsets place its lines, so the bands have no padding.
	/// </summary>
	internal static void UpdatePage(ContainerVisual visual, RichTextPageLines page, double width)
	{
		var host = Find(visual);
		if (host is null)
		{
			host = new TextBandHost(visual) { _caretBand = -1 };
			// The element's visual records itself again, empty.
			visual.Compositor.InvalidateRender(visual);
		}

		host._target = visual.CompositionTarget;
		host._width = width;
		host.SetGeometry(null, null, page, default);
	}

	/// <summary>Whether a page's bands are of its current lines at this width: an arrange that drew nothing changes nothing.</summary>
	internal bool IsPageGeometryCurrent(double width) => _page is not null && width == _width;

	private void SetGeometry(TextBlock? owner, IParsedText? parsedText, RichTextPageLines? page, Thickness padding)
	{
		(_parsedText, _page, _padding) = (parsedText, page, padding);
		var lines = page?.LineCount ?? parsedText!.VisualLineCount;
		var count = (lines + LinesPerBand - 1) / LinesPerBand;
		if (_offsets.Length != count)
		{
			Array.Resize(ref _offsets, count);
			Array.Resize(ref _sizes, count);
			Array.Resize(ref _content, count);
			Array.Resize(ref _ink, count);
			Array.Resize(ref _exact, count);
		}

		_firstDrawn.Clear();
		for (var band = 0; band < count; band++)
		{
			var first = band * LinesPerBand;
			var end = Math.Min(lines, first + LinesPerBand);
			// A block stack's bands and a page's get their ink when they first draw, so a first layout doesn't walk every glyph
			// of the text.
			_exact[band] = parsedText is not BlockStackParsedText && page is null;
			(_ink[band], _content[band]) = page is not null
				? (page.GetPendingBox(first, end, _width), RichTextPageLines.BandLayers(TextDrawLayers.All))
				: parsedText is BlockStackParsedText stack
					? GetPendingContent(stack, first, end)
					: GetLinesContent(parsedText!, first, end);
		}
		SetBoxes();
		_caretBand = owner?.RenderCaret is { } caret ? BandOf(caret.index) : -1;
		_compositionBands = owner is null ? (-1, -1) : GetCompositionBands(owner);

		SetVisuals(count);
		InvalidateLayers(TextDrawLayers.All);
		LastUpdateForTesting = (count, 0, count - 1);
	}

	private static (global::Windows.Foundation.Rect bounds, TextDrawLayers layers) GetLinesContent(IParsedText text, int firstLine, int endLine)
		=> text is BlockStackParsedText stack ? stack.GetLinesContent(firstLine, endLine) : ((UnicodeText)text).GetLinesContent(firstLine, endLine);

	// A band that hasn't drawn yet: its lines and half its height around them on every side, which holds any ink its
	// glyphs reach, and every layer. Two line lookups, not a walk over its glyphs.
	private (global::Windows.Foundation.Rect bounds, TextDrawLayers layers) GetPendingContent(BlockStackParsedText text, int firstLine, int endLine)
	{
		var top = text.GetVisualLine(firstLine).Bounds.Top;
		var bottom = text.GetVisualLine(endLine - 1).Bounds.Bottom;
		var margin = Math.Max(1, (bottom - top) / 2);
		var width = Math.Max(_width, text.Table.Size.Width);
		return (new global::Windows.Foundation.Rect(-margin, top - margin, width + 2 * margin, bottom - top + 2 * margin), TextDrawLayers.All);
	}

	/// <summary>
	/// The geometry of a new view of the same block stack. The blocks the two tables share at their start, unchanged and in
	/// place, keep their bands; so do those they share at their end when they didn't move. The bands between (and, when the
	/// lines below moved, every band from the first of them on) get their content again from the blocks' cached lines and
	/// are made stale, which records the visible ones in the next frame and the others when they next become visible.
	/// </summary>
	private void UpdateGeometry(TextBlock owner, BlockStackParsedText current, BlockStackParsedText next)
	{
		var (before, after) = (current.Table, next.Table);
		_parsedText = next;
		var common = Math.Min(before.Count, after.Count);
		var prefix = 0;
		while (prefix < common
			&& ReferenceEquals(before.Entries[prefix].Block, after.Entries[prefix].Block)
			&& before.Entries[prefix].FirstLine == after.Entries[prefix].FirstLine
			&& before.Entries[prefix].Top == after.Entries[prefix].Top)
		{
			prefix++;
		}

		var suffix = 0;
		while (suffix < common - prefix && ReferenceEquals(before.Entries[before.Count - 1 - suffix].Block, after.Entries[after.Count - 1 - suffix].Block))
		{
			suffix++;
		}

		var lines = after.LineCount;
		var count = (lines + LinesPerBand - 1) / LinesPerBand;
		if (_offsets.Length != count)
		{
			Array.Resize(ref _offsets, count);
			Array.Resize(ref _sizes, count);
			Array.Resize(ref _content, count);
			Array.Resize(ref _ink, count);
			Array.Resize(ref _exact, count);
		}

		// The page lines [changeStart, changeEnd) were laid out again; the lines below moved unless the blocks after them are
		// where they were.
		var changeStart = prefix < after.Count ? after.Entries[prefix].FirstLine : lines;
		var changeEnd = suffix > 0 ? after.Entries[after.Count - suffix].FirstLine : lines;
		var moved = suffix == 0
			|| before.Entries[before.Count - suffix].FirstLine != after.Entries[after.Count - suffix].FirstLine
			|| before.Entries[before.Count - suffix].Top != after.Entries[after.Count - suffix].Top;
		var firstBand = Math.Min(changeStart / LinesPerBand, count);
		var lastBand = moved ? count - 1 : Math.Min(Math.Max(changeEnd - 1, changeStart) / LinesPerBand, count - 1);
		for (var band = firstBand; band <= lastBand; band++)
		{
			// A band that has drawn keeps exact ink (from the blocks' cached lines); one that hasn't stays pending.
			var first = band * LinesPerBand;
			var end = Math.Min(lines, first + LinesPerBand);
			(_ink[band], _content[band]) = _exact[band] ? next.GetLinesContent(first, end) : GetPendingContent(next, first, end);
		}

		SetBoxes();
		_caretBand = owner.RenderCaret is { } caret ? BandOf(caret.index) : -1;
		_compositionBands = GetCompositionBands(owner);
		SetVisuals(count);
		LastUpdateForTesting = (Math.Max(0, lastBand - firstBand + 1), firstBand, lastBand);
		if (lastBand >= firstBand)
		{
			InvalidateFrom(firstBand, lastBand);
		}
	}

	// The bands first to last (inclusive) of every layer record again: one by one when they are few, else every band from
	// the first to the end in O(1) (more than needed, never less), the ones above keeping their recordings.
	private void InvalidateFrom(int first, int last)
	{
		if (last - first + 1 <= MaxBandsInvalidatedOneByOne)
		{
			InvalidateBands(first, last, TextDrawLayers.All);
			return;
		}

		foreach (var generation in _generations)
		{
			generation.Advance(first);
		}
	}

	// The bands an editor's IME composition covers, whose top layer draws its underline.
	private (int first, int last) _compositionBands = (-1, -1);

	private (int first, int last) GetCompositionBands(TextBlock owner)
		=> owner.OwningTextBox is { IsComposing: true, CompositionUnderlineLength: > 0 } box
			? (BandOf(box.CompositionUnderlineStart), BandOf(box.CompositionUnderlineStart + box.CompositionUnderlineLength))
			: (-1, -1);

	// Each band's box: its ink in the text visual's coordinates, and across at least the width the text is arranged at, in
	// whole pixels.
	private void SetBoxes()
	{
		var view = _page is null ? new TextLayoutView(_parsedText!, _padding, _width, _mirrored) : default;
		for (var band = 0; band < _ink.Length; band++)
		{
			var ink = _page is null ? view.FromEngine(_ink[band]) : _ink[band];
			var left = MathF.Floor((float)Math.Min(0, ink.Left));
			var top = MathF.Floor((float)ink.Top);
			var right = MathF.Ceiling((float)Math.Max(_width, ink.Right));
			_offsets[band] = new Vector3(left, top, 0);
			_sizes[band] = new Vector2(right - left, MathF.Ceiling((float)ink.Bottom) - top);
		}
	}

	private void PlaceAll()
	{
		foreach (var layer in _bands)
		{
			for (var band = 0; band < layer.Count; band++)
			{
				if (layer[band] is { } visual)
				{
					Place(visual, band);
				}
			}
		}
	}

	private TextDrawLayers WantedLayers(int band)
		=> _content[band] | (band == _caretBand || band >= _compositionBands.first && band <= _compositionBands.last ? TextDrawLayers.Top : 0);

	// Makes the visuals match what the bands have, layer by layer and band by band, which is the children's order: a change
	// of length or content touches only the visuals it adds or removes.
	private void SetVisuals(int count)
	{
		var children = _visual.Children;
		foreach (var layer in _bands)
		{
			while (layer.Count > count)
			{
				if (layer[^1] is { } visual)
				{
					Discard(visual);
					children.Remove(visual);
				}
				layer.RemoveAt(layer.Count - 1);
			}
			while (layer.Count < count)
			{
				layer.Add(null);
			}
		}

		Visual? previous = null;
		for (var layer = 0; layer < _layerOrder.Length; layer++)
		{
			for (var band = 0; band < count; band++)
			{
				var visual = _bands[layer][band];
				var wanted = (WantedLayers(band) & _layerOrder[layer]) != 0;
				if (visual is null && wanted)
				{
					visual = Create(layer, band, previous);
				}
				else if (visual is not null && !wanted)
				{
					Discard(visual);
					children.Remove(visual);
					_bands[layer][band] = visual = null;
				}
				else if (visual is not null)
				{
					Place(visual, band);
				}

				previous = visual ?? previous;
			}
		}
	}

	// A new visual of a layer of a band, inserted right above the visual before it in the children's order.
	private TextBandVisual Create(int layer, int band, Visual? previous)
	{
		var visual = new TextBandVisual(_visual.Compositor, _generations[layer], this, band, _layerOrder[layer]);
		Place(visual, band);
		var children = _visual.Children;
		if (previous is null)
		{
			// Band 0's fills: under any other child of the visual.
			children.InsertAtBottom(visual);
		}
		else if (children.Count > 0 && ReferenceEquals(children.InnerList[^1], previous))
		{
			children.InsertAtTop(visual);
		}
		else
		{
			children.InsertAbove(visual, previous);
		}
		_bands[layer][band] = visual;
		return visual;
	}

	// The setters ignore an unchanged value: an unmoved band keeps its recording.
	private void Place(TextBandVisual visual, int band)
	{
		visual.Offset = _offsets[band];
		visual.Size = _sizes[band];
	}

	// The band of the line of the character at index.
	private int BandOf(int index)
		=> _parsedText is { } text && Count > 0 ? Math.Clamp(text.GetLineAt(index).lineIndex / LinesPerBand, 0, Count - 1) : -1;

	/// <summary>The caret moved to <paramref name="index"/> (null: hidden): its band gets a top layer if it has none.</summary>
	internal void SetCaret(int? index)
	{
		if (index is not { } caret || BandOf(caret) is not (>= 0 and var band))
		{
			return;
		}

		// Kept until the next layout, rather than added and removed with every blink. Set even when the band has a top
		// layer already: a band that hasn't drawn has one, and keeps it after its first frame only as the caret's band.
		_caretBand = band;
		if (_bands[3][band] is not null)
		{
			return;
		}

		Visual? previous = null;
		for (var b = band - 1; b >= 0 && previous is null; b--)
		{
			previous = _bands[3][b];
		}
		for (var layer = 2; layer >= 0 && previous is null; layer--)
		{
			for (var b = Count - 1; b >= 0 && previous is null; b--)
			{
				previous = _bands[layer][b];
			}
		}
		Create(3, band, previous);
	}

	/// <summary>
	/// The owner's IME composition changed without a new layout (a commit that leaves the text as it was, an update that
	/// only moves the resolved part): the bands of the old and new underline record their top layer again.
	/// </summary>
	internal void UpdateComposition(TextBlock owner)
	{
		var (old, next) = (_compositionBands, GetCompositionBands(owner));
		_compositionBands = next;
		if (next != old)
		{
			// A band of the new underline may have no top layer yet, and one of the old may no longer need its own.
			SetVisuals(Count);
		}
		if (old.first >= 0)
		{
			InvalidateBands(old.first, old.last, TextDrawLayers.Top);
		}
		if (next.first >= 0)
		{
			InvalidateBands(next.first, next.last, TextDrawLayers.Top);
		}
	}

	// Back to one recording: the bands, their recordings, their lists and the frame subscription go with the host.
	internal void Release()
	{
		var children = _visual.Children;
		var all = children.Count == VisualCount;
		foreach (var layer in _bands)
		{
			foreach (var visual in layer)
			{
				if (visual is not null)
				{
					Discard(visual);
					if (!all)
					{
						children.Remove(visual);
					}
				}
			}
			layer.Clear();
		}
		if (all)
		{
			children.RemoveAll();
		}

		_offsets = [];
		_sizes = [];
		_content = [];
		_exact = [];
		_firstDrawn.Clear();
		_parsedText = null;
		_page = null;
		_highlighters.Clear();
		UnsubscribeFromFrameRendered();
	}

	// A visual going away gives its recording back now, not when it is collected.
	private static void Discard(TextBandVisual visual) => visual.InvalidatePaint();

	/// <summary>
	/// The text left the tree: the bands give their recordings back now, and record again when they are next visible.
	/// </summary>
	internal void DiscardRecordings()
	{
		foreach (var layer in _bands)
		{
			foreach (var visual in layer)
			{
				visual?.InvalidatePaint();
			}
		}
		UnsubscribeFromFrameRendered();
	}

	/// <summary>Every band of these layers records again when it is next visible. O(1) whatever the band count.</summary>
	internal void InvalidateLayers(TextDrawLayers layers)
	{
		for (var layer = 0; layer < _layerOrder.Length; layer++)
		{
			if ((layers & _layerOrder[layer]) != 0)
			{
				_generations[layer].Advance();
			}
		}
	}

	/// <summary>The bands holding the characters [<paramref name="start"/>, <paramref name="end"/>) record these layers again.</summary>
	internal void InvalidateRange(int start, int end, TextDrawLayers layers)
	{
		if (Count == 0 || layers == 0 || start == end)
		{
			return;
		}

		(start, end) = (Math.Min(start, end), Math.Max(start, end));
		int first, last;
		if (_page is { } page)
		{
			if (!page.TryGetLines(start, end, out var firstLine, out var lastLine))
			{
				return; // on another page
			}
			(first, last) = (firstLine / LinesPerBand, lastLine / LinesPerBand);
		}
		else if (_parsedText is { } text)
		{
			first = text.GetLineAt(start).lineIndex / LinesPerBand;
			last = text.GetLineAt(Math.Max(start, end - 1)).lineIndex / LinesPerBand;
		}
		else
		{
			return;
		}
		if (last - first + 1 > MaxBandsInvalidatedOneByOne)
		{
			InvalidateLayers(layers);
			return;
		}
		InvalidateBands(first, last, layers);
	}

	/// <summary>The bands of the old and new selected characters that differ record these layers again.</summary>
	internal void InvalidateSelectionChange(TextBlock.Range drawn, TextBlock.Range selection, TextDrawLayers layers)
	{
		var (start0, end0) = (Math.Min(drawn.start, drawn.end), Math.Max(drawn.start, drawn.end));
		var (start1, end1) = (Math.Min(selection.start, selection.end), Math.Max(selection.start, selection.end));
		if (start0 == end0 || start1 == end1 || end0 <= start1 || end1 <= start0)
		{
			// Appeared, went, stayed empty, or moved to characters it didn't cover: each selection's own bands, rather than
			// every band between them.
			InvalidateRange(start0, end0, layers);
			InvalidateRange(start1, end1, layers);
			return;
		}

		// Overlapping: the characters between the old and new starts, and between the old and new ends.
		if (start0 != start1)
		{
			InvalidateRange(start0, start1, layers);
		}
		if (end0 != end1)
		{
			InvalidateRange(end0, end1, layers);
		}
	}

	/// <summary>The bands of these ranges (<see cref="TextRange"/>s) record these layers again.</summary>
	internal void InvalidateRanges(global::System.Collections.IEnumerable? ranges, TextDrawLayers layers)
	{
		if (ranges is null)
		{
			return;
		}

		var count = 0;
		foreach (var item in ranges)
		{
			if (item is TextRange range && range.Length > 0)
			{
				// Past a range per band, one generation for all of them is cheaper.
				if (++count > Count)
				{
					InvalidateLayers(layers);
					return;
				}
				InvalidateRange(range.StartIndex, range.StartIndex + range.Length, layers);
			}
		}
	}

	/// <summary>The band holding the line of the character <paramref name="index"/> records these layers again.</summary>
	internal void InvalidateIndex(int index, TextDrawLayers layers)
	{
		if (BandOf(index) is >= 0 and var band)
		{
			InvalidateBands(band, band, layers);
		}
	}

	/// <summary>The bands holding the page lines [<paramref name="firstLine"/>, <paramref name="endLine"/>) record these layers again.</summary>
	internal void InvalidateLines(int firstLine, int endLine, TextDrawLayers layers)
	{
		if (Count > 0 && endLine > firstLine)
		{
			InvalidateBands(firstLine / LinesPerBand, (endLine - 1) / LinesPerBand, layers);
		}
	}

	private void InvalidateBands(int first, int last, TextDrawLayers layers)
	{
		(first, last) = (Math.Clamp(first, 0, Count - 1), Math.Clamp(last, 0, Count - 1));
		for (var layer = 0; layer < _layerOrder.Length; layer++)
		{
			if ((layers & _layerOrder[layer]) != 0)
			{
				for (var band = first; band <= last; band++)
				{
					if (_bands[layer][band] is { } visual)
					{
						visual.InvalidatePaint();
						BandInvalidationsForTesting++;
					}
				}
			}
		}
		_target?.RequestNewFrame();
	}

	internal void Draw(in Visual.PaintingSession session, int band, TextDrawLayers layer)
	{
		var owner = (_visual as TextVisual)?.TextOwner;
		if (band >= Count || (owner is null && _page is null))
		{
			return;
		}

		if (!_exact[band] && (_page is not null || _parsedText is BlockStackParsedText))
		{
			// Drawn where its pending box put it; the box becomes its ink after the frame (OnFrameRendered).
			var first = band * LinesPerBand;
			(_ink[band], _content[band]) = _page is { } lines
				? lines.GetLinesContent(first, Math.Min(lines.LineCount, first + LinesPerBand))
				: ((BlockStackParsedText)_parsedText!).GetLinesContent(first, Math.Min(_parsedText!.VisualLineCount, first + LinesPerBand));
			_exact[band] = true;
			_firstDrawn.Add(band);
		}

		var offset = _offsets[band];
		if (_page is { } page)
		{
			// A page has no padding (UpdatePage): its own offsets place its lines.
			session.Session.Save();
			session.Session.Translate((float)_padding.Left - offset.X, (float)_padding.Top - offset.Y);
			page.Paint(session, band * LinesPerBand, LinesPerBand, layer);
		}
		else
		{
			var view = new TextLayoutView(_parsedText!, _padding, _width, _mirrored);
			view.PushContentTransform(session.Session, new Vector2(offset.X, offset.Y));
			if (_cutsLine)
			{
				owner!.PushCutClip(session.Session, view.ContentWidth);
			}
			owner!.CollectHighlighters(_highlighters, ref _selectionHighlighter);
			// The caret goes with its band's top layer, which is over every band's fills, decorations and glyphs.
			var layers = layer == TextDrawLayers.Top ? TextDrawLayers.Top | TextDrawLayers.Caret : layer;
			owner.DrawText(session, band * LinesPerBand, LinesPerBand, layers, _highlighters, _lineDraws);
		}
		session.Session.Restore();
		RecordsForTesting?.Add((band, layer));

		// Once per frame in which a band recorded, after the frame, as one recording raises it once per draw.
		if (_frameRenderedTarget is null && _target is Media.CompositionTarget target)
		{
			_frameRenderedTarget = target;
			target.FrameRendered += _onFrameRendered;
		}
	}

	private void OnFrameRendered()
	{
		UnsubscribeFromFrameRendered();
		if (_firstDrawn.Count > 0)
		{
			// The bands that drew for the first time take their ink's box and layers, and record once more there.
			SetBoxes();
			SetVisuals(Count);
			foreach (var band in _firstDrawn)
			{
				if (band < Count)
				{
					InvalidateBands(band, band, TextDrawLayers.All);
				}
			}
			_firstDrawn.Clear();
		}
		(_visual as TextVisual)?.TextOwner?.RaiseDrawingFinished();
	}

	private void UnsubscribeFromFrameRendered()
	{
		if (_frameRenderedTarget is { } target)
		{
			_frameRenderedTarget = null;
			target.FrameRendered -= _onFrameRendered;
		}
	}
}

/// <summary>One layer of one band of a <see cref="TextBandHost"/>.</summary>
internal sealed class TextBandVisual : ContentGenerationVisual
{
	private readonly int _band;
	private readonly TextDrawLayers _layer;

	internal TextBandVisual(Compositor compositor, ContentGeneration generation, TextBandHost host, int band, TextDrawLayers layer)
		: base(compositor, generation)
	{
		Host = host;
		_band = band;
		_layer = layer;
	}

	internal TextBandHost Host { get; }

	// A band from an edit's band on goes stale with one advance of its layer's generation.
	internal override int GenerationOrder => _band;

	internal override void Paint(in PaintingSession session) => Host.Draw(in session, _band, _layer);

	internal override bool CanPaint() => true;

	internal override bool PaintsWithinOwnSize => true;
}
