#nullable enable

using System.Numerics;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

partial class CompositionGeometricClip
{
	private protected override Rect? GetBoundsCore(Visual visual)
		=> Geometry?.BuildGeometry() is IGeometry geometry ? geometry.Bounds : (Rect?)null;

	// WinUI ignores the anchor point of a geometric clip.
	private protected override Matrix3x2 GetTransform(Visual visual)
		=> Transform2D.Create(default, Scale, RotationAngle, CenterPoint, Offset, TransformMatrix);

	internal override IGeometry? GetClipPath(Visual visual)
	{
		if (Geometry?.BuildGeometry() is IGeometry path)
		{
			// BuildGeometry hands out the geometry object's own cached instance, so take a reference on it rather
			// than passing the borrow along — Transform already returns one.
			var transform = GetTransform(visual);
			if (transform.IsIdentity)
			{
				path.AddRef();
				return path;
			}

			return path.Transform(transform);
		}

		return null;
	}
}
