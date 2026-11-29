#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace Microsoft.UI.Xaml.Controls;

internal partial class TextBoxView
{
	// Spell-check squiggles sit below the line box, below the descenders. The scroll presenter clips the text to its
	// lines, so the squiggles are drawn in a layer on the content element instead: above the text, clipped to the
	// padding box, which leaves the text's own clipping as it is. The layer exists only while there is a squiggle to
	// draw, so a text box without one (spell check off, a password box, a number box) pays nothing for it.
	private SpellCheckSquiggleVisual? _squiggleVisual;
	private ContentControl? _squiggleHost;

	private static Action<TextBoxView>? _squigglesRecordedForTesting;
	private static Action<TextBoxView, int, int>? _squiggleBandRecordedForTesting;

	/// <summary>Calls <paramref name="onRecorded"/> with the view, the band's first line and its squiggle count each time a band of squiggles records.</summary>
	internal static IDisposable ObserveSquiggleBandRecordsForTesting(Action<TextBoxView, int, int> onRecorded)
	{
		var previous = _squiggleBandRecordedForTesting;
		_squiggleBandRecordedForTesting = onRecorded;
		return Uno.Disposables.Disposable.Create(() => _squiggleBandRecordedForTesting = previous);
	}

	/// <summary>The squiggle layer's bands, for tests (0 without a layer).</summary>
	internal int SquiggleBandCountForTesting => _squiggleVisual?.BandCount ?? 0;

	/// <summary>Calls <paramref name="onRecorded"/> with the view each time a text box records its squiggles.</summary>
	internal static IDisposable ObserveSquiggleRecordsForTesting(Action<TextBoxView> onRecorded)
	{
		var previous = _squigglesRecordedForTesting;
		_squigglesRecordedForTesting = onRecorded;
		return Uno.Disposables.Disposable.Create(() => _squigglesRecordedForTesting = previous);
	}

	internal SpellCheckSquiggleStrokes? SquiggleStrokes => _squiggleVisual?.Strokes;

	/// <summary>Where the layer places the text's own coordinates in the host: for tests.</summary>
	internal Matrix4x4? SquigglePlacement => _squiggleVisual?.Placement;

	internal void AttachSpellCheckSquiggles(ContentControl host)
	{
		if (!ReferenceEquals(_squiggleHost, host))
		{
			ReleaseSquiggleLayer();
			_squiggleHost = host;
		}

		UpdateSquiggleLayer();
	}

	// A parsed text's squiggles are fixed by its text and layout, so only a new parse changes them.
	internal void OnDisplayBlockParsedTextChanged() => UpdateSquiggleLayer();

	// Raised by the scroll presenter where it applies an offset to the text, so the squiggles move in the same frame.
	internal void OnDisplayBlockScrolled() => UpdateSquiggleTransform();

	private void UpdateSquiggleLayer()
	{
		if (_squiggleHost is not { } host)
		{
			return;
		}

		if (!DisplayBlock.IsSpellCheckEnabled || !DisplayBlock.ParsedText.HasSpellCheckSquiggles)
		{
			ReleaseSquiggleLayer();
			return;
		}

		if (_squiggleVisual is { } layer)
		{
			layer.InvalidateSquiggles();
			return;
		}

		_squiggleVisual = new SpellCheckSquiggleVisual(host.Visual.Compositor, this);
		ElementCompositionPreview.SetElementChildVisual(host, _squiggleVisual);
		host.SizeChanged += OnSquiggleHostSizeChanged;
		host.Loaded += OnSquiggleHostLoaded;
		host.Unloaded += OnSquiggleHostUnloaded;
		// Not the text's own arrange: an element between it and the host can move it without arranging it again.
		DisplayBlock.LayoutUpdated += OnSquiggleSourceLayoutUpdated;
		UpdateSquiggleVisualSize();
	}

