#nullable enable

using System;
using System.Numerics;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

/// <summary>
/// The text of a <see cref="Controls.TextBlock"/> as the element sees it: in the element's own coordinates, padding
/// included, mirrored when the element is, like WinUI's text view (CTextBlock::GetContentRenderingOffset). The engine
/// (<see cref="IParsedText"/>) lays out and draws in the physical coordinates of the content box; every coordinate that
/// crosses between the two goes through this view.
/// </summary>
/// <remarks>
/// A mirrored element of width W with flow-relative padding (L, R) has its content box at [L, W - R] in its own (flow)
/// space, which is physically [R, W - L]. The engine's x_e is physical R + x_e, which is flow W - R - x_e.
/// </remarks>
internal readonly struct TextLayoutView
{
	private readonly TextFlowMirror _content;
	private readonly Thickness _padding;

	public TextLayoutView(IParsedText engine, Thickness padding, double width, bool isMirrored)
	{
		Engine = engine;
		_padding = padding;
		_content = new TextFlowMirror(width - padding.Left - padding.Right, isMirrored);
	}

	/// <summary>The layout itself, for what isn't a coordinate (indices, words, lines, spell-check).</summary>
	public IParsedText Engine { get; }

	public bool IsMirrored => _content.IsMirrored;

	/// <summary>The width of the content box, the padding excluded.</summary>
	public double ContentWidth => _content.ViewportWidth;

	public double ToEngineX(double x) => _content.MapX(x - _padding.Left);

	public Point ToEngine(Point point) => new(ToEngineX(point.X), point.Y - _padding.Top);

	public double ToElementX(double engineX) => _content.MapX(engineX) + _padding.Left;

	public Rect FromEngine(Rect rect)
	{
		var (left, width) = _content.MapSpan(rect.X, rect.Width);
		return new Rect(left + _padding.Left, rect.Y + _padding.Top, width, rect.Height);
	}

	public int GetIndexAt(Point point, bool ignoreEndingNewLine, bool extendedSelection)
		=> Engine.GetIndexAt(ToEngine(point), ignoreEndingNewLine, extendedSelection);

	public Hyperlink? GetHyperlinkAt(Point point) => Engine.GetHyperlinkAt(ToEngine(point));

	public Rect GetRectForIndex(int index) => FromEngine(Engine.GetRectForIndex(index));

	/// <summary>
	/// The x the engine gives the caret at <paramref name="index"/> (the left of its rect), as a point: unlike the left of
	/// <see cref="GetRectForIndex"/>, it stays on the same edge of a character when mirrored.
	/// </summary>
	public double GetIndexX(int index) => ToElementX(Engine.GetRectForIndex(index).Left);

	/// <summary>
	/// The caret at <paramref name="index"/>, <paramref name="thickness"/> wide, where the engine draws it. Mapping a
	/// rect whose width is set afterwards would put a mirrored caret one thickness off its ink.
	/// </summary>
	public Rect GetCaretRect(int index, double thickness) => FromEngine(Engine.GetCaretRect(index, thickness));

	/// <summary>The caret rect of <see cref="GetGeometryPosition"/>, <paramref name="thickness"/> wide, as <see cref="GetCaretRect"/>.</summary>
	public Rect GetPositionCaretRect(int index, double thickness)
		=> FromEngine(Engine.GetGeometryPosition(index).CaretRect with { Width = thickness });

	/// <summary>
	/// The bounds of the characters in [<paramref name="start"/>, <paramref name="end"/>), where their selection is drawn, or
	/// the caret at <paramref name="start"/> when the range is empty. In bidirectional text a range's ends can be far from its
	/// ink, so the characters are unioned, in the engine's coordinates and mapped once: the mapping keeps unions.
	/// </summary>
	public Rect GetRangeBounds(int start, int end)
	{
		var (left, right, top, bottom) = (double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, double.NegativeInfinity);
		for (var index = start; index < end; index++)
		{
			var current = Engine.GetGeometryPosition(index).CharacterRect;
			(left, right) = (Math.Min(left, current.Left), Math.Max(right, current.Right));
			(top, bottom) = (Math.Min(top, current.Top), Math.Max(bottom, current.Bottom));
		}

		return double.IsPositiveInfinity(left)
			? GetGeometryPosition(start).CaretRect
			: FromEngine(new Rect(left, top, right - left, bottom - top));
	}

	public TextGeometryPositionInfo GetGeometryPosition(int index)
	{
		var position = Engine.GetGeometryPosition(index);
		return position with { CharacterRect = FromEngine(position.CharacterRect), CaretRect = FromEngine(position.CaretRect) };
	}

	/// <summary>The first line's baseline, from the element's top.</summary>
	public double FirstLineBaseline => Engine.FirstLineBaseline + _padding.Top;

	public double GetBaselineForIndex(int index) => Engine.GetBaselineForIndex(index) + _padding.Top;

	public int VisualLineCount => Engine.VisualLineCount;

	public TextVisualLineInfo GetVisualLine(int lineIndex)
	{
		var line = Engine.GetVisualLine(lineIndex);
		return line with { Bounds = FromEngine(line.Bounds), Baseline = line.Baseline + _padding.Top };
	}

	public (int start, int length) GetWordAt(int index, bool right) => Engine.GetWordAt(index, right);

	public (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index) => Engine.GetLineAt(index);

	public bool IsBaseDirectionRightToLeft => Engine.IsBaseDirectionRightToLeft;

	/// <inheritdoc cref="ParsedTextExtensions.ClampYToLines"/>
	public double ClampYToLines(double y) => Engine.ClampYToLines(y - _padding.Top) + _padding.Top;

	/// <summary>Where the engine's coordinates land in the element's: the content origin, and the counter-mirror when mirrored.</summary>
	public Matrix3x2 ContentTransform
		=> _content.IsMirrored
			? new Matrix3x2(-1, 0, 0, 1, (float)(_padding.Left + _content.ViewportWidth), (float)_padding.Top)
			: Matrix3x2.CreateTranslation((float)_padding.Left, (float)_padding.Top);

	/// <summary>
	/// Saves the session and makes it draw in the engine's coordinates, with the element's origin moved to
	/// <paramref name="origin"/> (a band visual's offset). The caller restores the session.
	/// </summary>
	public void PushContentTransform(IDrawingSession session, Vector2 origin = default)
	{
		session.Save();
		if (_content.IsMirrored)
		{
			// Cancels the element's flip, as WinUI's text drawing context does, so the engine's physical glyphs read right.
			session.Translate((float)(_padding.Left + _content.ViewportWidth) - origin.X, (float)_padding.Top - origin.Y);
			session.Scale(-1, 1);
		}
		else
		{
			session.Translate((float)_padding.Left - origin.X, (float)_padding.Top - origin.Y);
		}
	}
}
