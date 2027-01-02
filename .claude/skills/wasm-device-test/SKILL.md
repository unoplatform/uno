---
description: Publish an Uno WebAssembly app and serve it on the local network so it can be opened on a phone, tablet, or another machine. Use when testing WASM behaviour that cannot be reproduced on a desktop browser — touch input, mobile GPUs, device refresh rates, small viewports.
---

## User Input

```text
$ARGUMENTS
```

You **MUST** consider the user input before proceeding (if not empty).

---

## Overview

You are executing the **WASM Device Test Skill**. It publishes an Uno Platform WebAssembly app and
serves the published output over HTTP **bound to all network interfaces**, so a phone or tablet on
the same network can load it.

Why not the obvious alternatives:

- `dotnet run` serves on `localhost` only — a phone cannot reach it.
- `python -m http.server` is reachable, but takes its MIME types from the machine (`.wasm` must be
  `application/wasm` for `WebAssembly.instantiateStreaming`), lets the browser cache old builds, and
  does not tell you which address to open.

Use it when the thing under test is device-specific: touch and gesture handling, inertia and fling
behaviour, display refresh rate (many phones idle at 60 Hz and boost to 120 Hz only while touch is
active), GPU rasterization, safe-area insets, or on-screen keyboard behaviour.

---

## Execution Workflow

### Phase 0: Parse User Input

| Input | Meaning | Default |
|---|---|---|
| a project path or name | the WASM head to publish | auto-detect (below) |
| `debug` | use `Debug` as `<Configuration>` in every command and path below | `Release` |
| `port <n>` | HTTP port | `8123` |
| `no-build` / `serve-only` | skip publish, serve the existing output | publish first |

**Always publish Release unless the user explicitly asks for Debug.** A Debug WebAssembly build is
dominated by interpreter overhead, so any conclusion about smoothness, frame rate, or responsiveness
drawn from it is meaningless.

**Auto-detecting the project.** Look for a WebAssembly head in this order:

1. A project the user named.
2. In the Uno Platform repo, `src/SamplesApp/SamplesApp/SamplesApp.csproj`.
3. Any `.csproj` whose `TargetFramework(s)` contains `browserwasm`.

If more than one candidate exists, ask which one rather than guessing.

### Phase 1: Publish

**CRITICAL**: WASM publish is slow (several minutes, and much longer with AOT). Set a timeout of
20+ minutes and **never cancel it**. Run it in the background and continue with Phase 2 setup.

```bash
dotnet publish <project> -c <Configuration> -f <tfm>
```

Notes:

- `publish` is required, not `build` — only publish produces the complete static web asset set.
- `<tfm>` is the project's `browserwasm` one, e.g. `net11.0-browserwasm`.
- In the Uno Platform repo, add `-p:UnoFastDevBuild=true -p:UnoTargetFrameworkOverride=<tfm>` to skip
  redundant outputs. Keep the `-browserwasm` suffix: a bare `net11.0` selects the desktop head.
- The published site root is
  `<project>/bin/<Configuration>/<tfm>/publish/wwwroot`. Verify `index.html` and `_framework/` exist
  before serving; if they do not, the publish did not complete.

If the publish fails, read the error and fix or report it. Do not fall back to serving a stale
output — the user will test the wrong bits and the result will be misleading.

### Phase 2: Serve

```bash
python .claude/skills/wasm-device-test/scripts/serve-wasm.py <wwwroot> [port]
```

Run it in the **background** — it blocks until stopped. The script prints the URLs to use:

```
Serving …/publish/wwwroot
  this machine : http://localhost:8123/
  other devices: http://192.168.1.20:8123/
```

It registers the .NET WebAssembly MIME types, sends `Cache-Control: no-store`, and logs each client's
first request and every error.

**Exposure:** it binds `0.0.0.0` over plain HTTP without authentication, so everyone on the network can
read the published folder until the server stops. Tell the user, and don't run it on a public network.

### Phase 3: Verify before handing over the URL

Check all three (in Windows PowerShell 5, write `curl.exe`):

```bash
# 1. the app is served: 200
curl -s -I http://localhost:<port>/index.html

# 2. .wasm has the right MIME type: Content-Type: application/wasm. Use any .wasm file from <wwwroot>/_framework
curl -s -I http://localhost:<port>/_framework/<file>.wasm

# 3. the LAN address answers: 200
curl -s -I -m 4 http://<lan-ip>:<port>/index.html
```

The script prints the default route's address first. Others may belong to VPN, WSL or Hyper-V adapters
that a phone cannot reach.

**This does not prove that the phone gets through.** The third request never leaves this machine, so a
firewall or Wi-Fi client isolation can still block the device. Ask the user to open the URL, then look
for `First request from <device-ip>` in the server output: if it is missing, the request never arrived.

**If the device cannot connect**, the host firewall is the usual cause. Give the user the command — do
not run it silently, since it needs elevation and opens the port to the network. It leaves out the
Public profile on purpose; on a trusted network marked Public, have them change it to Private:

```powershell
New-NetFirewallRule -DisplayName "Uno WASM device test" -Direction Inbound -LocalPort <port> -Protocol TCP -Action Allow -Profile Private,Domain
```

Remind the user to remove the rule when finished:

```powershell
Remove-NetFirewallRule -DisplayName "Uno WASM device test"
```

### Phase 4: Report

Give the user:

- the **device URL**, marked as not confirmed until a device has connected, and the localhost URL for
  desktop comparison
- the configuration that was published, so they know whether the numbers mean anything
- a note that first load transfers the full asset set (often 200 MB+ uncompressed) and will be slow
- what you expect to be better or unchanged, if this run is testing a specific change — so a result
  that contradicts it is recognisable as new information rather than noise

Tell the user the server is still running and offer to stop it. It holds the port until stopped.

---

## Notes and Limitations

- **HTTP only.** Browser APIs gated on a secure context (clipboard, geolocation, service workers) will
  not work over a plain LAN address. If the user needs those, they need HTTPS with a trusted certificate
  or a tunnel; say so rather than debugging the symptom.
- **No multithreaded builds.** They need `SharedArrayBuffer`, so a secure context plus COOP/COEP headers,
  which this server does not send, not even on `localhost`.
- **Same network required.** Guest/isolated Wi-Fi and many corporate networks block client-to-client
  traffic even when both devices are online. If the phone cannot connect but the desktop can, and
  the firewall rule is present, suspect AP isolation.
- **Not the runtime-test runner.** For automated WASM runtime tests use the `/runtime-tests` skill,
  which drives the test harness and collects results. This skill is for a human driving the app by
  hand on a device.
- **Stale builds.** `no-store` only controls the HTTP cache, not what a service worker keeps in Cache
  Storage. Service workers don't run on a plain HTTP LAN address, but they do on `localhost` and over
  HTTPS: if an old build shows up there, unregister the worker or clear the site data.
