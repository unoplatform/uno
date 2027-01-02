"""Static file server for a published Uno WebAssembly app, reachable from other devices.

Compared with `python -m http.server`, it:

* pins the MIME types, which Python otherwise takes from the machine (the registry on Windows),
  because `WebAssembly.instantiateStreaming` needs `application/wasm`;
* sends `Cache-Control: no-store`, so a republished app is picked up;
* prints the addresses a phone can use, and when a device first connects.

It serves the folder to the whole network over plain HTTP, without authentication, until stopped.

Usage:
    python serve-wasm.py <wwwroot> [port]
"""

import functools
import mimetypes
import os
import socket
import sys
import threading
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

DEFAULT_PORT = 8123

# Python's mimetypes DB is incomplete for the .NET WebAssembly asset set, and on Windows it is
# partly driven by the registry, so it varies per machine. Pin the ones that matter.
_MIME_TYPES = {
    ".wasm": "application/wasm",
    ".js": "text/javascript",
    ".mjs": "text/javascript",
    ".json": "application/json",
    ".dat": "application/octet-stream",
    ".blat": "application/octet-stream",
    ".pdb": "application/octet-stream",
    ".dll": "application/octet-stream",
    ".webcil": "application/octet-stream",
}


class Handler(SimpleHTTPRequestHandler):
    _seen_clients = set()
    _seen_clients_lock = threading.Lock()

    def end_headers(self):
        self.send_header("Cache-Control", "no-store, must-revalidate")
        super().end_headers()

    def log_request(self, code="-", size="-"):
        # One page load is hundreds of requests: log only new clients, which shows whether a device
        # got through at all, and errors.
        client = self.client_address[0]
        with self._seen_clients_lock:
            is_new = client not in self._seen_clients
            self._seen_clients.add(client)
        if is_new:
            print(f"First request from {client}", flush=True)
        if isinstance(code, int) and code >= 400:
            print(f"{int(code)} {client} {self.path}", flush=True)

    def log_message(self, fmt, *args):
        pass


def _lan_addresses():
    """Best-effort list of addresses another device on the network could use.

    Excludes loopback and link-local. Virtual adapters (VPN, WSL, Hyper-V) cannot be told
    apart reliably here, so all are returned, the default route's address first: that is the likely one.
    """
    addresses = []
    try:
        # The address of the default route. Nothing is sent; 192.0.2.1 is reserved for documentation.
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
            probe.connect(("192.0.2.1", 80))
            addresses.append(probe.getsockname()[0])
    except OSError:
        pass  # No default route, e.g. offline.
    try:
        # Other adapters, where the host name resolves to them (on Debian it is often just 127.0.1.1).
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            addresses.append(info[4][0])
    except socket.gaierror:
        pass  # The host name does not resolve; the default route is enough.
    return [a for a in dict.fromkeys(addresses) if not a.startswith(("127.", "169.254."))]


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1

    root = sys.argv[1]
    if not os.path.isfile(os.path.join(root, "index.html")):
        print(f"error: no index.html in {root}; pass the published wwwroot", file=sys.stderr)
        return 2

    port = sys.argv[2] if len(sys.argv) > 2 else str(DEFAULT_PORT)
    if not (port.isascii() and port.isdigit() and 0 < int(port) < 65536):
        print(f"error: not a port number: {port}", file=sys.stderr)
        return 2
    port = int(port)

    for extension, mime in _MIME_TYPES.items():
        mimetypes.add_type(mime, extension)

    handler = functools.partial(Handler, directory=root)
    server = ThreadingHTTPServer(("0.0.0.0", port), handler)

    print(f"Serving {root}")
    print(f"  this machine : http://localhost:{port}/")
    addresses = _lan_addresses()
    for address in addresses:
        print(f"  other devices: http://{address}:{port}/")
    if not addresses:
        print("  other devices: no network address found; check ipconfig / ip addr")
    print("Ctrl+C to stop.", flush=True)

    try:
        server.serve_forever()
    except KeyboardInterrupt:
        # Expected on Ctrl+C: exit cleanly without printing a traceback.
        return 0
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
