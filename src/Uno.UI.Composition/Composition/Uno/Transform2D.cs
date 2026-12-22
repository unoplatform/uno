#nullable enable

using System.Numerics;

namespace Uno.UI.Composition;

internal static class Transform2D
{
	/// <summary>
	/// Combines the 2D transform properties in the order WinUI applies them to shapes, clips and brushes alike.
	/// </summary>
	/// <param name="anchor">The anchor point, in pixels.</param>
	internal static Matrix3x2 Create(Vector2 anchor, Vector2 scale, float rotation, Vector2 center, Vector2 offset, in Matrix3x2 transformMatrix)
	{
		var transform = Matrix3x2.Identity;

		if (anchor != Vector2.Zero)
		{
			transform = Matrix3x2.CreateTranslation(-anchor);
		}

		if (scale != Vector2.One)
		{
			transform *= Matrix3x2.CreateScale(scale, center);
		}

		if (rotation is not 0)
		{
			transform *= Matrix3x2.CreateRotation(rotation, center);
		}

		if (offset != Vector2.Zero)
		{
			transform *= Matrix3x2.CreateTranslation(offset);
		}

		return transformMatrix.IsIdentity ? transform : transform * transformMatrix;
	}
}
