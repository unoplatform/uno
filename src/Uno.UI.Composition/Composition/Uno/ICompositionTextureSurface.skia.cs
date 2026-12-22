#nullable enable

using System.Numerics;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Composition;

/// <summary>A composition surface whose content is a texture of the backend it is painted by.</summary>
internal interface ICompositionTextureSurface
{
	/// <summary>Size of the content in pixels, or null when there is nothing to draw.</summary>
	Vector2? Size { get; }

	/// <summary>The content as a texture of <paramref name="factory"/>'s backend. The surface keeps owning it.</summary>
	ITexture? GetTexture(IDrawingFactory factory);
}
