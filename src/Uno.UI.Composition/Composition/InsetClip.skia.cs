#nullable enable

using System.Numerics;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

partial class InsetClip
{
	private (Rect bounds, Matrix3x2 transform, IGeometry path)? _clipPath;

	private protected override Rect? GetBoundsCore(Visual visual)
	{
		return new Rect(
			x: LeftInset,
			y: TopInset,
			width: visual.Size.X - LeftInset - RightInset,
			height: visual.Size.Y - TopInset - BottomInset);
	}

	internal override IGeometry? GetClipPath(Visual visual)
	{
		if (GetBoundsCore(visual) is not { } bounds)
		{
			return null;
		}

		var transform = GetTransform(visual);
		if (_clipPath is null || _clipPath.Value.bounds != bounds || _clipPath.Value.transform != transform)
		{
			_clipPath?.path.Release();
			var path = GeometryFactory.Current.CreateRectangleGeometry(bounds);
			if (!transform.IsIdentity)
			{
				var untransformed = path;
				path = untransformed.Transform(transform);
				untransformed.Release();
			}

			_clipPath = (bounds, transform, path);
		}

		// The cache keeps its own reference, so hand the caller one of theirs — GetClipPath returns an owned
		// reference, and without this the first caller to release it would free the cached instance.
		_clipPath.Value.path.AddRef();
		return _clipPath.Value.path;
	}

	private protected override Rect? GetClipRect(Visual visual)
		=> KeepsRectangles(GetTransform(visual)) ? GetBounds(visual) : null;
}
