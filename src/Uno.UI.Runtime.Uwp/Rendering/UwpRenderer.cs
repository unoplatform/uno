#nullable enable

using System;
using Uno.UI.Composition.Drawing;
using Uno.UI.Hosting;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Owns the window's graphics backend and its render thread, which drives
/// <c>CompositionTarget.OnNativePlatformFrameRequested</c> into a <see cref="UwpSoftwareSwapChain"/>.
/// </summary>
internal sealed class UwpRenderer : IDisposable
{
	private readonly IXamlRootHost _host;
	private readonly IUwpCoreWindowAdapter _adapter;

	public UwpRenderer(IXamlRootHost host, IUwpCoreWindowAdapter adapter)
	{
		_host = host;
		_adapter = adapter;

		// TODO (P1): create the swap chain, negotiate via GraphicsRegistry.ContextFactory/Initialize, set
		// Compositor.IsSoftwareRenderer, and start the render thread.
	}

	/// <summary>The negotiated backend, or <see langword="null"/> until one is available.</summary>
	public IDrawingFactory? Factory => null;

	/// <summary>Requests a frame. Any thread; never blocks.</summary>
	public void Invalidate()
	{
		// TODO (P1): signal the render thread.
	}

	public void Dispose()
	{
		// TODO (P1): stop the render thread, then release the swap chain.
	}
}
