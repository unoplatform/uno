#nullable enable

using Microsoft.Graphics.DirectX;
using Windows.Foundation;
using Windows.Graphics;

namespace Microsoft.UI.Composition;

public partial class CompositionGraphicsDevice : CompositionObject
{
	// WinUI creates this through ICompositorInterop, from the caller's own Direct3D or Direct2D device. Uno draws
	// through the renderer of the window, so there is no device to pass.
	internal CompositionGraphicsDevice(Compositor compositor) : base(compositor)
	{
	}

	/// <summary>
	/// Raised when content drawn earlier can't be reproduced by a new renderer, so surfaces have to be drawn again.
	/// </summary>
	public event TypedEventHandler<CompositionGraphicsDevice, RenderingDeviceReplacedEventArgs>? RenderingDeviceReplaced;

	public CompositionDrawingSurface CreateDrawingSurface(Size sizePixels, DirectXPixelFormat pixelFormat, DirectXAlphaMode alphaMode)
		=> CreateDrawingSurface2(new SizeInt32((int)sizePixels.Width, (int)sizePixels.Height), pixelFormat, alphaMode);

	public CompositionDrawingSurface CreateDrawingSurface2(SizeInt32 sizePixels, DirectXPixelFormat pixelFormat, DirectXAlphaMode alphaMode)
		=> new(this, sizePixels, pixelFormat, alphaMode);

	internal void RaiseRenderingDeviceReplaced() => RenderingDeviceReplaced?.Invoke(this, new RenderingDeviceReplacedEventArgs(this));
}
