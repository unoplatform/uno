---
uid: Uno.Features.ApplicationData
---

# Application Data and Settings

<img src="../Assets/features/applicationdata/appdata.jpg" alt="Application Data and Preferences" style="width: 400px;" />

To store persistent application data and user settings, you can utilize the `Windows.Storage.ApplicationData` class in Uno Platform.

## Legend

- ✔  Supported

| Picker             | WinUI      | WebAssembly | Android | iOS   | macOS | Skia Desktop |
|--------------------|------------|-------------|---------|-------|-------|--------------|
| `LocalFolder`      | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |
| `RoamingFolder`    | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |
| `LocalCacheFolder` | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |
| `TemporaryFolder`  | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |
| `LocalSettings`    | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |
| `RoamingSettings`  | ✔         | ✔          | ✔       | ✔    | ✔     | ✔            |

Please note that `RoamingFolder` and `RoamingSettings` are not roamed automatically across devices, they only provide a logical separation between data that you intend to roam and that you intend to keep local.

> [!IMPORTANT]
> **Windows Packaging Requirement**: On Windows, `ApplicationData` functionality requires your app to be configured as a **Packaged** app. The default project configuration uses **Unpackaged** mode to enable better [Hot Reload](xref:Uno.Features.HotReload) support (both C# and XAML), but this will prevent `ApplicationData` from working. If you need `ApplicationData` functionality on Windows, you'll need to switch your project to Packaged mode. See the [Windows publishing documentation](xref:uno.publishing.windows.sideload.packaged.unsigned) for more details on packaging configuration.

## Storing application data

There are several folders where persistent application data can be stored:

- `LocalFolder/RoamingFolder` - general-use application files
- `TemporaryFolder` - files with limited lifetime
- `LocalCacheFolder` - cached files retrieved from external services

In the case of `TemporaryFolder` and `LocalCacheFolder` it is crucial to remember that the user or operating system may purge files stored in these locations to reclaim storage space. To store persistent files prefer the `LocalFolder` or `RoamingFolder`.

The following example shows how you can create a file in `LocalFolder` and then read the contents back:

```csharp
StorageFolder folder = ApplicationData.Current.LocalFolder;

// Create a file in the root of LocalFolder.
StorageFile file = await folder.CreateFileAsync("file.txt", CreationCollisionOption.ReplaceExisting);

// Write text in the newly created file.
await FileIO.WriteTextAsync(file, "Hello, Uno Platform!");

// Read the text from file.
string text = await FileIO.ReadTextAsync(file);
```

## Storing settings

The `LocalSettings` and `RoamingSettings` properties provide access to simple key-value containers that allow storage of lightweight user and application preferences. The values stored in settings should be simple serializable types. To store more complex data structures, it is preferred to serialize them first into a string (for example using a JSON serializer).

```csharp
ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;

// Save a setting.
localSettings.Values["name"] = "Martin";

// Read a setting.
string value = (string)localSettings.Values["name"];
```

### Settings containers

Settings can be grouped in containers, which can be nested. A container has its own settings and its own child containers, so the same key can be used in several containers:

```csharp
ApplicationDataContainer localSettings = ApplicationData.Current.LocalSettings;

// Create the container, or open it when it already exists.
ApplicationDataContainer account = localSettings.CreateContainer("Account", ApplicationDataCreateDisposition.Always);
account.Values["name"] = "Martin";

// Enumerate the child containers.
foreach (var (name, container) in localSettings.Containers)
{
    Console.WriteLine($"{name}: {container.Values.Count} settings");
}

// Delete the container, its child containers and all their settings.
localSettings.DeleteContainer("Account");
```

`ApplicationDataCreateDisposition.Existing` opens a container only when it already exists, and throws otherwise. `Values.Clear()` removes the settings of one container and keeps its child containers.

A container name can be up to 255 characters long and cannot be empty, as on Windows.

Once a container is deleted, the `ApplicationDataContainer` objects that referred to it or to its child containers can no longer be used, even if a container with the same name is created again. Get a new object from `CreateContainer` or `Containers`.

Every container is stored separately and loaded the first time it is used. Grouping settings in containers therefore keeps reading, enumerating and saving a group independent of how many settings the app stores overall.

### Application data version

`ApplicationData.Current.Version` and `SetVersionAsync` let you upgrade stored data when a new version of your app changes its format:

```csharp
if (ApplicationData.Current.Version < 2)
{
    await ApplicationData.Current.SetVersionAsync(2, request =>
    {
        // Convert the data from request.CurrentVersion to request.DesiredVersion.
    });
}
```

The new version is stored only after the handler completes. If the app stops while the handler is running, the version is unchanged and the upgrade runs again on the next launch. The handler can take a deferral with `request.GetDeferral()` to complete asynchronously.

### Differences from Windows

- Keys and container names are case-sensitive. Windows ignores their case.
- A container name cannot contain a backslash. Windows reads it as a separator and creates a container for each part.
- A backslash in a setting key is part of the key. Windows reads it as a container path, so `Values["a\b"]` stores the setting `b` in the container `a`.
- `MapChanged` is raised with the change and the key when a setting is added, changed or removed. Windows raises it without arguments.
- A setting whose stored value cannot be read back keeps its key and reads as `null`.
- Windows rejects a setting name of 255 characters or more, and limits a setting to 8 KB, a composite value to 64 KB, and containers to 32 levels. Uno Platform does not apply these limits, but the stores of some platforms have limits of their own, described below. Stay within the Windows limits if your app also runs on Windows.
- Reading a setting from a container that another running instance of the app has deleted returns nothing rather than failing. Writing to it fails as on Windows.

## Initialization considerations

`ApplicationData` APIs cannot be used before the `App` instance is constructed (i.e., before the instance constructor runs). It is possible to start using them in the `App` constructor, or the Application.OnLaunched method.

## Data location on Skia Desktop

In the case of Skia Desktop targets, the data are stored in application- and user-specific locations on the hard drive. The default path to the various folders depends on the runtime operating system.

### Windows

- `LocalFolder` - `C:\Users\UserName>\AppData\Local\<Publisher>\<ApplicationName>\LocalState`
- `RoamingFolder` - `C:\Users\<UserName>\AppData\Local\<Publisher>\<ApplicationName>\RoamingState`
- `LocalCacheFolder` - `C:\Users\<UserName>\AppData\Local\<Publisher>\<ApplicationName>\LocalCache`
- `TemporaryFolder` - `C:\Users\<UserName>\AppData\Local\Temp\<Publisher>\<ApplicationName>\TempState`
- `LocalSettings` - `C:\Users\<UserName>\AppData\Local\<Publisher>\<ApplicationName>\Settings\Local.dat`
- `RoamingSettings` - `C:\Users\<UserName>\AppData\Local\<Publisher>\<ApplicationName>\Settings\Roaming.dat`
- Settings containers - one file per container in `Settings\Local.containers` and `Settings\Roaming.containers`

### Unix-based systems

- `LocalFolder` - `/home/<UserName>/.local/share/<Publisher>/<ApplicationName>/LocalState`
- `RoamingFolder` - `/home/<UserName>/.local/share/<Publisher>/<ApplicationName>/RoamingState`
- `TemporaryFolder` - `/tmp/<Publisher>/<ApplicationName>/TempState`
- `LocalCache` - `/home/<UserName>/.cache/<Publisher>/<ApplicationName>/LocalCache`
- `LocalSettings` - `/home/<UserName>/.local/share/<Publisher>/<ApplicationName>/Settings/Local.dat`
- `RoamingSettings` - `/home/<UserName>/.local/share/<Publisher>/<ApplicationName>/Settings/Roaming.dat`
- Settings containers - one file per container in `Settings/Local.containers` and `Settings/Roaming.containers`

Where `<UserName>` is the name of the currently logged-in user and `<Publisher>` and `<ApplicationName>` are values coming from the `<Identity>` node of the `Package.appxmanifest` (note that the publisher value is prefixed by `CN=` in the manifest, but this is excluded from the folder name).

The default paths above can be overridden using the following feature flags:

- `WinRTFeatureConfiguration.ApplicationData.TemporaryFolderPathOverride` - affects `TemporaryFolder` location
- `WinRTFeatureConfiguration.ApplicationData.LocalCacheFolderPathOverride` - affects `LocalCacheFolder` location
- `WinRTFeatureConfiguration.ApplicationData.ApplicationDataPathOverride` - affects `LocalFolder`, `RoamingFolder`, `LocalCacheFolder`, `LocalSettings` and `RoamingSettings`

These properties need to be set before the application is initialized. The best place for this is `Program.cs`, before the `UnoPlatformHostBuilder` instance is created.

If you intend to support both Windows and Unix-based systems for the Desktop target, make the path conditional utilizing `RuntimeInformation.IsOSPlatform(OSPlatform.Windows)`.

### Settings files

A change to a setting is saved before the call returns. The file is replaced as a whole, so a crash or a power loss leaves either the previous settings or the new ones, never a partly written file. Several instances of the same app can share the settings: each one sees the changes of the others.

Saving rewrites the file of the container that changed, so it takes longer as that container grows. Group settings in [containers](#settings-containers) when your app stores thousands of them.

## Settings storage on Android

On Android, `LocalSettings` and `RoamingSettings` are backed by a dedicated `SharedPreferences` file named `UnoApplicationData`. Both share this single backing store. Every settings container has a preferences file of its own, named `UnoApplicationData.<id>`.

Only the settings stored through `ApplicationData` are in these files. The app's default `SharedPreferences` file, which AndroidX preference screens and other libraries use, is never enumerated by `Values.Keys` nor emptied by `Values.Clear()`.

If you need to access the stored values from native code, open the preferences file explicitly:

```csharp
var preferences = context.GetSharedPreferences("UnoApplicationData", FileCreationMode.Private);
```

A change to a setting is committed to disk before the call returns.

Android's Auto Backup includes these files by default. If your app declares its own backup rules (`android:fullBackupContent` or `android:dataExtractionRules`) or a `SharedPreferencesBackupHelper` that names the default preferences file, add the `UnoApplicationData` files to them to keep the settings in backups.

> [!NOTE]
> Up to Uno Platform 7.1, settings were stored in the app's default `SharedPreferences` file (`<package-name>_preferences`). The first time the app reads or writes a setting after it is updated, the values those versions wrote are moved to the `UnoApplicationData` file automatically, and the app needs no change. Anything else in the default file stays where it is. The move is one-way: a build of your app that uses Uno Platform 7.1 or earlier no longer finds the values, and neither does native code that reads them from the default file.

## Settings storage on WebAssembly

On WebAssembly, settings are stored in the browser's `localStorage`, under keys that start with `UnoApplicationDataContainer_`. Browsers limit `localStorage` to about 5 MB per origin, shared by all the settings and anything else the page stores there. A setting that does not fit is not stored, and an error is logged.

## Settings storage on iOS and tvOS

On iOS and tvOS, `LocalSettings` and `RoamingSettings` are backed by a dedicated `NSUserDefaults` suite named `UnoApplicationData`, persisted as `Library/Preferences/UnoApplicationData.plist` inside the application sandbox. Both settings containers share this single backing store.

Every settings container has a suite of its own, named `UnoApplicationData.<id>`.

`NSUserDefaults` is meant for small amounts of data: iOS refuses to store a suite of 4 MB or more, and tvOS terminates an app whose suite grows past 1 MB. Group settings in [containers](#settings-containers) to stay well below these limits.

Only the keys stored in that suite are visible through `ApplicationData`. The keys the OS and Apple frameworks keep in `NSUserDefaults.StandardUserDefaults`, and any your own native code writes there, are never enumerated by `Values.Keys` nor removed by `Values.Clear()`.

If you need to access the stored values from native or interop code, open the suite explicitly:

```csharp
var unoDefaults = new NSUserDefaults("UnoApplicationData", NSUserDefaultsType.SuiteName);
```

### Privacy manifest

`NSUserDefaults` is one of Apple's [required reason APIs](https://developer.apple.com/documentation/bundleresources/describing-use-of-required-reason-api), so an app that uses `LocalSettings` or `RoamingSettings` on iOS or tvOS must declare it in its [privacy manifest](xref:Uno.Features.Uno.Sdk#apple-privacy-manifest-support). Otherwise, App Store Connect rejects the upload. Make sure `Platforms/iOS/PrivacyInfo.xcprivacy` declares it inside the `NSPrivacyAccessedAPITypes` array of the manifest's root dictionary:

```xml
<dict>
    <key>NSPrivacyAccessedAPIType</key>
    <string>NSPrivacyAccessedAPICategoryUserDefaults</string>
    <key>NSPrivacyAccessedAPITypeReasons</key>
    <array>
        <string>CA92.1</string>
    </array>
</dict>
```

The `CA92.1` reason covers reading and writing data that only the app itself can access, which matches the `UnoApplicationData` suite.

> [!NOTE]
> Before Uno Platform 7.0, settings were stored directly in `NSUserDefaults.StandardUserDefaults`. Values written by those versions stay there, and remain invisible to `ApplicationData`, until the app explicitly migrates them. See the [Uno Platform 7.0 migration guide](xref:Uno.Development.MigratingToUno7.AppStartup#application-settings-on-ios-and-tvos) for details.
