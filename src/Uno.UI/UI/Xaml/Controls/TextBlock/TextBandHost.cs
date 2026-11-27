#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Documents;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The bands of a long <see cref="TextBlock"/>: one band per 32-line chunk of its text (<see cref="UnicodeText.LinesPerChunk"/>),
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

	private readonly TextVisual _visual;
	// One generation and one list per layer, in _layerOrder. A band's visual of a layer is null while the band has nothing
	// for that layer (plain text has no decorations and no top layer), so the walk doesn't visit empty visuals.
	private readonly ContentGeneration[] _generations;
	private readonly List<TextBandVisual?>[] _bands;
	private readonly Action _onFrameRendered;
	private Media.CompositionTarget? _frameRenderedTarget;
	// The target the text visual renders to, as of the last arrange, so invalidations don't walk up the tree for it.
	private Uno.UI.Composition.ICompositionTarget? _target;
	// The geometry's inputs: the parsed text the owner holds (its identity changes with every new layout) and the padding.
	private IParsedText? _parsedText;
	private Thickness _padding;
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
	private double _width;
	// The band whose top layer draws the caret, -1 for none.
	private int _caretBand = -1;
	// Reused by every band draw, so a draw allocates nothing for the highlights.
	private readonly List<TextHighlighter> _highlighters = new();
	private readonly List<UnicodeText.LineDraw> _lineDraws = new();
	private TextHighlighter? _selectionHighlighter;

	private TextBandHost(TextVisual visual)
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

	/// <summary>The selection the bands last drew, to invalidate only the bands a new selection changes.</summary>
	internal TextBlock.Range DrawnSelection { get; set; }

	// Every band drawn, for tests.
	internal List<(int band, TextDrawLayers layer)>? RecordsForTesting { get; set; }

	// The band visuals invalidated one by one, for tests.
	internal int BandInvalidationsForTesting { get; private set; }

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
	internal static bool Update(TextBlock owner, TextVisual visual, IParsedText parsedText, Thickness padding, double width)
	{
		var host = Find(visual);
		// Long text only, so below the threshold nothing is allocated. The editors' display blocks keep one recording.
		var lines = owner.OwningTextBox is null && parsedText is UnicodeText text ? text.VisualLineCount : 0;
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
				DrawnSelection = owner.Selection,
			};
			host.SetGeometry(owner, parsedText, padding);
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
		if (!ReferenceEquals(parsedText, host._parsedText) || padding != host._padding)
		{
			host._width = width;
			host.SetGeometry(owner, parsedText, padding);
		}
		else if (width != host._width)
		{
			// The same layout at another width: the boxes widen or narrow, the recordings stay.
			host._width = width;
			host.SetBoxes();
			host.PlaceAll();
		}
		return true;
	}

	private void SetGeometry(TextBlock owner, IParsedText parsedText, Thickness padding)
	{
		(_parsedText, _padding) = (parsedText, padding);
		var text = (UnicodeText)parsedText;
		var lines = text.VisualLineCount;
		var count = (lines + LinesPerBand - 1) / LinesPerBand;
		if (_offsets.Length != count)
		{
			Array.Resize(ref _offsets, count);
			Array.Resize(ref _sizes, count);
			Array.Resize(ref _content, count);
			Array.Resize(ref _ink, count);
		}

		for (var band = 0; band < count; band++)
		{
			var first = band * LinesPerBand;
			(_ink[band], _content[band]) = text.GetLinesContent(first, Math.Min(lines, first + LinesPerBand));
		}
		SetBoxes();
		_caretBand = owner.RenderCaret is { } caret ? BandOf(caret.index) : -1;

		SetVisuals(count);
		InvalidateLayers(TextDrawLayers.All);
	}

	// Each band's box: its ink, and across at least the width the text is arranged at, in whole pixels.
	private void SetBoxes()
	{
		for (var band = 0; band < _ink.Length; band++)
		{
			var ink = _ink[band];
			var left = MathF.Floor((float)Math.Min(0, _padding.Left + ink.Left));
			var top = MathF.Floor((float)(_padding.Top + ink.Top));
			var right = MathF.Ceiling((float)Math.Max(_width, _padding.Left + ink.Right));
			_offsets[band] = new Vector3(left, top, 0);
			_sizes[band] = new Vector2(right - left, MathF.Ceiling((float)(_padding.Top + ink.Bottom)) - top);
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

	private TextDrawLayers WantedLayers(int band) => _content[band] | (band == _caretBand ? TextDrawLayers.Top : 0);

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

	private void Place(TextBandVisual visual, int band)
	{
		if (visual.Offset != _offsets[band])
		{
			visual.Offset = _offsets[band];
		}
		if (visual.Size != _sizes[band])
		{
			visual.Size = _sizes[band];
		}
	}

	// The band of the line of the character at index.
	private int BandOf(int index)
		=> _parsedText is { } text && Count > 0 ? Math.Clamp(text.GetLineAt(index).lineIndex / LinesPerBand, 0, Count - 1) : -1;

	/// <summary>The caret moved to <paramref name="index"/> (null: hidden): its band gets a top layer if it has none.</summary>
	internal void SetCaret(int? index)
	{
		if (index is not { } caret || BandOf(caret) is not (>= 0 and var band) || _bands[3][band] is not null)
		{
			return;
		}

		// Kept until the next layout, rather than added and removed with every blink.
		_caretBand = band;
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

	// Back to one recording: the bands, their recordings, their lists and the frame subscription go with the host.
	private void Release()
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
		_parsedText = null;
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
		if (_parsedText is not { } text || Count == 0 || layers == 0 || start == end)
		{
			return;
		}

		(start, end) = (Math.Min(start, end), Math.Max(start, end));
		var first = text.GetLineAt(start).lineIndex / LinesPerBand;
		var last = text.GetLineAt(Math.Max(start, end - 1)).lineIndex / LinesPerBand;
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
		if (_visual.TextOwner is not { } owner || band >= Count)
		{
			return;
		}

		var offset = _offsets[band];
		session.Session.Save();
		session.Session.Translate((float)_padding.Left - offset.X, (float)_padding.Top - offset.Y);
		owner.CollectHighlighters(_highlighters, ref _selectionHighlighter);
		// The caret goes with its band's top layer, which is over every band's fills, decorations and glyphs.
		var layers = layer == TextDrawLayers.Top ? TextDrawLayers.Top | TextDrawLayers.Caret : layer;
		owner.DrawText(session, band * LinesPerBand, LinesPerBand, layers, _highlighters, _lineDraws);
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
		_visual.TextOwner?.RaiseDrawingFinished();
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

	internal override void Paint(in PaintingSession session) => Host.Draw(in session, _band, _layer);

	internal override bool CanPaint() => true;

	internal override bool PaintsWithinOwnSize => true;
}
