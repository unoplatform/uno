using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Uno.Foundation.Logging;
using Uno.UI.NativeElementHosting;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Uno.UI.Runtime.Win32;

internal sealed class Win32DisplayAreaExtension : IDisplayAreaExtension
{
	public static Win32DisplayAreaExtension Instance { get; } = new();

	private Win32DisplayAreaExtension()
	{
	}

	public DisplayArea? GetPrimary() => GetFromPoint(default, DisplayAreaFallback.Primary);

	public unsafe IReadOnlyList<DisplayArea> FindAll()
	{
		List<DisplayArea> areas = [];
		var handle = GCHandle.Alloc(areas);
		try
		{
			if (!PInvoke.EnumDisplayMonitors(default, (RECT*)null, &AddMonitor, GCHandle.ToIntPtr(handle)))
			{
				this.LogError()?.Error($"{nameof(PInvoke.EnumDisplayMonitors)} failed: {Win32Helper.GetErrorMessage()}");
			}
		}
		finally
		{
			handle.Free();
		}

		return areas;
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static unsafe BOOL AddMonitor(HMONITOR monitor, HDC hdc, RECT* bounds, LPARAM areas)
	{
		if (Create(monitor) is { } area)
		{
			((List<DisplayArea>)GCHandle.FromIntPtr(areas).Target!).Add(area);
		}

		return true;
	}

	public DisplayArea? GetFromWindow(AppWindow? window, DisplayAreaFallback fallback)
	{
		var hwnd = window?.NativeAppWindow is Win32WindowWrapper { NativeWindow: Win32NativeWindow native } ? (HWND)native.Hwnd : HWND.Null;
		return Create(PInvoke.MonitorFromWindow(hwnd, ToFlags(fallback)));
	}

	public DisplayArea? GetFromPoint(PointInt32 point, DisplayAreaFallback fallback)
		=> Create(PInvoke.MonitorFromPoint(new System.Drawing.Point(point.X, point.Y), ToFlags(fallback)));

	public DisplayArea? GetFromRect(RectInt32 rect, DisplayAreaFallback fallback)
	{
		RECT native = new(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height);
		return Create(PInvoke.MonitorFromRect(in native, ToFlags(fallback)));
	}

	public DisplayArea? GetFromDisplayId(Microsoft.UI.DisplayId displayId) => Create((HMONITOR)(nint)displayId.Value);

	private static MONITOR_FROM_FLAGS ToFlags(DisplayAreaFallback fallback) => fallback switch
	{
		DisplayAreaFallback.Primary => MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY,
		DisplayAreaFallback.Nearest => MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST,
		_ => MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL,
	};

	private static unsafe DisplayArea? Create(HMONITOR monitor)
	{
		if (monitor.Value == IntPtr.Zero)
		{
			return null;
		}

		var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
		if (!PInvoke.GetMonitorInfo(monitor, &info))
		{
			typeof(Win32DisplayAreaExtension).LogError()?.Error($"{nameof(PInvoke.GetMonitorInfo)} failed: {Win32Helper.GetErrorMessage()}");
			return null;
		}

		return new(new Microsoft.UI.DisplayId((ulong)(nint)monitor), (info.dwFlags & PInvoke.MONITORINFOF_PRIMARY) != 0, ToRect(info.rcMonitor), ToRect(info.rcWork));
	}

	private static RectInt32 ToRect(RECT rect) => new() { X = rect.left, Y = rect.top, Width = rect.right - rect.left, Height = rect.bottom - rect.top };
}
