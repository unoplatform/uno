# SamplesApp.Uwp

The full SamplesApp on the UWP CoreWindow host (`Uno.UI.Runtime.Uwp`), for Xbox in Developer Mode and Windows
desktop. It follows [UwpHostSample](../UwpHostSample/README.md), with two differences:

- **JIT, self-contained.** SamplesApp leans on reflection (sample discovery, runtime tests), so no NativeAOT.
  JIT runs fine on Xbox.
- **A payload instead of a project reference.** SamplesApp is a single-project Uno.Sdk head, whose TFMs a
  `net10.0-windows` UWP project can't reference. `build-local.ps1` publishes its desktop target
  (`net10.0-desktop`, win-x64, framework-dependent) to `obj\SamplesAppPayload\<Configuration>\`, and the
  head packages that folder as content, minus what the head already ships (Uno.UI, the runtime...) and the
  desktop-only extras (LibVLC, native pdbs, non-Windows natives). `Program.cs` loads the payload assemblies
  through an `AssemblyLoadContext.Resolving` handler, as they aren't in the head's `deps.json`.

## Build

```powershell
.\build-local.ps1                          # Debug loose layout, registered (Developer Mode) and launched on this PC
.\build-local.ps1 -Configuration Release   # same, Release
.\build-local.ps1 -Msix                    # Release, test-signed .msix under AppPackages (~130 MB)
```

`-SkipPayload` reuses the last payload when only the head changed. Signing works as in UwpHostSample
(`CN=UnoUwpHostSampleTest`).

## Xbox

```powershell
.\deploy-xbox.ps1 -XboxIp <console ip>
.\deploy-xbox.ps1 -XboxIp <console ip> -SkipInstall -LaunchArgs 'sample=Buttons/Button_Events'
```

Device Portal can't pass launch arguments, so `-LaunchArgs` uploads them to `LocalState\launch-arguments.txt`,
which the app uses when its activation has none. That gives SamplesApp's `sample=Category/Name` deep link
(the sample's display name, not its class name) without a controller. Each run saves a screenshot and
`LocalState\uno.log` under `shots\`.

`-TraceInput` drops a `LocalState\uno-trace-input` flag, so the host logs every key, its Handled result and the
focus before and after it to `LocalState\input-trace.log`. `get-xbox-file.ps1 -XboxIp <ip> -Name input-trace.log`
fetches it into `shots\` while the app keeps running.
