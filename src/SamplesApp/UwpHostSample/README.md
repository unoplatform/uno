# UwpHostSample

A minimal UWP head (`CoreApplication` + `CoreWindow`, no UWP XAML) that runs an Uno app through
`Uno.UI.Runtime.Uwp` and `Uno.UI.Runtime.Uwp.Interop`, for Xbox in Developer Mode and Windows desktop.

- `UwpHostSample.csproj`: the UWP exe (`net10.0-windows10.0.26100.0`, `UseUwp`, win-x64, NativeAOT in Release),
  with its own `Package.appxmanifest` (`Windows.Universal` and `Windows.Xbox`, no capabilities).
- `../UwpHostSample.App/`: a plain `net10.0` library holding the Uno XAML (a counter and a 2x2 grid of buttons
  with directional focus navigation), so the UWP XAML compiler never sees it.
- `Program.cs`: `UwpCoreApplication.Run(adapter => UnoPlatformHostBuilder.Create()....UseUwp(adapter).Build().Run())`.
  It must not name any `Windows.*` type, as both Uno's and the WinRT projections are in scope. It writes
  `LocalState\uno.log`.

## Build

Packaging needs Visual Studio's MSBuild (`dotnet build` compiles but doesn't produce an MSIX), which
`build-local.ps1` drives:

```powershell
.\build-local.ps1                      # Debug, registers the loose layout (Developer Mode) and launches it on this PC
.\build-local.ps1 -Msix                # Release NativeAOT, test-signed .msix under AppPackages
```

Without `-Thumbprint`, `-Msix` signs with a self-signed certificate whose subject is the manifest `Publisher`
(`CN=UnoUwpHostSampleTest`), creating it in `CurrentUser\My` the first time. To use your own certificate,
change the `Publisher` to its subject and pass `-Thumbprint`.

## Xbox

Enable Device Portal in Dev Mode, then:

```powershell
.\deploy-xbox.ps1 -XboxIp <console ip>
```

It uploads the `.msix` through Device Portal (`curl.exe`), launches the app and saves a screenshot and
`uno.log` under `shots\`.
