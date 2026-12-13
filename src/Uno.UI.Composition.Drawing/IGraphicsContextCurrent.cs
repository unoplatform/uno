#nullable enable

using System;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// A graphics device context that can be bound to the calling thread for the duration of a scope.
/// </summary>
/// <remarks>
/// Composite drawing callbacks (for example <c>SKCanvasElement.RenderOverride</c>) run after the host has released
/// the GL context, so anything that talks to GL from inside such a callback — a video render API, a custom shader,
/// a third-party renderer — finds no current context and fails. Backends that can rebind it implement this.
/// </remarks>
public interface IGraphicsContextCurrent
{
	/// <summary>Makes the context current and returns a scope that restores whatever was current before.</summary>
	IDisposable MakeCurrent();
}
