#nullable enable

namespace Microsoft.UI.Composition;

public partial class RenderingDeviceReplacedEventArgs : CompositionObject
{
	internal RenderingDeviceReplacedEventArgs(CompositionGraphicsDevice graphicsDevice) : base(graphicsDevice.Compositor)
		=> GraphicsDevice = graphicsDevice;

	public CompositionGraphicsDevice GraphicsDevice { get; }
}
