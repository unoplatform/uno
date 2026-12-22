#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Uno.Extensions;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

partial class CompositionClip
{
	/// <summary>
	/// Returns the bounds of the clip. The clip itself could be non-rectangular, e.g, rounded rectangle or path.
	/// Note that this already handles the transform of the clip.
	/// </summary>
	internal Rect? GetBounds(Visual visual)
	{
		if (GetBoundsCore(visual) is { } bounds)
		{
			return GetTransform(visual).Transform(bounds);
		}

		return null;
	}

	/// <summary>
	/// The transform of the clip within the visual, from all of its transform properties.
	/// </summary>
	private protected virtual Matrix3x2 GetTransform(Visual visual)
		=> Transform2D.Create(AnchorPoint * visual.EffectiveSize, Scale, RotationAngle, CenterPoint, Offset, TransformMatrix);

	private protected static bool KeepsRectangles(in Matrix3x2 transform) => transform is { M12: 0, M21: 0 };

	/// <summary>
	/// Returns the bounds of the clip. The clip itself could be non-rectangular, e.g, rounded rectangle or path.
	/// Note that implementors should not handle the transform. The result is already transformed by <see cref="GetBounds"/>.
	/// </summary>
	private protected virtual Rect? GetBoundsCore(Visual visual)
		=> null;

	internal virtual IGeometry? GetClipPath(Visual visual) => null;
	/// <summary>
	/// Optionally overridable if the clip path can be provided as a rounded rect.
	/// </summary>
	private protected virtual RoundRectangle? GetClipRoundedRect(Visual visual) => null;
	/// <summary>
	/// Optionally overridable if the clip path can be provided as a rect.
	/// </summary>
	private protected virtual Rect? GetClipRect(Visual visual) => null;

	internal void ApplyClip(Visual visual, IDrawingSession session)
	{
		if (GetClipRect(visual) is { } clipRect)
		{
			session.ClipRect(clipRect);
		}
		else if (GetClipRoundedRect(visual) is { } roundedRect)
		{
			session.ClipRoundRect(roundedRect);
		}
		else if (GetClipPath(visual) is { } clipPath)
		{
			session.ClipPath(clipPath);
			clipPath.Release();
		}
		else
		{
			// A clip that yields no shape at all (a geometric clip with no geometry) clips everything out, which is
			// what master did: its render path went through GetPrePaintingClipping, which returned an EMPTY path
			// for this state and clipped the visual and its subtree away. GetPrePaintingClipping still reads it
			// that way here, so painting unclipped would contradict this visual's own shadow and automation bounds.
			session.ClipRect(default);
		}
	}
}
