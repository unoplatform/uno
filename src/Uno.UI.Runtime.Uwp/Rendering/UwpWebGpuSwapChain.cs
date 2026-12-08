#nullable enable

using System;
using System.Diagnostics;
using Silk.NET.WebGPU;
using Uno.UI.Composition.Drawing;
using Uno.UI.Composition.WebGpu;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// The WebGPU renderer's swap chain on a CoreWindow: wgpu's DX12 backend, presenting through a composition swap chain
/// the adapter shows with Windows.UI.Composition (wgpu has no CoreWindow surface). Wraps the shared WebGPU context
/// only to time presents for <see cref="UwpRenderStats"/>.
/// </summary>
internal sealed unsafe class UwpWebGpuSwapChain : IUwpSwapChain, IWebGpuDeviceContext
{
	private readonly WebGpuSwapChainContext _context;

	private UwpWebGpuSwapChain(WebGpuSwapChainContext context) => _context = context;

	public static UwpWebGpuSwapChain? TryCreate(IUwpCoreWindowAdapter adapter, float scale, out string? failure)
	{
		try
		{
			var context = (WebGpuSwapChainContext)WebGpuContext.CreateSwapChainPanel(adapter.CreateCompositionSwapChainPanel(), scale);
			failure = null;
			return new UwpWebGpuSwapChain(context);
		}
		catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
		{
			// DllNotFoundException: webgpu.dll, or one of its imports (opengl32.dll, vcruntime140.dll on Xbox), is missing.
			failure = $"{ex.GetType().Name}: {ex.Message}";
			return null;
		}
	}

	public string Description => "WebGPU (wgpu-native, D3D12, composition swap chain)";

	public long LastPresentTicks { get; private set; }

	/// <summary>False when the last present was dropped in a way a later retry can fix (timed out, occluded).</summary>
	public bool LastPresentSucceeded => _context.LastPresentSucceeded;

	public GraphicsContextKind Kind => GraphicsContextKind.WebGpu;

	public bool PreservesContents => ((ISwapChain)_context).PreservesContents;

	public bool IsReadyForFrame => ((ISwapChain)_context).IsReadyForFrame;

	public IRenderTarget AcquireRenderTarget(int width, int height) => _context.AcquireRenderTarget(width, height);

	public void Present()
	{
		var start = Stopwatch.GetTimestamp();
		_context.Present();
		LastPresentTicks = Stopwatch.GetTimestamp() - start;
	}

	WebGPU IWebGpuDeviceContext.Api => ((IWebGpuDeviceContext)_context).Api;

	Instance* IWebGpuDeviceContext.Instance => ((IWebGpuDeviceContext)_context).Instance;

	Adapter* IWebGpuDeviceContext.Adapter => ((IWebGpuDeviceContext)_context).Adapter;

	Device* IWebGpuDeviceContext.Device => ((IWebGpuDeviceContext)_context).Device;

	Queue* IWebGpuDeviceContext.Queue => ((IWebGpuDeviceContext)_context).Queue;

	TextureFormat IWebGpuDeviceContext.ColorFormat => ((IWebGpuDeviceContext)_context).ColorFormat;

	public void Dispose() => _context.Dispose();
}
