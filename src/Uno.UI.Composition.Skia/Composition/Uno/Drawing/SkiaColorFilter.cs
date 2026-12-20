#nullable enable

using SkiaSharp;

namespace Uno.UI.Composition.Drawing;

/// <summary>SkiaSharp-backed <see cref="IColorFilter"/> wrapping an <see cref="SKColorFilter"/>.</summary>
internal sealed class SkiaColorFilter : DrawingResource, IColorFilter
{
	public SkiaColorFilter(SKColorFilter colorFilter) => ColorFilter = colorFilter;

	public SKColorFilter ColorFilter { get; }

	protected override void Free() => ColorFilter.Dispose();

	private static readonly float[] IdentityMatrix =
	{
		1, 0, 0, 0, 0,
		0, 1, 0, 0, 0,
		0, 0, 1, 0, 0,
		0, 0, 0, 1, 0,
	};

	// Skia builds no filter for a matrix with a non-finite value (an effect parameter that went NaN, for example):
	// such a matrix leaves the colors as they are.
	internal static SKColorFilter CreateMatrixOrIdentity(float[] matrix)
		=> SKColorFilter.CreateColorMatrix(matrix) ?? SKColorFilter.CreateColorMatrix(IdentityMatrix);
}
