#nullable enable

using Uno.UI.Composition.Drawing;
using System;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Uno.UI.Composition;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

public partial class ShapeVisual
{
	private bool _paintsAtZeroSize;

	/// <summary>
	/// Whether the shapes are painted even when <see cref="Visual.Size"/> is 0: set when the size only follows from the
	/// geometry, so that a 0 says where the geometry is and not that there is nothing to show.
	/// </summary>
	internal bool PaintsAtZeroSize
	{
		get => _paintsAtZeroSize;
		set => SetProperty(ref _paintsAtZeroSize, value);
	}

	private bool IsHiddenByZeroSize => (Size.X == 0 || Size.Y == 0) && !_paintsAtZeroSize;

	/// <inheritdoc />
	internal override void Paint(in PaintingSession session)
	{
		if (IsHiddenByZeroSize)
		{
			return;
		}

		// TODO: ShapeVisuals should be clipping to the size rect. However, this breaks shapes for us because
		// we implement them with ShapeVisuals and they don't clip anything. The problem is that
		// the WinUI implementation doesn't use ShapeVisuals for shapes, but a combination of ContainerVisuals and
		// SpriteVisuals. When_StrokeThickness_Is_GreaterThan_Or_Equals_Width and
		// When_Border_CornerRadius_HitTesting fail when you uncomment the following line.
		// session.Session.ClipRect(new Rect(0, 0, Size.X, Size.Y));

		// TODO: ViewBox.Stretch, ViewBox.HorizontalAlignmentRatio and ViewBox.VerticalAlignmentRatio
		// Scoped to the shapes: repainting every frame paints straight into the session the children draw in next.
		var viewBox = ViewBox;
		if (viewBox is not null)
		{
			session.Session.Save();
			session.Session.Scale(
				viewBox.Size.X > 0 ? Size.X / viewBox.Size.X : 1,
				viewBox.Size.Y > 0 ? Size.Y / viewBox.Size.Y : 1);
			session.Session.Translate(-viewBox.Offset.X, -viewBox.Offset.Y); // translate before scaling
		}

		if (_shapes is { Count: not 0 } shapes)
		{
			for (var i = 0; i < shapes.Count; i++)
			{
				shapes[i].Render(in session);
			}
		}

		if (viewBox is not null)
		{
			session.Session.Restore();
		}

		base.Paint(in session);
	}

	// Queried once per shape element per frame, so these walk the collection by index: the LINQ chains
	// they replace allocated an OfType iterator, a Select iterator and a closure on every frame.
	internal override bool RequiresRepaintOnEveryFrame
	{
		get
		{
			if (_shapes is not { Count: not 0 } shapes)
			{
				return false;
			}

			for (var i = 0; i < shapes.Count; i++)
			{
				if (shapes[i] is CompositionSpriteShape { FillBrush: { } fill } && fill.RequiresRepaintOnEveryFrame)
				{
					return true;
				}
			}

			return false;
		}
	}

	internal override float DamageRegionSamplingMargin
	{
		get
		{
			if (_shapes is not { Count: not 0 } shapes)
			{
				return 0;
			}

			// `seen` keeps the DefaultIfEmpty(0f) semantics: 0 only when there is no sprite shape at all,
			// rather than clamping a set of margins up to 0.
			var max = 0f;
			var seen = false;
			for (var i = 0; i < shapes.Count; i++)
			{
				if (shapes[i] is not CompositionSpriteShape sprite)
				{
					continue;
				}

				var margin = sprite.FillBrush?.DamageRegionSamplingMargin ?? 0;
				if (!seen || margin > max)
				{
					max = margin;
					seen = true;
				}
			}

			return seen ? max : 0;
		}
	}

	internal override bool CanPaint()
	{
		if (base.CanPaint())
		{
			return true;
		}

		if (_shapes is { Count: not 0 } shapes)
		{
			for (var i = 0; i < shapes.Count; i++)
			{
				if (shapes[i].CanPaint())
				{
					return true;
				}
			}
		}

		return false;
	}

	internal override bool TryGetLocalContentBounds(out Rect localBounds)
	{
		localBounds = default;

		if (_shapes is not { Count: > 0 })
		{
			return ShadowState is null;
		}

		return base.TryGetLocalContentBounds(out localBounds);
	}

	// The union of each shape's bounds: unioning the geometries themselves costs more with every shape, which a
	// visual of thousands of shapes repaints every frame can't afford just for its damage bounds.
	private protected override bool TryBuildPaintedBounds(out Rect bounds)
	{
		bounds = default;
		if (_shapes is not { Count: > 0 } shapes)
		{
			return true;
		}

		float left = float.PositiveInfinity, top = float.PositiveInfinity, right = float.NegativeInfinity, bottom = float.NegativeInfinity;
		foreach (var shape in shapes)
		{
			if (!shape.CanPaint())
			{
				continue;
			}

			// Only sprite shapes describe what they paint; anything else leaves the visual unbounded.
			if (shape is not CompositionSpriteShape sprite)
			{
				return false;
			}

			using var shapeGeometry = sprite.BuildRenderGeometry();
			if (shapeGeometry is null || shapeGeometry.IsEmpty)
			{
				continue;
			}

			var shapeBounds = shapeGeometry.Bounds;
			if (sprite.GetRenderTransform() is { IsIdentity: false } shapeTransform
				&& !shapeBounds.TryTransformBounds(new Matrix4x4(shapeTransform), out shapeBounds))
			{
				return false;
			}

			left = MathF.Min(left, (float)shapeBounds.Left);
			top = MathF.Min(top, (float)shapeBounds.Top);
			right = MathF.Max(right, (float)shapeBounds.Right);
			bottom = MathF.Max(bottom, (float)shapeBounds.Bottom);
		}

		if (left > right || top > bottom)
		{
			return true;
		}

		var painted = new Rect(left, top, right - left, bottom - top);
		// Paint applies the ViewBox as a translate-then-scale before the shapes.
		if (ViewBox is { } viewBox && viewBox.Size.X > 0 && viewBox.Size.Y > 0)
		{
			var m = Matrix3x2.CreateTranslation(-viewBox.Offset.X, -viewBox.Offset.Y)
				* Matrix3x2.CreateScale(Size.X / viewBox.Size.X, Size.Y / viewBox.Size.Y);
			if (!painted.TryTransformBounds(new Matrix4x4(m), out painted))
			{
				return false;
			}
		}

		bounds = painted;
		return true;
	}

