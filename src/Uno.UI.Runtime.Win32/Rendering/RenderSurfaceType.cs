using System;

namespace Uno.UI.Runtime.Win32;

/// <summary>
/// The Skia render surface type formerly selected through <see cref="Win32Host.RenderSurfaceType"/>.
/// </summary>
/// <remarks>
/// This type has no effect. Use <see cref="Uno.UI.Hosting.Win32RenderingBackend"/> with
/// <c>UseWin32</c> and <c>ForceRenderingBackend</c> to select the renderer.
/// </remarks>
[Obsolete("RenderSurfaceType has no effect. Use Win32RenderingBackend with ForceRenderingBackend to select the renderer.")]
public enum RenderSurfaceType
{
	Software,
	OpenGL,
}