	private void ReleaseSquiggleLayer()
	{
		if (_squiggleVisual is not { } layer)
		{
			return;
		}

		if (_squiggleHost is { } host)
		{
			ElementCompositionPreview.SetElementChildVisual(host, null);
			host.SizeChanged -= OnSquiggleHostSizeChanged;
			host.Loaded -= OnSquiggleHostLoaded;
			host.Unloaded -= OnSquiggleHostUnloaded;
		}

		DisplayBlock.LayoutUpdated -= OnSquiggleSourceLayoutUpdated;
		layer.ReleaseRecording();
		_squiggleVisual = null;
	}

	// The template's own visuals are added after the layer when the host is first templated; re-adding the layer
	// puts it back on top of them.
	private void OnSquiggleHostLoaded(object sender, RoutedEventArgs e)
	{
		if (_squiggleHost is { } host && _squiggleVisual is { } layer)
		{
			ElementCompositionPreview.SetElementChildVisual(host, layer);
			UpdateSquiggleTransform();
			layer.InvalidateSquiggles();
		}
	}

	// An unloaded text box may be kept for later: it lets go of its strokes and recording until it is loaded again.
	private void OnSquiggleHostUnloaded(object sender, RoutedEventArgs e) => _squiggleVisual?.ReleaseRecording();

	private void OnSquiggleHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSquiggleVisualSize();

	private void OnSquiggleSourceLayoutUpdated(object? sender, object e) => UpdateSquiggleTransform();

	private void UpdateSquiggleVisualSize()
	{
		if (_squiggleHost is { } host && _squiggleVisual is { } visual)
		{
			visual.Size = new Vector2((float)host.ActualWidth, (float)host.ActualHeight);
			UpdateSquiggleTransform();
		}
	}

	// The squiggles are recorded in the text's own coordinates and placed by the source-to-host transform: the
	// padding, the scroll, the right-to-left mirror. Moving them never records them again.
	private void UpdateSquiggleTransform()
	{
		if (_squiggleHost is { } host && _squiggleVisual is { } layer)
		{
			var source = DisplayBlock;
			var padding = source.Padding;
			layer.SetPlacement(Matrix3x2.CreateTranslation((float)padding.Left, (float)padding.Top) * UIElement.GetTransform(from: source, to: host));
		}
	}

	private sealed class SpellCheckSquiggleVisual : ContainerVisual
	{
		// The squiggles are recorded in bands of this many lines, as the text's own bands are: the walk culls the bands out of
		// view, and an edit makes them all stale in O(1), so only the bands in view record again.
		private const int LinesPerBand = UnicodeText.LinesPerChunk;

		private readonly ContainerVisual _placement;
		private readonly ContentGeneration _generation;
		private readonly TextBoxView _owner;
		private readonly List<SquiggleLinesVisual> _bands = new();

		public SpellCheckSquiggleVisual(Compositor compositor, TextBoxView owner) : base(compositor)
		{
			Clip = compositor.CreateInsetClip(0, 0, 0, 0);
			// The recordings of line ranges, all placed by one transform.
			_placement = compositor.CreateContainerVisual();
			_generation = new ContentGeneration(_placement);
			_owner = owner;
			Children.InsertAtTop(_placement);
			SetBands();
		}

		// Band 0's strokes: every stroke of a text of up to one band of lines.
		public SpellCheckSquiggleStrokes Strokes => _bands[0].Strokes;

		public Matrix4x4 Placement => _placement.TransformMatrix * Matrix4x4.CreateTranslation(_placement.Offset);

		/// <summary>The squiggle bands, for tests.</summary>
		public int BandCount => _bands.Count;

		public void InvalidateSquiggles()
		{
			SetBands();
			_generation.Advance();
		}

		public void ReleaseRecording()
		{
			foreach (var band in _bands)
			{
				band.Invalidate();
				band.Strokes.Clear();
			}
		}

