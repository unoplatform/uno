#nullable enable

using System;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Skia draws into a persistent CPU buffer; <see cref="Present"/> uploads it to the <c>CoreWindow</c>
/// swap chain through <see cref="D3D11Presenter"/>.
/// </summary>
internal sealed class UwpSoftwareSwapChain : ISwapChain
{
	private readonly IUwpCoreWindowAdapter _adapter;

	public UwpSoftwareSwapChain(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
	}

	public GraphicsContextKind Kind => GraphicsContextKind.Software;

	public bool PreservesContents => true;

	public IRenderTarget AcquireRenderTarget(int width, int height)
		=> throw new NotImplementedException("TODO (P1)");

	public void Present()
	{
		// TODO (P1): D3D11Presenter.Present.
	}

	public void Dispose()
	{
		// TODO (P1)
	}
}
