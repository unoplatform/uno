#nullable enable

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.UI.Composition;
using WinRT;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	private static readonly Guid IID_ICompositorInterop = new("25297D5C-3AD4-4C9C-B5CF-E36A38512330");

	private CompositionSwapChainPanel? _swapChainPanel;
	private Compositor? _compositor;
	private CompositionTarget? _compositionTarget;
	private SpriteVisual? _swapChainVisual;

	public nint CreateCompositionSwapChainPanel()
		=> (_swapChainPanel ??= new CompositionSwapChainPanel(OnSetSwapChain)).Pointer;

	// Called by the renderer, usually on its own thread. Composition objects belong to the view thread, so the swap
	// chain is kept alive and bound there.
	private int OnSetSwapChain(nint swapChain)
	{
		if (swapChain == 0)
		{
			return 0;
		}

		Marshal.AddRef(swapChain);
		RaiseOnViewThread(() =>
		{
			try
			{
				BindSwapChain(swapChain);
			}
			finally
			{
				Marshal.Release(swapChain);
			}
		});
		return 0;
	}

	private unsafe void BindSwapChain(nint swapChain)
	{
		if (_compositor is null)
		{
			_compositor = new Compositor();
			_compositionTarget = _compositor.CreateTargetForCurrentView();
			_swapChainVisual = _compositor.CreateSpriteVisual();
			_swapChainVisual.RelativeSizeAdjustment = Vector2.One;
			_compositionTarget.Root = _swapChainVisual;
		}

		var compositor = ((IWinRTObject)_compositor).NativeObject.ThisPtr;
		Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositor, in IID_ICompositorInterop, out var interop));
		nint surfacePtr = 0;
		try
		{
			// ICompositorInterop::CreateCompositionSurfaceForSwapChain, after IUnknown and CreateCompositionSurfaceForHandle.
			var createForSwapChain = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(void***)interop)[4];
			Marshal.ThrowExceptionForHR(createForSwapChain(interop, swapChain, &surfacePtr));

			var brush = _compositor.CreateSurfaceBrush(MarshalInterface<ICompositionSurface>.FromAbi(surfacePtr));
			brush.Stretch = CompositionStretch.Fill;
			_swapChainVisual!.Brush = brush;
		}
		finally
		{
			Marshal.Release(interop);
			if (surfacePtr != 0)
			{
				Marshal.Release(surfacePtr);
			}
		}
	}
}
