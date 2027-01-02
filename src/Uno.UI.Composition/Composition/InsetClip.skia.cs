#nullable enable

using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Microsoft.UI.Composition;

partial class InsetClip
{
	private (Rect bounds, IGeometry path)? _clipPath;

	private protected override Rect? GetBoundsCore(Visual visual)
	{
		var size = visual.EffectiveSize;
		return new Rect(
			x: LeftInset,
			y: TopInset,
			width: size.X - LeftInset - RightInset,
			height: size.Y - TopInset - BottomInset);
	}

	internal override IGeometry? GetClipPath(Visual visual)
	{
		if (GetBounds(visual) is not { } bounds)
		{
			return null;
		}
		if (_clipPath is null || _clipPath.Value.bounds != bounds)
		{
			_clipPath?.path.Release();
			_clipPath = (bounds, GeometryFactory.Current.CreateRectangleGeometry(bounds));
		}

		// The cache keeps its own reference, so hand the caller one of theirs — GetClipPath returns an owned
		// reference, and without this the first caller to release it would free the cached instance.
		_clipPath.Value.path.AddRef();
		return _clipPath.Value.path;
	}

	private protected override Rect? GetClipRect(Visual visual)
	{
		return GetBounds(visual);
	}
}
