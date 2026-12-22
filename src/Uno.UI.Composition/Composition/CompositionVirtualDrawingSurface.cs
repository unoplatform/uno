#nullable enable

using Microsoft.Graphics.DirectX;
using Windows.Graphics;

namespace Microsoft.UI.Composition;

public partial class CompositionVirtualDrawingSurface : CompositionDrawingSurface
{
	internal CompositionVirtualDrawingSurface(CompositionGraphicsDevice device, SizeInt32 size, DirectXPixelFormat pixelFormat, DirectXAlphaMode alphaMode)
		: base(device, size, pixelFormat, alphaMode)
	{
	}
}
