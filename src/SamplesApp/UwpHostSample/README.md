# UwpHostSample

A minimal UWP head (`CoreApplication` + `CoreWindow`, no UWP XAML) that runs an Uno app through
`Uno.UI.Runtime.Uwp` and `Uno.UI.Runtime.Uwp.Interop`, for Xbox in Developer Mode and Windows desktop.

Planned layout:

- `UwpHostSample.csproj`: UWP exe, `net10.0-windows10.0.26100.0`, `UseUwp`, win-x64, with its own
  `Package.appxmanifest` (`Windows.Universal` and `Windows.Xbox`, no `runFullTrust`).
- `UwpHostSample.App/`: a plain `net10.0` library holding the Uno XAML, so the UWP XAML compiler never sees it.
- `Program.cs`: `UwpCoreApplication.Run(adapter => UnoPlatformHostBuilder.Create().App(() => new App()).UseUwp(adapter).Build().Run());`
  The head must not name any `Windows.*` type itself, as both Uno's and the WinRT projections are in scope.

Building the package needs Visual Studio MSBuild; `dotnet build` compiles but doesn't produce an MSIX.
