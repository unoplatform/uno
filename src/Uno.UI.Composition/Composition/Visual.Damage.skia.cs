#nullable enable

using System;
using System.Numerics;
using Windows.Foundation;
using Uno.Extensions;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Composition;

public partial class Visual
{
	private Rect _lastRenderBounds;
	private Matrix4x4 _lastRenderMatrix;
	private bool _hasLastRenderBounds;
	// A walk that doesn't track damage (a visual surface, a RenderTargetBitmap) can re-record changed content first,
	// so the change is remembered until a frame reports it.
	private bool _contentChangedSinceDamage;
	private bool _subtreeChangedSinceDamage;

	// Set during the render walk when this visual's subtree changed this frame; used only to re-damage a
	// drop-shadow's silhouette (which depends on descendants) when a descendant moved/changed.
	internal bool _subtreeChangedThisFrame;

	// Bounds of the clip this visual's content was last painted under (see ContributeDamageOnPaint).
	private Rect _lastClipBounds;

	internal virtual float DamageRegionSamplingMargin => 0;

	/// <summary>
	/// A visual removed from the tree won't be visited next frame, so nothing would damage the area it occupied.
	/// Damage this visual's (and every descendant's) last-rendered bounds into <paramref name="target"/> so the
	/// partial-repaint path clears their old pixels.
	/// </summary>
	internal void ContributeRemovalDamage(Uno.UI.Composition.ICompositionTarget target)
	{
		if (_hasLastRenderBounds)
		{
			target.AddDamage(_lastRenderBounds);
			_hasLastRenderBounds = false;
		}

		// A subtree replayed from its cached picture under a moved ancestor (a scrolled page) is not walked, so its
		// descendants' last-rendered bounds are where they were before the move. These rects follow every replay.
		if (_hasChildrenContentDamageRect)
		{
			target.AddDamage(_childrenContentDamageRect);
			_hasChildrenContentDamageRect = false;
		}

		if (_hasShadowFallbackDamageRect)
		{
			target.AddDamage(_shadowFallbackDamageRect);
			_hasShadowFallbackDamageRect = false;
		}

		foreach (var child in GetChildrenInRenderOrder())
		{
			child.ContributeRemovalDamage(target);
		}
	}


	private void ContributeNoLongerRenderedDamage(DamageRegion? damage)
	{
		if (damage is not null && _hasLastRenderBounds)
		{
			damage.UnionRect(_lastRenderBounds);
			_hasLastRenderBounds = false;
		}
	}

	internal void ContributeDamageOnPaint(bool contentChanged, DamageRegion? damage, bool clipChanged, Rect clipRect)
	{
		if (damage is null)
		{
			return;
		}

		_contentChangedSinceDamage = false;

		var matrix = TotalMatrix;
		var moved = !_hasLastRenderBounds || matrix != _lastRenderMatrix;

		var shadowSilhouetteChanged = ShadowState is not null && _subtreeChangedThisFrame;

		// The clip in effect for this visual's own content, in root coordinates, threaded down the walk by the
		// caller. It used to be recomputed here by walking every ancestor, which is O(depth) per visual per frame
		// — on a deep tree during a scroll that was tens of thousands of transforms a frame for a value the
		// parent already knew.

		// The accumulated clip can grow or shrink while this visual's own content and transform stay identical
		// (an ancestor re-clipping to a new size), revealing or hiding part of it, and nothing else would report
		// that as damage. Two independent signals, because neither covers the other: clipChanged is raised where a
		// Clip/LayoutClip is mutated, so it catches a shape change inside unchanged bounds, while the bounds
		// fingerprint catches clips this visual never sees mutate, such as the frame's root clip.
		clipChanged |= !RectEquals(clipRect, _lastClipBounds);
		_lastClipBounds = clipRect;

		if (!contentChanged && !moved && !clipChanged && !shadowSilhouetteChanged)
		{
			return;
		}

		if (TryGetPaintDamageRegion(clipRect, out var bounds))
		{
			damage.UnionRect(bounds);

			if (_hasLastRenderBounds && (matrix != _lastRenderMatrix || !RectEquals(bounds, _lastRenderBounds)))
			{
				damage.UnionRect(_lastRenderBounds);
			}

			_lastRenderBounds = bounds;
			_lastRenderMatrix = matrix;
			_hasLastRenderBounds = true;
		}
		else if (_hasLastRenderBounds)
		{
			damage.UnionRect(_lastRenderBounds);
			_hasLastRenderBounds = false;
		}
	}

