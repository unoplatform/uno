#!/usr/bin/env python3
"""Waits until an EWMH window manager manages $DISPLAY.

Exits 0 once the root window carries _NET_SUPPORTING_WM_CHECK, 1 when the timeout (seconds, first argument) runs out.
Uses libX11 through ctypes, so the agent needs no x11-utils.
"""

import ctypes
import ctypes.util
import sys
import time


def main() -> int:
	timeout = float(sys.argv[1]) if len(sys.argv) > 1 else 15.0

	x11 = ctypes.cdll.LoadLibrary(ctypes.util.find_library("X11") or "libX11.so.6")
	x11.XOpenDisplay.argtypes = [ctypes.c_char_p]
	x11.XOpenDisplay.restype = ctypes.c_void_p
	x11.XCloseDisplay.argtypes = [ctypes.c_void_p]
	x11.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
	x11.XDefaultRootWindow.restype = ctypes.c_ulong
	x11.XInternAtom.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int]
	x11.XInternAtom.restype = ctypes.c_ulong
	x11.XGetWindowProperty.argtypes = [
		ctypes.c_void_p, ctypes.c_ulong, ctypes.c_ulong, ctypes.c_long, ctypes.c_long, ctypes.c_int, ctypes.c_ulong,
		ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_ulong),
		ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.c_void_p),
	]
	x11.XFree.argtypes = [ctypes.c_void_p]

	deadline = time.monotonic() + timeout
	while time.monotonic() < deadline:
		display = x11.XOpenDisplay(None)
		if display:
			try:
				atom = x11.XInternAtom(display, b"_NET_SUPPORTING_WM_CHECK", 0)
				actual_type = ctypes.c_ulong()
				actual_format = ctypes.c_int()
				item_count = ctypes.c_ulong()
				bytes_after = ctypes.c_ulong()
				data = ctypes.c_void_p()
				status = x11.XGetWindowProperty(
					display, x11.XDefaultRootWindow(display), atom, 0, 1, 0, 0,
					ctypes.byref(actual_type), ctypes.byref(actual_format), ctypes.byref(item_count),
					ctypes.byref(bytes_after), ctypes.byref(data))
				if data:
					x11.XFree(data)
				if status == 0 and item_count.value > 0:
					return 0
			finally:
				x11.XCloseDisplay(display)
		time.sleep(0.2)

	return 1


if __name__ == "__main__":
	sys.exit(main())
