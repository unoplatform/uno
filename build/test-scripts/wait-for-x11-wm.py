#!/usr/bin/env python3
"""Waits until an EWMH window manager manages $DISPLAY.

Exits 0 once a window manager owns the display, 1 when the timeout (seconds, first argument) runs out, and 2 when the
check itself can't run. Uses libX11 through ctypes, so the agent needs no x11-utils.
"""

import ctypes
import ctypes.util
import sys
import time

CHECK_ATOM = b"_NET_SUPPORTING_WM_CHECK"
ERROR_HANDLER = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)


def load_x11():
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
	x11.XSetErrorHandler.argtypes = [ERROR_HANDLER]
	x11.XSetErrorHandler.restype = ctypes.c_void_p
	return x11


def read_check_window(x11, display, window) -> int:
	"""The window named by _NET_SUPPORTING_WM_CHECK on the given window, or 0."""
	actual_type = ctypes.c_ulong()
	actual_format = ctypes.c_int()
	item_count = ctypes.c_ulong()
	bytes_after = ctypes.c_ulong()
	data = ctypes.c_void_p()
	status = x11.XGetWindowProperty(
		display, window, x11.XInternAtom(display, CHECK_ATOM, 0), 0, 1, 0, 0,
		ctypes.byref(actual_type), ctypes.byref(actual_format), ctypes.byref(item_count),
		ctypes.byref(bytes_after), ctypes.byref(data))
	if not data:
		return 0
	try:
		if status != 0 or item_count.value == 0 or actual_format.value != 32:
			return 0
		return ctypes.cast(data, ctypes.POINTER(ctypes.c_ulong))[0]
	finally:
		x11.XFree(data)


def is_managed(x11) -> bool:
	display = x11.XOpenDisplay(None)
	if not display:
		return False
	try:
		window = read_check_window(x11, display, x11.XDefaultRootWindow(display))
		# A window manager that died leaves the root property behind, but its window is gone. EWMH has a live one
		# point to itself.
		return window != 0 and read_check_window(x11, display, window) == window
	finally:
		x11.XCloseDisplay(display)


def main() -> int:
	timeout = float(sys.argv[1]) if len(sys.argv) > 1 else 15.0

	try:
		x11 = load_x11()
	except OSError as e:
		print(f"Could not load libX11: {e}", file=sys.stderr)
		return 2

	# The default handler exits the process, here on the BadWindow a stale property leads to.
	ignore_errors = ERROR_HANDLER(lambda display, event: 0)
	x11.XSetErrorHandler(ignore_errors)

	deadline = time.monotonic() + timeout
	while time.monotonic() < deadline:
		if is_managed(x11):
			return 0
		time.sleep(0.2)

	return 1


if __name__ == "__main__":
	sys.exit(main())