	/// <summary>
	/// Narrows the clip bounds inherited from the parent by this visual's own rect-shaped clip, in root
	/// coordinates. Threading this down the render walk keeps it O(1) per visual; recomputing it bottom-up
	/// costs O(depth) per visual per frame for a value the parent already holds.
	/// </summary>
	private Rect NarrowClipBounds(Rect inherited)
	{
		if (GetLocalCullClipBounds() is not { } localClip)
		{
			return inherited;
		}

		// A clip whose projection is unbounded cannot narrow anything; skipping it only widens the result.
		if (!localClip.TryTransformBounds(TotalMatrix, out var clipInRoot))
		{
			return inherited;
		}

		var narrowed = Intersect(inherited, clipInRoot);
		return IsRectEmpty(narrowed) ? default : narrowed;
	}

	private bool TryGetPaintDamageRegion(Rect clipRect, out Rect bounds)
	{
		// Checked before measuring, which walks a shadowed visual's whole subtree.
		if (IsRectEmpty(clipRect))
		{
			bounds = default;
			return false;
		}

		return TryMapToDamageRegion(TryGetLocalContentBounds(out var local) ? (Rect?)local : null, clipRect, out bounds);
	}

	/// <param name="localContent">What is painted, in local coordinates, or null when it can't be bounded.</param>
	private bool TryMapToDamageRegion(Rect? localContent, Rect clipRect, out Rect bounds)
	{
		bounds = default;

		if (IsRectEmpty(clipRect))
		{
			return false;
		}

		// Rect-only, deliberately: DamageRegion accumulates rects (a geometry contribution is reduced to its
		// bounds anyway), so a geometry-shaped region here would pay polygon booleans — pathological on the
		// managed geometry engine when every visual moves (scrolling) — for no tighter final damage.

		// The clip is outset too: intersecting against a tight clip would otherwise claw the outset back off
		// whichever edge the content reaches, and the unbounded fallback below returns this rect as-is.
		clipRect = OutsetForAntialiasing(clipRect);

		if (localContent is { } local)
		{
			if (IsRectEmpty(local))
			{
				return false;
			}

			var samplingMargin = DamageRegionSamplingMargin;
			if (samplingMargin > 0)
			{
				local = Inflate(local, samplingMargin, samplingMargin);
			}

			if (!local.TryTransformBounds(TotalMatrix, out var localInRoot))
			{
				bounds = clipRect;
				return true;
			}

			var clipped = Intersect(OutsetForAntialiasing(localInRoot), clipRect);
			if (IsRectEmpty(clipped))
			{
				return false;
			}

			bounds = clipped;
			return true;
		}

		bounds = clipRect;
		return true;
	}

	/// <summary>
	/// Widens a damage contribution to cover the antialiased fringe. Rendering writes device pixels whose
	/// centers lie outside the geometry, while the non-AA damage clip only replays pixels whose centers lie
	/// inside; without the slack that fringe is written once and never replayed, and accumulates as a stale
	/// edge. Two root pixels plus an outward snap is at least the one device pixel the fringe can reach at any
	/// rasterization scale a display reports, so the present path can clip to the region as it stands.
	/// </summary>
	private static Rect OutsetForAntialiasing(Rect rect)
	{
		rect = Inflate(rect, 2, 2);
		return new Rect(
			Math.Floor(rect.X),
			Math.Floor(rect.Y),
			Math.Ceiling(rect.Right) - Math.Floor(rect.X),
			Math.Ceiling(rect.Bottom) - Math.Floor(rect.Y));
	}

	internal virtual bool TryGetLocalContentBounds(out Rect localBounds)
	{
		localBounds = default;

		// What this visual paints itself, in local coordinates; when it can't be bounded we fall back to the clip.
		if (!TryGetPaintedBounds(out var ownContent))
		{
			return false;
		}

		if (ShadowState is not null)
		{
			return TryGetShadowSilhouetteBounds(ownContent, out localBounds);
		}

		localBounds = ownContent;
		return true;
	}

