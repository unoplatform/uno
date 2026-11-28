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
		private readonly ContainerVisual _placement;
		private readonly SquiggleLinesVisual _lines;

		public SpellCheckSquiggleVisual(Compositor compositor, TextBoxView owner) : base(compositor)
		{
			Clip = compositor.CreateInsetClip(0, 0, 0, 0);
			// The recordings of line ranges, all placed by one transform. One covers every line.
			_placement = compositor.CreateContainerVisual();
			_lines = new SquiggleLinesVisual(compositor, owner, this, firstLine: 0, lineCount: int.MaxValue);
			_placement.Children.InsertAtTop(_lines);
			Children.InsertAtTop(_placement);
		}

		public SpellCheckSquiggleStrokes Strokes { get; } = new();

		public Matrix4x4 Placement => _placement.TransformMatrix * Matrix4x4.CreateTranslation(_placement.Offset);

		public void InvalidateSquiggles() => _lines.Invalidate();

		public void ReleaseRecording()
		{
			_lines.Invalidate();
			Strokes.Clear();
		}

		// A translation (a scroll) is an offset, which keeps the recordings; the rest goes in the transform matrix.
		public void SetPlacement(in Matrix3x2 toHost)
		{
			var linear = new Matrix4x4(toHost with { M31 = 0, M32 = 0 });
			if (_placement.TransformMatrix != linear)
			{
				_placement.TransformMatrix = linear;
			}

			var offset = new Vector3(toHost.M31, toHost.M32, 0);
			if (_placement.Offset != offset)
			{
				_placement.Offset = offset;
			}
		}
	}

	// One recording of the squiggles of a range of lines, in the text's own coordinates, computed from its layout.
	private sealed class SquiggleLinesVisual : Visual
	{
		private readonly WeakReference<TextBoxView> _owner;
		private readonly SpellCheckSquiggleVisual _layer;
		private readonly int _firstLine;
		private readonly int _lineCount;
		private readonly List<SpellCheckSquiggle> _squiggles = new();
		private IParsedText? _squigglesText;

		public SquiggleLinesVisual(Compositor compositor, TextBoxView owner, SpellCheckSquiggleVisual layer, int firstLine, int lineCount) : base(compositor)
		{
			_owner = new WeakReference<TextBoxView>(owner);
			_layer = layer;
			(_firstLine, _lineCount) = (firstLine, lineCount);
		}

		public void Invalidate()
		{
			_squigglesText = null;
			_squiggles.Clear();
			Compositor.InvalidateRender(this);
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

			if (_squiggles.Count > 0)
			{
				var red = Colors.Red;
				var color = Color.FromArgb((byte)(red.A * Math.Clamp(session.Opacity, 0f, 1f)), red.R, red.G, red.B);
				_layer.Strokes.Draw(session.Session, color, _squiggles);
			}
			else
			{
				_layer.Strokes.Clear();
			}
		}

		internal override bool CanPaint() => true;
	}
}
