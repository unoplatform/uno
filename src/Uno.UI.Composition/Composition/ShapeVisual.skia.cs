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
	/// <summary>
	/// Whether the shapes are cut off at the size of this visual, as on WinUI. XAML shapes, which WinUI doesn't build
	/// from a ShapeVisual, draw past it.
	/// </summary>
	internal bool ClipsShapes { get; init; } = true;

	/// <inheritdoc />
	internal override void Paint(in PaintingSession session)
	{
		if (EffectiveSize.X == 0 || EffectiveSize.Y == 0)
		{
			return;
		}

		if (_shapes is { Count: not 0 } shapes)
		{
			// Scoped to the shapes: repainting every frame paints straight into the session the children draw in next.
			var viewBox = ViewBox;
			var isScoped = ClipsShapes || viewBox is not null;
			if (isScoped)
			{
				session.Session.Save();
			}

			if (ClipsShapes)
			{
				session.Session.ClipRect(new Rect(0, 0, EffectiveSize.X, EffectiveSize.Y));
			}

			if (viewBox is not null)
			{
				session.Session.Concat(new Matrix4x4(viewBox.GetTransform(EffectiveSize)));
			}

			for (var i = 0; i < shapes.Count; i++)
			{
				shapes[i].Render(in session);
			}

			if (isScoped)
			{
				session.Session.Restore();
			}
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
		if (ViewBox is { } viewBox && !painted.TryTransformBounds(new Matrix4x4(viewBox.GetTransform(EffectiveSize)), out painted))
		{
			return false;
		}

		if (ClipsShapes)
		{
			painted = Intersect(painted, new Rect(0, 0, EffectiveSize.X, EffectiveSize.Y));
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

		if (painted is not null && ViewBox is { } viewBox)
		{
			var untransformed = painted;
			painted = painted.Transform(viewBox.GetTransform(EffectiveSize));
			untransformed.Dispose();
		}

		if (painted is not null && ClipsShapes)
		{
			var unclipped = painted;
			painted = ClipToSize(painted);
			unclipped.Dispose();
		}

		geometry = painted;
		return true;
	}

	private protected override bool TryAddShadowPaths(global::System.Collections.Generic.List<(IGeometry path, float alpha)> output)
	{
		if (_shapes is not { Count: > 0 } shapes || EffectiveSize.X == 0 || EffectiveSize.Y == 0)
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

			if (ViewBox is { } viewBox)
			{
				var previous = geometry;
				geometry = geometry.Transform(viewBox.GetTransform(EffectiveSize));
				previous.Dispose();
			}

			if (ClipsShapes)
			{
				var previous = geometry;
				geometry = ClipToSize(geometry);
				previous.Dispose();
			}
			output.Add((geometry, alpha));
		}

		return true;
	}

	private IGeometry ClipToSize(IGeometry geometry)
	{
		using var area = GeometryFactory.Current.CreateRectangleGeometry(new Rect(0, 0, EffectiveSize.X, EffectiveSize.Y));
		return geometry.Combine(area, GeometryCombineMode.Intersect);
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