	private protected bool TryGetShadowSilhouetteBounds(Rect ownLocalBounds, out Rect localBounds)
	{
		localBounds = default;

		// The silhouette is mapped back through a 2D inverse below, which a projective caster has none of.
		if (!TotalMatrix.IsPlanarAffine())
		{
			return false;
		}

		var casterMatrix = TotalMatrix.ToMatrix3x2();
		var silhouetteInRoot = ownLocalBounds.Transform(casterMatrix);
		if (!TryAccumulateDescendantContentBoundsInRoot(ref silhouetteInRoot))
		{
			return false;
		}

		if (IsRectEmpty(silhouetteInRoot))
		{
			localBounds = default;
			return true;
		}

		Rect silhouetteLocal;
		if (Matrix3x2.Invert(casterMatrix, out var inverse))
		{
			silhouetteLocal = silhouetteInRoot.Transform(inverse);
		}
		else
		{
			silhouetteLocal = ownLocalBounds;
		}

		localBounds = ExpandForShadow(silhouetteLocal);
		return true;
	}

	/// <summary>
	/// The bounds of everything this visual and its subtree paint, in root coordinates. False when some
	/// part of it can't be bounded analytically, in which case the caller has to fall back to its clip.
	/// </summary>
	internal bool TryGetSubtreeContentBoundsInRoot(out Rect boundsInRoot)
	{
		boundsInRoot = default;

		if (!TryGetLocalContentBounds(out var own))
		{
			return false;
		}

		if (!IsRectEmpty(own))
		{
			if (!own.TryTransformBounds(TotalMatrix, out boundsInRoot))
			{
				return false;
			}
		}

		// A shadow's silhouette already covers the descendants, see TryGetShadowSilhouetteBounds.
		return ShadowState is not null || TryAccumulateDescendantContentBoundsInRoot(ref boundsInRoot);
	}

	private bool TryAccumulateDescendantContentBoundsInRoot(ref Rect acc)
	{
		foreach (var child in GetChildrenInRenderOrder())
		{
			if (child.Opacity == 0f || !child.IsVisible)
			{
				continue;
			}

			if (!child.TryGetLocalContentBounds(out var childLocal))
			{
				return false;
			}

			if (!IsRectEmpty(childLocal))
			{
				if (!childLocal.TryTransformBounds(child.TotalMatrix, out var rect))
				{
					return false;
				}

				acc = IsRectEmpty(acc) ? rect : Union(acc, rect);
			}

			if (child.ShadowState is null && !child.TryAccumulateDescendantContentBoundsInRoot(ref acc))
			{
				return false;
			}
		}

		return true;
	}

	private Rect ExpandForShadow(Rect content)
	{
		if (ShadowState is not { } shadow)
		{
			return content;
		}

		var shadowRect = OffsetRect(content, shadow.Dx, shadow.Dy);
		shadowRect = Inflate(shadowRect, shadow.SigmaX * 3, shadow.SigmaY * 3);
		return Union(content, shadowRect);
	}

	// --- Rect helpers (Windows.Foundation.Rect, kept in LTRB-safe form) ---

	private protected static bool IsRectEmpty(Rect r) => r.Width <= 0 || r.Height <= 0;

	private static bool RectEquals(Rect a, Rect b)
		=> a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height;

	private static Rect Inflate(Rect r, double dx, double dy)
		=> new(r.X - dx, r.Y - dy, Math.Max(0, r.Width + 2 * dx), Math.Max(0, r.Height + 2 * dy));

	private static Rect OffsetRect(Rect r, double dx, double dy)
		=> new(r.X + dx, r.Y + dy, r.Width, r.Height);

	private static Rect Union(Rect a, Rect b)
	{
		if (IsRectEmpty(a))
		{
			return b;
		}

		if (IsRectEmpty(b))
		{
			return a;
		}

		var left = Math.Min(a.Left, b.Left);
		var top = Math.Min(a.Top, b.Top);
		var right = Math.Max(a.Right, b.Right);
		var bottom = Math.Max(a.Bottom, b.Bottom);
		return new Rect(left, top, right - left, bottom - top);
	}

	private protected static Rect Intersect(Rect a, Rect b)
	{
		var left = Math.Max(a.Left, b.Left);
		var top = Math.Max(a.Top, b.Top);
		var right = Math.Min(a.Right, b.Right);
		var bottom = Math.Min(a.Bottom, b.Bottom);
		return right <= left || bottom <= top ? default : new Rect(left, top, right - left, bottom - top);
	}
}
