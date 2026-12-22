#nullable enable

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Implemented by geometry sources that are backed by an <see cref="IGeometry"/>, such as Win2D's CanvasGeometry, so
/// that a CompositionPath can use them.
/// </summary>
public interface IGeometryProvider
{
	/// <summary>The geometry, which the provider keeps owning.</summary>
	IGeometry Geometry { get; }
}
