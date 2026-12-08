#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Uno.UI.Runtime.Uwp.Interop;

/// <summary>
/// A bare COM object implementing <c>ISwapChainPanelNative</c> (IUnknown + <c>SetSwapChain</c>), for renderers that
/// can only present to a XAML <c>SwapChainPanel</c>, like wgpu's DX12 backend. A CoreWindow view has no XAML, so the
/// swap chain it receives is forwarded to <see cref="_setSwapChain"/>, which shows it through Windows.UI.Composition.
/// </summary>
internal sealed unsafe class CompositionSwapChainPanel
{
	private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
	private static readonly Guid IID_UwpSwapChainPanelNative = new("F92F19D2-3ADE-45A6-A20C-F6F1EA90554B");
	private static readonly Guid IID_WinUISwapChainPanelNative = new("63AAD0B8-7C24-40FF-85A8-640D944CC325");

	private const int E_NOINTERFACE = unchecked((int)0x80004002);

	[StructLayout(LayoutKind.Sequential)]
	private struct Native
	{
		public void** Vtbl;
		public nint Handle;
		public int Refs;
	}

	private static readonly void** _vtbl = CreateVtbl();

	private readonly Func<nint, int> _setSwapChain;

	/// <param name="setSwapChain">Receives the borrowed <c>IDXGISwapChain*</c> on the caller's thread; returns an HRESULT.</param>
	public CompositionSwapChainPanel(Func<nint, int> setSwapChain)
	{
		_setSwapChain = setSwapChain;
		var native = (Native*)NativeMemory.AllocZeroed((nuint)sizeof(Native));
		native->Vtbl = _vtbl;
		// Lives as long as the process: a renderer may keep its reference to the panel until it exits.
		native->Handle = GCHandle.ToIntPtr(GCHandle.Alloc(this));
		native->Refs = 1;
		Pointer = (nint)native;
	}

	/// <summary>The <c>ISwapChainPanelNative*</c>, owned by this object.</summary>
	public nint Pointer { get; }

	private static void** CreateVtbl()
	{
		var vtbl = (void**)NativeMemory.AllocZeroed((nuint)(sizeof(void*) * 4));
		vtbl[0] = (delegate* unmanaged[Stdcall]<Native*, Guid*, void**, int>)&QueryInterface;
		vtbl[1] = (delegate* unmanaged[Stdcall]<Native*, uint>)&AddRef;
		vtbl[2] = (delegate* unmanaged[Stdcall]<Native*, uint>)&Release;
		vtbl[3] = (delegate* unmanaged[Stdcall]<Native*, nint, int>)&SetSwapChain;
		return vtbl;
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static int QueryInterface(Native* self, Guid* iid, void** ppv)
	{
		if (*iid == IID_IUnknown || *iid == IID_UwpSwapChainPanelNative || *iid == IID_WinUISwapChainPanelNative)
		{
			Interlocked.Increment(ref self->Refs);
			*ppv = self;
			return 0;
		}

		*ppv = null;
		return E_NOINTERFACE;
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static uint AddRef(Native* self) => (uint)Interlocked.Increment(ref self->Refs);

	// The managed side keeps its own reference, so the count never reaches zero.
	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static uint Release(Native* self) => (uint)Math.Max(1, Interlocked.Decrement(ref self->Refs));

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static int SetSwapChain(Native* self, nint swapChain)
	{
		try
		{
			return ((CompositionSwapChainPanel)GCHandle.FromIntPtr(self->Handle).Target!)._setSwapChain(swapChain);
		}
		catch (Exception ex)
		{
			return ex.HResult;
		}
	}
}
