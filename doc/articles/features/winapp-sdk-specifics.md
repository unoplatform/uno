---
uid: Uno.Features.WinAppSDK
---

# Specific considerations for WinAppSDK

## Adjusting Windows SDK References

When building a WinUI3 app, you may encounter the following error message:

```output
error NETSDK1148: A referenced assembly was compiled using a newer version of Microsoft.Windows.SDK.NET.dll. Please update to a newer .NET SDK in order to reference this assembly.
```

This indicates that your application, or current .NET SDK is using a version of the Windows .NET SDK which is lower than the SDKs used to compile any of your projects dependent nuget packages.

To fix this, find or add the following block in your Windows `.csproj` file:

```xml
<ItemGroup>
    <!--
    If you encounter this error message:

        error NETSDK1148: A referenced assembly was compiled using a newer version of Microsoft.Windows.SDK.NET.dll. Please update to a newer .NET SDK in order to reference this assembly.

    This means that the two packages below must be aligned with the "build" version number of
    the "Microsoft.Windows.SDK.BuildTools" package above, and the "revision" version number
    must be the highest found in https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref.
    -->

    <FrameworkReference Update="Microsoft.Windows.SDK.NET.Ref" RuntimeFrameworkVersion="10.0.22000.25" />
    <FrameworkReference Update="Microsoft.Windows.SDK.NET.Ref" TargetingPackVersion="10.0.22000.25" />
</ItemGroup>
```

To find the appropriate version:

- The two `FrameworkReference` packages must be aligned with the "build" version number (`22000` in the example above) of the "Microsoft.Windows.SDK.BuildTools" package defined earlier in the project
- The "revision" version number (`25` in the example above) must be the highest found in the versions of https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref.

## Un-packaged application support

The **Uno Platform App** template creates a packaged (MSIX) Windows head: the project has a `Package.appxmanifest`, and the **MyApp (WinAppSDK Packaged)** launch profile deploys the app as a package. A packaged head uses the Windows App Runtime installed on the machine, and it only starts with a package identity.

To run the app unpackaged instead:

- Set `WindowsPackageType` to `None` in the project. The Uno.Sdk then bundles the Windows App SDK runtime with the app (`WindowsAppSDKSelfContained`):

    ```xml
    <PropertyGroup>
      <WindowsPackageType>None</WindowsPackageType>
    </PropertyGroup>
    ```

- Start it with the **MyApp (WinAppSDK Unpackaged)** launch profile. If `Properties/launchSettings.json` doesn't have it, add it:

    ```json
    "MyApp (WinAppSDK Unpackaged)": {
      "commandName": "Project",
      "compatibleTargetFramework": "windows"
    }
    ```

Without `WindowsPackageType` set to `None`, the Unpackaged profile starts the packaged head's executable without a package, and the app fails at startup with `REGDB_E_CLASSNOTREG` (`0x80040154`).
