using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.UI.Windowing;
using Microsoft.UI.Windowing.Native;
using Uno.Disposables;
namespace Uno.UI.Runtime.X11;

internal class X11NativeOverlappedPresenter(X11Window x11Window, X11WindowWrapper wrapper) : INativeOverlappedPresenter
{
	// EWMH has _NET_WM_ALLOWED_ACTIONS: https://specifications.freedesktop.org/wm-spec/wm-spec-1.3.html#idm45912237317440
	// but it turns out that these shouldn't be set by the client, but only read to see what actions are available.
	// Setting them doesn't really do anything.
	// There is also this from ICCCM, but I don't think people use this anymore:
	// https://specifications.freedesktop.org/wm-spec/wm-spec-1.3.html#NORESIZE
	// What works is using the Motif WM hints, which aren't standardized or documented anywhere
	// https://stackoverflow.com/a/13788970

	// This doesn't prevent resizing using xlib calls (e.g. XResizeWindow), so settings the size ApplicationView for example would still work.
	public void SetIsResizable(bool isResizable) => X11Helper.SetMotifWMFunctions(x11Window, isResizable, (IntPtr)MotifFunctions.Resize);

	public void SetIsModal(bool isModal)
	{
		// TODO: modal windows
	}

	// Making the window unminimizable removes the `-` button in the title bar and greys out the `Minimize` option if
	// you open the Menu, but the window will still be minimizable if you click on the window icon in the dock/task bar.
	// This is at least what happens on XFCE. Since these are just "hints", each WM can choose what it means to be "minimizable" differently.
	public void SetIsMinimizable(bool isMinimizable) => X11Helper.SetMotifWMFunctions(x11Window, isMinimizable, (IntPtr)MotifFunctions.Minimize);

	public void SetIsMaximizable(bool isMaximizable) => X11Helper.SetMotifWMFunctions(x11Window, isMaximizable, (IntPtr)MotifFunctions.Maximize);

	public void SetIsAlwaysOnTop(bool isAlwaysOnTop)
	{
		X11Helper.SetWMHints(
			x11Window,
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE),
			isAlwaysOnTop ? 1 : 0,
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_ABOVE));
	}

	public void Maximize()
	{
		X11Helper.SetWMHints(
			x11Window,
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE),
			1,
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_HORZ),
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_VERT));
	}

	public void Minimize(bool activateWindow)
	{
		using var lockDiposable = X11Helper.XLock(x11Window.Display);

		// Minimizing while in full screen could be buggy depending on the implementation
		// https://stackoverflow.com/questions/6381098/minimize-fullscreen-xlib-opengl-window
		wrapper.SetFullScreenMode(false);

		// XLib.XScreenNumberOfScreen(x11Window.Display, screen) is buggy. We use the default screen instead (which should be fine for 99% of cases)
		_ = XLib.XIconifyWindow(x11Window.Display, x11Window.Window, XLib.XDefaultScreen(x11Window.Display));
		_ = XLib.XFlush(x11Window.Display);
	}

	// Title and Border go together: some window managers draw a title bar for Border alone, and wlroots-based ones
	// (labwc) draw nothing for Title without Border. So unlike on WinUI, a border without a title bar can't be honoured.
	public void SetBorderAndTitleBar(bool hasBorder, bool hasTitleBar) => wrapper.SetPresenterHasTitleBar(hasTitleBar);

	public void Restore(bool activateWindow)
	{
		// https://stackoverflow.com/a/30256233
		using var lockDiposable = X11Helper.XLock(x11Window.Display);

		var state = ReadState();
		if (state == OverlappedPresenterState.Maximized)
		{
			X11Helper.SetWMHints(
				x11Window,
				X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE),
				0,
				X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_HORZ),
				X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_VERT));
		}

		var shouldActivate = activateWindow || state == OverlappedPresenterState.Minimized;
		if (!shouldActivate)
		{
			XWindowAttributes attributes = default;
			_ = XLib.XGetWindowAttributes(x11Window.Display, x11Window.Window, ref attributes);
			shouldActivate = attributes.map_state == MapState.IsUnmapped;
		}

		if (shouldActivate)
		{
			wrapper.Activate();
		}
	}

	public OverlappedPresenterState State => wrapper.PresenterState;

	internal OverlappedPresenterState ReadState()
	{
		using var xLock = X11Helper.XLock(x11Window.Display);
		var states = GetWMState();
		var minimized = X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_HIDDEN);
		var maximizedHorizontal = X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_HORZ);
		var maximizedVertical = X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE_MAXIMIZED_VERT);

		if (states.Contains(minimized))
		{
			return OverlappedPresenterState.Minimized;
		}
		if (states.Contains(maximizedHorizontal) || states.Contains(maximizedVertical))
		{
			return OverlappedPresenterState.Maximized;
		}
		return OverlappedPresenterState.Restored;
	}

	private unsafe IntPtr[] GetWMState()
	{
		using var _1 = X11Helper.XLock(x11Window.Display);

		var _2 = XLib.XGetWindowProperty(
			x11Window.Display,
			x11Window.Window,
			X11Helper.GetAtom(x11Window.Display, X11Helper._NET_WM_STATE),
			0,
			X11Helper.LONG_LENGTH,
			false,
			X11Helper.AnyPropertyType,
			out IntPtr actualType,
			out int actual_format,
			out IntPtr nItems,
			out _,
			out IntPtr prop);

		using var _3 = new DisposableStruct<IntPtr>(static p => { _ = XLib.XFree(p); }, prop);

		if (actualType == X11Helper.None)
		{
			// A restored or not-yet-mapped window can have no state property.
			return Array.Empty<IntPtr>();
		}

		Debug.Assert(actual_format == 32);
		var span = new Span<IntPtr>(prop.ToPointer(), (int)nItems);

		return span.ToArray();
	}

	public unsafe void SetSizeConstraints(int? preferredMinimumWidth, int? preferredMinimumHeight, int? preferredMaximumWidth, int? preferredMaximumHeight)
	{
		var minWidth = preferredMinimumWidth ?? 0;
		var minHeight = preferredMinimumHeight ?? 0;
		var maxWidth = preferredMaximumWidth ?? int.MaxValue;
		var maxHeight = preferredMaximumHeight ?? int.MaxValue;
		XSizeHints hints = new();
		hints.min_width = minWidth;
		hints.min_height = minHeight;
		hints.max_width = maxWidth;
		hints.max_height = maxHeight;
		hints.flags = (int)XSizeHintsFlags.PMinSize | (int)XSizeHintsFlags.PMaxSize;
		XLib.XSetWMNormalHints(x11Window.Display, x11Window.Window, ref hints);
	}
}
