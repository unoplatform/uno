#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// A D3D11 device and a <c>FLIP_SEQUENTIAL</c> swap chain for the <c>CoreWindow</c>. Each frame's BGRA
/// buffer goes up with <c>UpdateSubresource</c>, then <c>Present(1, 0)</c> paces the render thread.
/// </summary>
internal sealed class D3D11Presenter : IDisposable
{
	public D3D11Presenter(nint coreWindowUnknown)
	{
		// TODO (P1): port from the M0 probe (D3D11CreateDevice, CreateSwapChainForCoreWindow).
	}

	public void Dispose()
	{
		// TODO (P1)
	}
}