		// One band per LinesPerBand lines of the text (one at least), each the box of its lines and the squiggles below them.
		private void SetBands()
		{
			var text = _owner.DisplayBlock.ParsedText;
			var lines = Math.Max(1, text.VisualLineCount);
			var count = (lines + LinesPerBand - 1) / LinesPerBand;
			while (_bands.Count > count)
			{
				var last = _bands[^1];
				last.Invalidate();
				last.Strokes.Clear();
				_placement.Children.Remove(last);
				_bands.RemoveAt(_bands.Count - 1);
			}

			while (_bands.Count < count)
			{
				var band = new SquiggleLinesVisual(Compositor, _generation, _owner, _bands.Count * LinesPerBand, LinesPerBand);
				_placement.Children.InsertAtTop(band);
				_bands.Add(band);
			}

			for (var b = 0; b < count; b++)
			{
				var (top, bottom) = count == 1 || text.VisualLineCount == 0
					? (0f, OneBandBottom)
					: Bounds(text, b * LinesPerBand, Math.Min(lines, (b + 1) * LinesPerBand));
				_bands[b].Place(top, bottom);
			}
		}

		// A text of one band: every line it can have, without asking the layout.
		private const float OneBandBottom = 1_000_000;

		// Squiggles sit below the line box, below the descenders, less than a line further down.
		private static (float top, float bottom) Bounds(IParsedText text, int firstLine, int endLine)
		{
			var first = text.GetVisualLine(firstLine).Bounds;
			var last = text.GetVisualLine(endLine - 1).Bounds;
			return ((float)Math.Floor(first.Top), (float)Math.Ceiling(last.Bottom + last.Height));
		}

		// A translation (a scroll) is an offset, which keeps the recordings; the rest goes in the transform matrix.
		// Each setter ignores an unchanged value, so an unmoved layer stays clean.
		public void SetPlacement(in Matrix3x2 toHost)
		{
			var linear = new Matrix4x4(toHost with { M31 = 0, M32 = 0 });
			_placement.TransformMatrix = linear;

			var offset = new Vector3(toHost.M31, toHost.M32, 0);
			_placement.Offset = offset;
		}
	}

	// One recording of the squiggles of a band of lines, in the text's own coordinates, computed from its layout.
	private sealed class SquiggleLinesVisual : ContentGenerationVisual
	{
		// Sideways the band's box is the text's own coordinates, unshifted (a shift would cost the positions precision), and
		// wider than any line.
		private const float Width = 1_000_000;

		private readonly WeakReference<TextBoxView> _owner;
		private readonly int _firstLine;
		private readonly int _lineCount;
		private readonly List<SpellCheckSquiggle> _squiggles = new();
		private IParsedText? _squigglesText;

		public SquiggleLinesVisual(Compositor compositor, ContentGeneration generation, TextBoxView owner, int firstLine, int lineCount) : base(compositor, generation)
		{
			_owner = new WeakReference<TextBoxView>(owner);
			(_firstLine, _lineCount) = (firstLine, lineCount);
		}

		public SpellCheckSquiggleStrokes Strokes { get; } = new();

		// The band's box, which the walk culls against.
		public void Place(float top, float bottom)
		{
			var offset = new Vector3(0, top, 0);
			var size = new Vector2(Width, Math.Max(1, bottom - top));
			if (Offset != offset)
			{
				Offset = offset;
			}
			if (Size != size)
			{
				Size = size;
			}
		}

		public void Invalidate()
		{
			_squigglesText = null;
			_squiggles.Clear();
			InvalidatePaint();
		}

		internal override void Paint(in PaintingSession session)
		{
			if (!_owner.TryGetTarget(out var view))
			{
				return;
			}

			_squigglesRecordedForTesting?.Invoke(view);

			var text = view.DisplayBlock.ParsedText;
			if (!ReferenceEquals(text, _squigglesText))
			{
				_squiggles.Clear();
				text.AddSpellCheckSquiggles(_squiggles, _firstLine, _lineCount);
				_squigglesText = text;
			}

			_squiggleBandRecordedForTesting?.Invoke(view, _firstLine, _squiggles.Count);
			if (_squiggles.Count > 0)
			{
				var red = Colors.Red;
				var color = Color.FromArgb((byte)(red.A * Math.Clamp(session.Opacity, 0f, 1f)), red.R, red.G, red.B);
				session.Session.Save();
				session.Session.Translate(0, -Offset.Y);
				Strokes.Draw(session.Session, color, _squiggles);
				session.Session.Restore();
			}
			else
			{
				Strokes.Clear();
			}
		}

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;
	}
}
