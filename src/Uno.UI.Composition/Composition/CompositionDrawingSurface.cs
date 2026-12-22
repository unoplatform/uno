#nullable enable

using System;
using Microsoft.Graphics.DirectX;
using Windows.Foundation;
using Windows.Graphics;

namespace Microsoft.UI.Composition;

public partial class CompositionDrawingSurface : CompositionObject, ICompositionSurface
{
	private readonly CompositionGraphicsDevice _device;
	private SizeInt32 _size;

	internal CompositionDrawingSurface(CompositionGraphicsDevice device, SizeInt32 size, DirectXPixelFormat pixelFormat, DirectXAlphaMode alphaMode)
		: base(device.Compositor)
	{
		ValidateSize(size);
		_device = device;
		_size = size;
		PixelFormat = pixelFormat;
		AlphaMode = alphaMode;
	}

	public DirectXAlphaMode AlphaMode { get; }

	// The renderer picks the format it draws in; this reports the requested one.
	public DirectXPixelFormat PixelFormat { get; }

	public Size Size => new(_size.Width, _size.Height);

	public SizeInt32 SizeInt32 => _size;

	/// <summary>Changes the size. The content is lost and has to be drawn again.</summary>
	public void Resize(SizeInt32 sizePixels)
	{
		ValidateSize(sizePixels);
		_size = sizePixels;
		ResetContent();
	}

	partial void ResetContent();

	private static void ValidateSize(SizeInt32 size)
	{
		if (size.Width < 0 || size.Height < 0)
		{
			throw new ArgumentException("The size of a drawing surface can't be negative.", nameof(size));
		}
	}
}