	private protected override bool TryBuildPaintedGeometry(out IGeometry? geometry)
	{
		geometry = null;

		if (_shapes is not { Count: > 0 } shapes)
		{
			return true;
		}

		IGeometry? painted = null;
		foreach (var shape in shapes)
		{
			if (!shape.CanPaint())
			{
				continue;
			}

			// Only sprite shapes describe what they paint; anything else leaves the visual unbounded.
			if (shape is not CompositionSpriteShape sprite)
			{
				painted?.Dispose();
				return false;
			}

			if (sprite.BuildRenderGeometry() is not { } shapeGeometry)
			{
				continue;
			}

			if (sprite.GetRenderTransform() is { IsIdentity: false } shapeTransform)
			{
				var untransformed = shapeGeometry;
				shapeGeometry = shapeGeometry.Transform(shapeTransform);
				untransformed.Dispose();
			}

			if (painted is null)
			{
				painted = shapeGeometry;
			}
			else
			{
				var union = painted.Combine(shapeGeometry, GeometryCombineMode.Union);
				painted.Dispose();
				shapeGeometry.Dispose();
				painted = union;
			}
		}

		// Paint applies the ViewBox as a translate-then-scale before the shapes.
		if (painted is not null && ViewBox is { } viewBox && viewBox.Size.X > 0 && viewBox.Size.Y > 0)
		{
			var m = Matrix3x2.CreateTranslation(-viewBox.Offset.X, -viewBox.Offset.Y)
				* Matrix3x2.CreateScale(Size.X / viewBox.Size.X, Size.Y / viewBox.Size.Y);
			var untransformed = painted;
			painted = painted.Transform(m);
			untransformed.Dispose();
		}

		geometry = painted;
		return true;
	}

	private protected override bool TryAddShadowPaths(global::System.Collections.Generic.List<(IGeometry path, float alpha)> output)
	{
		if (_shapes is not { Count: > 0 } shapes || IsHiddenByZeroSize)
		{
			return true;
		}

		foreach (var shape in shapes)
		{
			if (shape is not CompositionSpriteShape sprite)
			{
				return false;
			}
			if (!TryGetShadowBrushAlpha(sprite.FillBrush, out var fillAlpha) || !TryGetShadowBrushAlpha(sprite.StrokeBrush, out var strokeAlpha))
			{
				return false;
			}
			var hasFill = sprite.FillBrush is not null;
			var hasStroke = sprite.StrokeBrush is not null && sprite.StrokeThickness > 0;
			if (!hasFill && !hasStroke)
			{
				continue;
			}
			// BuildRenderGeometry unions the filled area and the stroke band, so the shape is describable as
			// one constant-α path only when every painted part carries the same alpha.
			if (hasFill && hasStroke && fillAlpha != strokeAlpha)
			{
				return false;
			}
			var alpha = hasFill ? fillAlpha : strokeAlpha;
			if (alpha <= 0)
			{
				continue;
			}
			if (sprite.BuildRenderGeometry() is not { } geometry)
			{
				continue;
			}
			// The shape's own transform, which CompositionShape.Render applies before painting it. Without it the
			// silhouette is the untransformed geometry, so a shape carrying an Offset or a rotation -- typical of
			// LottieGen output -- casts its shadow in the wrong place.
			if (sprite.GetRenderTransform() is { IsIdentity: false } shapeTransform)
			{
				var untransformed = geometry;
				geometry = geometry.Transform(shapeTransform);
				untransformed.Dispose();
			}

			if (ViewBox is { } viewBox && viewBox.Size.X > 0 && viewBox.Size.Y > 0)
			{
				var m = Matrix3x2.CreateTranslation(-viewBox.Offset.X, -viewBox.Offset.Y)
					* Matrix3x2.CreateScale(Size.X / viewBox.Size.X, Size.Y / viewBox.Size.Y);
				var previous = geometry;
				geometry = geometry.Transform(m);
				previous.Dispose();
			}
			output.Add((geometry, alpha));
		}

		return true;
	}

	/// <remarks>This does NOT take the clipping into account.</remarks>
	internal override bool HitTest(Point point)
	{
		if (_shapes is null)
		{
			return false;
		}

		foreach (var shape in _shapes)
		{
			if (shape.HitTest(point))
			{
				return true;
			}
		}

		// Do not check the child visuals. On WinUI, if you add a child visual (e.g. using ContainerVisual.Children.InsertAtTop),
		// the child doesn't factor at all in hit-testing. The children of the UIElement that owns this visual will be checked
		// separately in VisualTreeHelper.HitTest

		return false;
	}
}
