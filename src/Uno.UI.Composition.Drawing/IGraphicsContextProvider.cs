#nullable enable

using System;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// A drawing factory whose backend owns a live graphics device context (OpenGL, Vulkan, …) and is willing to
/// hand it out, so a drawing session can be rendered against — or can wrap images from — that same context.
/// </summary>
/// <remarks>
/// The context is exposed as <see cref="object"/> because this assembly carries no backend reference: every
/// graphics API here is negotiated (Silk.NET for WebGPU, SkiaSharp for Skia), and taking a SkiaSharp reference
/// to describe an OpenGL context would drag Skia into the WebGPU head. Callers cast to the concrete context
/// type of the backend they are already drawing with, and treat a failed cast as "no context to give".
/// A backend that does not host a device context, or has not created it yet, returns <c>null</c>.
/// </remarks>
public interface IGraphicsContextProvider
{
	/// <summary>The backend's live device context, or <c>null</c> before it exists or when there is none.</summary>
	object? GraphicsContext { get; }

	/// <summary>
	/// Binds the backend's context to the calling thread for the duration of the returned scope, or returns
	/// <c>null</c> when this backend does not need it (or cannot do it).
	/// </summary>
	IDisposable? MakeGraphicsContextCurrent();
}
