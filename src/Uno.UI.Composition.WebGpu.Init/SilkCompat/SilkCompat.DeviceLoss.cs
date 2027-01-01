#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using SW = Silk.NET.WebGPU;

namespace Uno.UI.Composition.WebGpu.SilkCompat;

// wgpu-native panics on an error from the calls below, and a panic can't cross into managed code: it aborts the
// process. So once the device is lost, none of them may reach it. Its lost callback doesn't help on its own: it fires
// only when a call that reports errors runs into the loss, never when the loss happens.
internal static unsafe partial class Xlate
{
	// Only the renderer's device is tracked: an app can create others, and lose or release them as it likes. Both stay
	// null on the browser, which imports its device and whose implementation reports errors instead of panicking.
	private static nint _rendererDevice;
	private static nint _rendererQueue;
	// Never reset: the renderer creates one device per process (see WebGpuInitDevice.GetShared).
	private static int _rendererDeviceLost;
	private static int _pendingMaps;

	internal static void RegisterRendererDevice(nint device, nint queue)
	{
		_rendererQueue = queue;
		_rendererDevice = device;
	}

	/// <summary>Called by the renderer device's own lost callback. Returns false when the loss was already known.</summary>
	internal static bool ReportRendererDeviceLost() => Interlocked.Exchange(ref _rendererDeviceLost, 1) == 0;

	/// <summary>Whether the loss of the renderer's device was reported, without asking for it.</summary>
	internal static bool IsRendererDeviceLossKnown => Volatile.Read(ref _rendererDeviceLost) != 0;

	/// <summary>
	/// Whether the renderer's device is lost, asking wgpu-native rather than waiting to be told. Creating an encoder is
	/// the cheapest call that reports a loss, and it does so synchronously through the lost callback.
	/// </summary>
	internal static bool IsRendererDeviceLost
	{
		get
		{
			if (!IsRendererDeviceLossKnown && _rendererDevice != 0 && !WebGpuLoader.IsDawn)
			{
				WGPU.wgpuCommandEncoderRelease(WGPU.wgpuDeviceCreateCommandEncoder(_rendererDevice, null));
			}

			return IsRendererDeviceLossKnown;
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static void GuardedQueueSubmit(nint queue, nuint commandCount, nint commands)
	{
		if (queue != _rendererQueue || !IsRendererDeviceLost)
		{
			WGPU.wgpuQueueSubmit(queue, commandCount, commands);
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static ulong GuardedQueueSubmitForIndex(nint queue, nuint commandCount, nint commands)
		=> queue != _rendererQueue || !IsRendererDeviceLost ? WGPU.wgpuQueueSubmitForIndex(queue, commandCount, commands) : 0;

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static void GuardedSurfaceConfigure(nint surface, nint config)
	{
		if ((nint)((SW.SurfaceConfiguration*)config)->Device != _rendererDevice || !IsRendererDeviceLost)
		{
			((delegate* unmanaged[Cdecl]<nint, nint, void>)&wgpuSurfaceConfigure)(surface, config);
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static nint GuardedBufferGetMappedRange(nint buffer, nuint offset, nuint size)
		=> HasMappedRange(buffer) ? WGPU.wgpuBufferGetMappedRange(buffer, offset, size) : 0;

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static nint GuardedBufferGetConstMappedRange(nint buffer, nuint offset, nuint size)
		=> HasMappedRange(buffer) ? WGPU.wgpuBufferGetConstMappedRange(buffer, offset, size) : 0;

	// A map that failed because of the loss leaves nothing to return, and asking for its range panics.
	private static bool HasMappedRange(nint buffer)
		=> !IsRendererDeviceLossKnown || (_mapStates.TryGetValue(buffer, out var state) && state == SW.BufferMapState.Mapped);

	private static void AddDeviceLossGuards(Dictionary<string, nint> t)
	{
		// Only wgpu-native panics. Dawn reports a lost device, and replaces some of these entries with shims of its own.
		if (OperatingSystem.IsBrowser() || WebGpuLoader.IsDawn)
		{
			return;
		}

		t["wgpuQueueSubmit"] = (nint)(delegate* unmanaged[Cdecl]<nint, nuint, nint, void>)&GuardedQueueSubmit;
		t["wgpuQueueSubmitForIndex"] = (nint)(delegate* unmanaged[Cdecl]<nint, nuint, nint, ulong>)&GuardedQueueSubmitForIndex;
		t["wgpuSurfaceConfigure"] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&GuardedSurfaceConfigure;
		t["wgpuBufferGetMappedRange"] = (nint)(delegate* unmanaged[Cdecl]<nint, nuint, nuint, nint>)&GuardedBufferGetMappedRange;
		t["wgpuBufferGetConstMappedRange"] = (nint)(delegate* unmanaged[Cdecl]<nint, nuint, nuint, nint>)&GuardedBufferGetConstMappedRange;
	}
}
