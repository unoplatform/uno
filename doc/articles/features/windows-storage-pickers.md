---
uid: Uno.Features.WSPickers
---

# File and Folder Pickers

> [!TIP]
> This article covers Uno-specific information for the `Windows.Storage.Pickers` namespace. For a full description of the feature and instructions on using it, see [Windows.Storage.Pickers Namespace](https://learn.microsoft.com/uwp/api/windows.storage.pickers).

* The `Windows.Storage.Pickers` namespace provides classes that allow the user to pick a folder or a file on the local file system so that the application can work with it.

![Android JumpList sample](../Assets/features/filepickers/fileopenpicker.png)

The following table shows which file picker experiences are available across Uno Platform targets. For detailed information, see the next sections.

## Legend

* ✔  Supported
* 💬 Partially supported (see below for more details)
* ✖ Not supported

| Picker         | Windows App SDK   | WebAssembly | Android | iOS    | Desktop |
|----------------|-------|-------------|---------|--------|-------|
| FileOpenPicker | ✔    | ✔ (1)       | ✔      | ✔      | ✔    |
| FileSavePicker | ✔    | ✔ (1)       | ✔      | ✔ (2)  | ✔    |
| FolderPicker   | ✔    | ✔           | ✔      | ✔      | ✔    |

*(1) - Multiple implementations supported - see WebAssembly section below*\
*(2) - See iOS section below*

On some platforms, you can further customize the file-picking experience by utilizing additional properties:

| Feature                 | Windows App SDK  | WebAssembly | Android | iOS   | Desktop |
|-------------------------|------|-------------|---------|-------|-----|
| SuggestedFileName       | ✔   | ✔           | ✔      | ✔     | ✔ |
| SuggestedStartLocation  | ✔   | ✔ (1)       | 💬 (4) | ✔ (3) | ✔ |
| SettingsIdentifier      | ✔   | ✔ (1)       | ✔      | ✖     | ✔ |
| SetMultipleFilesLimit   | ✖   | ✖           | ✖      | ✔     | ✖ |

*(1) - Only for the native file pickers - see WebAssembly section below*\
*(3) - For FileOpenPicker, PicturesLibrary and VideosLibrary open the Photos picker - see iOS section below*\
*(4) - See Android section below*

On platforms where the additional features are not supported yet, setting them will not have any effect.

## Uno.WinUI-specific Initialization

If you are using Uno.WinUI (Windows App SDK-based form of Uno Platform), you need to make sure the pickers are initialized for the current window, otherwise the code would fail on Windows. This is done using `WinRT.Interop` and it is required for all file and folder pickers. For example, in the case of `FileOpenPicker`:

```csharp
var picker = new FileOpenPicker();

// ...

// Get the current window's HWND by passing a Window object
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
// Associate the HWND with the file picker
WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

await picker.PickSingleFileAsync();
```

To get the `Window` instance in single-window apps, it is easiest to create an `internal static MainWindow` property in the `App.cs` or `App.xaml.cs` file, initialize it in `OnLaunched`, and then use it for this purpose:

```csharp
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
```

The latest Uno Platform app templates already contain such a `MainWindow` property, so you can use it out of the box.

## Examples

### FolderPicker

```csharp
var folderPicker = new FolderPicker();
folderPicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
folderPicker.FileTypeFilter.Add("*");

// For Uno.WinUI-based apps
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);

StorageFolder pickedFolder = await folderPicker.PickSingleFolderAsync();
if (pickedFolder != null)
{
    // Folder was picked you can now use it
    var files = await pickedFolder.GetFilesAsync();
}
else
{
    // No folder was picked or the dialog was cancelled.
}
```

> [!NOTE]
> While the `SuggestedStartLocation` has currently no effect in Uno Platform targets, and `FileTypeFilter` has no effect for `FolderPicker`, they both must be set, otherwise the dialog crashes on WinUI.

### FileOpenPicker

#### Picking a single file

```csharp
var fileOpenPicker = new FileOpenPicker();
fileOpenPicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
fileOpenPicker.FileTypeFilter.Add(".txt");
fileOpenPicker.FileTypeFilter.Add(".csv");

// For Uno.WinUI-based apps
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
WinRT.Interop.InitializeWithWindow.Initialize(fileOpenPicker, hwnd);

StorageFile pickedFile = await fileOpenPicker.PickSingleFileAsync();
if (pickedFile != null)
{
    // File was picked, you can now use it
    var text = await FileIO.ReadTextAsync(pickedFile);
}
else
{
    // No file was picked or the dialog was cancelled.
}
```

> [!NOTE]
> While the `SuggestedStartLocation` has currently no effect on Uno Platform targets, it must be set, otherwise, the dialog crashes on WinUI. `FileTypes` must include at least one item. You can add extensions in the format `.extension`, with the exception of `*` (asterisk), which allows picking any type of file.

#### Picking multiple files

```csharp
var fileOpenPicker = new FileOpenPicker();
fileOpenPicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
fileOpenPicker.FileTypeFilter.Add(".jpg");
fileOpenPicker.FileTypeFilter.Add(".png");

// For Uno.WinUI-based apps
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
WinRT.Interop.InitializeWithWindow.Initialize(fileOpenPicker, hwnd);

var pickedFiles = await fileOpenPicker.PickMultipleFilesAsync();
if (pickedFiles.Count > 0)
{
    // At least one file was picked, you can use them
    foreach (var file in pickedFiles)
    {
        global::System.Diagnostics.Debug(file.Name);
    }
}
else
{
    // No file was picked or the dialog was cancelled.
}
```

> [!IMPORTANT]
> On Uno Platform Targets, the `Path` information found on the `StorageFile` object returned from either the `PickMultipleFilesAsync()` or `PickSingleFileAsync()` method cannot be used with Windows File System APIs. This means that, for example, this `Path` cannot be used to initialize a `FileInfo` object.
> If you need to access file size, use the `GetBasicProperties()` or `GetBasicPropertiesAsync()` methods. Both methods provide access to the `Size` and the `DateModified.` For the file extension, use the `FileType` property.

##### Accessing information about the File

```csharp
var fileOpenPicker = new FileOpenPicker();
...

var pickedFile = await fileOpenPicker.PickSingleFileAsync();

if (pickedFile != null)
{
    var extension = pickedFile.FileType;

    var properties = await pickedFile.GetBasicPropertiesAsync();    
    var size = properties.Size;
}
```

> [!NOTE]
> On iOS, when making multiple selections, you can limit the number of items selected by calling the `SetMultipleFilesLimit()` method and specifying the maximum number of items.
>

##### Limiting the number of items

```csharp
var fileOpenPicker = new FileOpenPicker();
fileOpenPicker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
fileOpenPicker.FileTypeFilter.Add(".jpg");
fileOpenPicker.FileTypeFilter.Add(".png");
//The user will be able to pick up to three files.
fileOpenPicker.SetMultipleFilesLimit(3);

var pickedFiles = await fileOpenPicker.PickMultipleFilesAsync();
...
```

> [!NOTE]
> `SuggestedStartLocation` should be set to prevent crashes on WinUI. `FileTypes` must include at least one item. You can add extensions in the format `.extension`, with the exception of `*` (asterisk), which allows picking any type of file.
>
> [!NOTE]
> On iOS, with `SuggestedStartLocation` set to `PicturesLibrary` or `VideosLibrary`, picking one file or several opens the Photos picker. See [Photos and videos](#photos-and-videos) in the iOS section below.

### FileSavePicker

```csharp
var fileSavePicker = new FileSavePicker();
fileSavePicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
fileSavePicker.SuggestedFileName = "myfile.txt";
fileSavePicker.FileTypeChoices.Add("Plain Text", new List<string>() { ".txt", ".text" });

// For Uno.WinUI-based apps
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
WinRT.Interop.InitializeWithWindow.Initialize(fileSavePicker, hwnd);

StorageFile saveFile = await fileSavePicker.PickSaveFileAsync();
if (saveFile != null)
{
    CachedFileManager.DeferUpdates(saveFile);

    // Save file was picked, you can now write in it
    await FileIO.WriteTextAsync(saveFile, "Hello, world!");

    await CachedFileManager.CompleteUpdatesAsync(saveFile);
}
else
{
    // No file was picked or the dialog was cancelled.
}
```

> [!NOTE]
> The `CachedFileManager` only affects Windows, WebAssembly and iOS. For more information, see the [WebAssembly](#webassembly) and [iOS](#ios) sections below.
>
> [!NOTE]
> While the `SuggestedStartLocation` has no effect, it must be set for WinUI. You must declare at least one item for `FileTypeChoices`. Each has a description and one or more extensions.

### Staged files

With the WebAssembly download picker (unless `SuggestedSaveFile` is set: it then returns that file) and on iOS in the `ExportOnComplete` mode (see [iOS](#ios)), the file that `PickSaveFileAsync` returns is a staged file, kept in the browser's memory or in the app's temporary directory. Its `Provider.Id` is `wasmdownloadpicker` on WebAssembly and `iosexportpicker` on iOS. `CachedFileManager.CompleteUpdatesAsync` saves it: on WebAssembly, the browser downloads it as its settings say; on iOS, the export sheet saves a copy where the user picks. Once it's saved, its content is released:

* On WebAssembly, the download takes the content over. Reading the file, or completing it again without writing it again, then throws, and writing to it starts a new, empty file.
* On iOS, the file and its folder are deleted before `CompleteUpdatesAsync` returns `Complete`. Completing it again then returns `Failed`, and opening it throws.

On iOS, a file that wasn't saved stays, as the only copy of its content, so that `CompleteUpdatesAsync` can be called again: after `Incomplete`, after a cancellation and after an exception. `DeleteAsync` deletes it sooner, and the files that a run leaves are deleted the first time the next run calls `PickSaveFileAsync`. A file that has content but was never passed to `CompleteUpdatesAsync` is then logged as a warning, since it was never saved. On WebAssembly, `DeleteAsync` releases content that wasn't downloaded.

On the other platforms, on iOS in the default mode, and with the File System Access API on WebAssembly, the file is the one the user picked, so deleting it deletes the user's file.

## Picker configuration

File pickers have various configuration options that customize the experience. For a full list of properties, see the [WinUI documentation](https://learn.microsoft.com/uwp/api/windows.storage.pickers.fileopenpicker). Not all options are supported on all target platforms, in which case these are ignored.

To set which file type extensions you want to allow, use the `FileTypeFilter` property on `FileOpenPicker` and `FolderPicker`, and the `FileTypeChoices` property on `FileSavePicker`. Extensions must be in the format ".xyz" (starting with a dot). For `FileOpenPicker` and `FolderPicker`, you can also include a "*" (star) entry, which represents the fact that any file extension is allowed.

Some systems use `MIME` types to specify the file type. Uno includes a list of common predefined mappings. For more information, see [Common MIME types in MDN docs](https://developer.mozilla.org/docs/Web/HTTP/Basics_of_HTTP/MIME_types/Common_types). If a MIME type you require is missing, you can provide it by adding it to the `Uno.WinRTFeatureConfiguration.FileTypes.FileTypeToMimeMapping` dictionary:

```csharp
Uno.WinRTFeatureConfiguration.FileTypes.FileTypeToMimeMapping.Add(".myextension", "some/mimetype");
```

For iOS and macOS, `UTType` is utilized for the same purpose. Here you can provide a custom mapping using `Uno.WinRTFeatureConfiguration.FileTypes.FileTypeToUTTypeMapping` dictionary:

```csharp
Uno.WinRTFeatureConfiguration.FileTypes.FileTypeToUTTypeMapping.Add(".myextension", "my.custom.UTType");
```

Custom Uniform Type Identifiers must be declared in the `info.plist` of your iOS and macOS applications. See a full example of this in [Uniform Type Identifiers Overview from Apple documentation](https://developer.apple.com/library/archive/documentation/FileManagement/Conceptual/understanding_utis/understand_utis_declare/understand_utis_declare.html).

## WebAssembly

There are two implementations of file pickers available in WebAssembly - **File System Access API pickers** and **download/upload pickers**.

### File System Access API pickers

The most powerful picker implementation on WebAssembly uses the <a href="https://wicg.github.io/file-system-access/" target="_blank">**File System Access API**</a>. This is not yet widely implemented across all browsers. See the following support tables for each picker:

* [`FolderPicker`](https://caniuse.com/?search=showDirectoryPicker)
* [`FileOpenPicker`](https://caniuse.com/?search=showOpenFilePicker)
* [`FileSavePicker`](https://caniuse.com/?search=showSaveFilePicker)

`FolderPicker` is only supported for these types of pickers.

File System Access API pickers allow direct access to the picked files and folders. This means that any modifications the user does to the files are persisted on the target file system.

However, writing to the target file system is limited, so when a write-stream is opened for a file, Uno Platform creates a copy of the file in temporary storage, and your changes are applied to this temporary file instead. When your file stream is then flushed, closed, or disposed of, the changes are written to the source file, and the temporary file is discarded.

### Download/upload pickers

In case the **File System Access API** is not available in the browser, Uno Platform also offers a fallback to "download" and "upload" experiences.

For the upload picker, the browser triggers a file picker dialog and Uno Platform then copies the selected files into temporary storage of the app. The `StorageFile` instance you receive is private for your application and the changes are not reflected in the original file. To save the changes, you need to trigger the "download picker".

For the download picker, the experience requires the use of [`CachedFileManager`](https://learn.microsoft.com/uwp/api/Windows.Storage.CachedFileManager). Triggering `PickSaveFileAsync` does not actually show the download picker to the user. Instead, only a temporary file is created to allow you to write any content. Afterward, calling `CompleteUpdatesAsync` opens the download dialog, which allows the user to save the file. Triggering the download releases the temporary file's content; see [Staged files](#staged-files).

The `CachedFileManager` class works transparently with both the **Download picker** and the **File System Access API**, which means you can write a single snippet of code that handles both scenarios correctly:

```csharp
var savePicker = new FileSavePicker():
savePicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
savePicker.FileTypeChoices.Add("Text file", new List<string>() { ".txt" });
savePicker.SuggestedFileName = "New Document";

// For Uno.WinUI-based apps
var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
WinRT.Interop.InitializeWithWindow.Initialize(savePicker, hwnd);

// For download picker, no dialog is actually triggered here
// and a temporary file is returned immediately.
// For File System Access API, this triggers the picker to allow
// user to select a local file.
var file = await savePicker.PickSaveFileAsync();

CachedFileManager.DeferUpdates(file);

// Write some content to the file
await FileIO.WriteTextAsync(file, "Hello, world!");

// For download picker this starts the download process of the browser
// and triggers the save dialog for the user.
// For File System Access API, this is a no-op and immediately
// completes.
await CachedFileManager.CompleteUpdatesAsync(file);
```

<a name="checking-whether-file-system-access-api-is-supported"></a>

### Checking whether the pickers are supported

The WASM specific `Uno.Storage.Pickers.FileSystemAccessApiInformation` API reports which pickers can be used in the current browser under the current `WasmConfiguration` (see [Choosing supported type of pickers](#choosing-supported-type-of-pickers)):

* `IsOpenPickerSupported` - `FileOpenPicker` can pick files, with the File System Access API or the upload picker.
* `IsSavePickerSupported` - `FileSavePicker` can pick a file, with the File System Access API or the download picker.
* `AreFilePickersSupported` - both `FileOpenPicker` and `FileSavePicker` can pick files.
* `IsNativeOpenPickerSupported` - the browser has the File System Access API file open picker.
* `IsNativeSavePickerSupported` - the browser has the File System Access API file save picker.
* `IsFolderPickerSupported` - the browser has the File System Access API folder picker. `FolderPicker` has no other implementation, so unlike the file picker checks above, this one is about the File System Access API.

The download and upload pickers don't need the File System Access API, so with a configuration that includes them, `IsOpenPickerSupported` and `IsSavePickerSupported` are `true` in browsers without it. A picker that is not supported throws `NotSupportedException`.

`IsNativeOpenPickerSupported` and `IsNativeSavePickerSupported` don't depend on `WasmConfiguration`. Use them to decide what to offer before picking: a file from the File System Access API save picker can be written again in place, while each `CompleteUpdatesAsync` of a download picker file starts a new download. With the default `FileSystemAccessApiWithFallback` configuration, `FileSavePicker` uses the download picker when `IsNativeSavePickerSupported` is `false`, so offer only **Save As** then. With `DownloadUpload`, saving always uses the download picker.

```csharp
#if __WASM__
if (FileSystemAccessApiInformation.IsOpenPickerSupported)
{
    // FileOpenPicker can pick files.
}

if (FileSystemAccessApiInformation.IsSavePickerSupported)
{
    // FileSavePicker can pick a file.
}

if (FileSystemAccessApiInformation.AreFilePickersSupported)
{
    // Both FileOpenPicker and FileSavePicker can pick files.
}

if (!FileSystemAccessApiInformation.IsNativeSavePickerSupported)
{
    // Saved files are downloaded, offer only Save As.
}

if (FileSystemAccessApiInformation.IsFolderPickerSupported)
{
    // File System Access API folder picker is available.
}
#endif
```

Whether a picked file comes from the File System Access API or from the download/upload pickers is given by its provider, see [Checking the source of opened file](#checking-the-source-of-opened-file).

### Checking the source of opened file

To know how the file needs to be handled, you need to check the type of storage provider it comes from. To do this, access the `Provider` property of the file:

```csharp
if (file.Provider.Id == "jsfileaccessapi")
{
    // File was picked using File System Access pickers.
}

if (file.Provider.Id == "computer")
{
    // File is a temporary file created using Upload picker.
}

if (file.Provider.Id == "wasmdownloadpicker")
{
    // File was created by the Download picker.
}
```

The local files have a provider ID of `computer`, which matches the WinUI behavior. `jsfileaccessapi` is used for files coming from the File System Access API, and `wasmdownloadpicker` for files from the download picker.

### Choosing supported type of pickers

By default, Uno Platform attempts to use File System Access API and falls back to download/upload pickers if not available. To control this behavior, you can use `WinRTFeatureConfiguration`:

```csharp
#if __WASM__
Uno.WinRTFeatureConfiguration.Storage.Pickers.WasmConfiguration =
    WasmPickerConfiguration.FileSystemAccessApiWithFallback;
#endif
```

The allowed values for the configuration are:

* `FileSystemAccessApiWithFallback` - defaults to File System Access API, but falls back to download/upload pickers if not available
* `FileSystemAccessApi` - uses File System Access API only. If not available, pickers will throw `NotSupportedException`
* `DownloadUpload` - uses download/upload pickers only.

### Security considerations

Browsers generally treat file opening/saving operations as sensitive operations, and the following message may appear when using this APIs:

```output
SecurityError: Failed to execute 'showSaveFilePicker' on 'Window': Must be handling a user gesture to show a file picker.
```

This generally means that the Uno file picking APIs have been invoked without explicit user interaction or have been rescheduled from the original user interaction callback (e.g., using `DispatcherQueue.TryRun()` inside a `Button.Click` handler to open a picker).

## Android

Files picked from file pickers on Android are provided by the *Storage Access Framework API*. Due to its limitations, it is not possible to write to existing file in-place. Instead, Uno Platform creates a copy of the file in temporary storage and your changes are applied to this temporary file instead. When your file stream is then flushed, closed, or disposed of, the changes are written to the source file, and the temporary file is discarded.

The `SuggestedStartLocation` property has no effect on certain Android devices, and the file picker will always open in the root directory of the internal storage. When using VideosLibrary or PicturesLibrary locations, the file picker will open the picture library with the image picker controller. Still, for those devices that do not support it, it will open the root directory of the internal storage and suggest all the applications that can handle file types.

The `FileSavePicker` API, which uses `ACTION_CREATE_DOCUMENT` on Android, has various limitations. To allow for the best possible compatibility across different Android versions, you should always add your file type extension to `FileTypeChoices`, and, if possible, provide only one such file type. In addition, if the `SuggestedFileName` or the user-typed file name matches an existing file, the resulting file will be renamed with `(1)` in the name, e.g., `test.txt` will become `test (1).txt` and the existing file will not be overwritten. However, if the user explicitly taps an existing file in the file browser, the system will show a dialog allowing the app to overwrite the existing file. This inconsistent behavior is caused by Android itself, so there is, unfortunately, no way to work around it from our side. See [this issue](https://issuetracker.google.com/issues/37136466) for more information.

If you want to have further influence on the pickers and, for example, create permanent access to the file for the `FileOpenPicker` (flag with GrantPersistableUriPermission), you can do this with the `FilePickerHelper`. The `FolderPicker` can be extended analogue, the `FolderPickerHelper` is available for this purpose.

```csharp
FileOpenPicker fileOpenPicker = new FileOpenPicker
{
    SuggestedStartLocation = PickerLocationId.ComputerFolder
};

#if __ANDROID__
FilePickerHelper.RegisterOnBeforeStartActivity(fileOpenPicker, (intent) =>
{
    // your code... for example
    intent.AddFlags(Android.Content.ActivityFlags.GrantPersistableUriPermission);
});
#endif

var result = await fileOpenPicker.PickSingleFileAsync();
```

## iOS

When no [custom save picker](#custom-save-picker) is registered, `FileSavePicker` uses the system's save sheet, where the user picks a place in Files (such as On My iPhone or iCloud Drive). When the user saves under a new name, `PickSaveFileAsync` creates an empty file at the place they picked and returns it, as on Windows.

> [!WARNING]
> When the user picks **Replace** for an existing file, that file is replaced by the empty file as soon as they save in the sheet, before the app writes anything. If the app then doesn't write it, the user's earlier content is gone from that place. On Windows, the picked file keeps its content until the app writes it. On iOS, the earlier content isn't there for the app to read either. iOS may keep the replaced file in Recently Deleted in Files, as it did on iOS 17.6.1 and 26.5, but don't rely on it.

* `PickSaveFileAsync` shows the sheet. When the user saves, the sheet moves an empty file to the place they picked, and `PickSaveFileAsync` returns that file. It returns `null` when the user closes the sheet without saving. Its `Provider.Id` is `iossecurityscoped`, as for files from `FileOpenPicker`.
* The sheet's button is **Move** on iOS 17 and **Save** on iOS 26.5 and 27.0, and the user can change the name in it. The returned file is the one at the picked place: its name can differ from the suggested one, for example when the system keeps both files. Accented letters in `Name` and `Path` can come back in decomposed Unicode form (NFD), so compare names after `string.Normalize()`.
* The app can write the file at any time and as often as it needs, also to save it again later, through `OpenStreamForWriteAsync`, `FileIO`, or `System.IO` on its `Path`. `OpenTransactedWriteAsync` isn't supported, as for other files that pickers return on iOS. On iOS 17.6.1, after the user removed the file's download in Files, overwriting it failed with "File exists" until the file was picked again, while reading it still worked.
* The file keeps access to its place until it is deleted or collected. Keep a reference to the `StorageFile` while you use its `Path`: once the `StorageFile` is collected, writes through the path can be refused. A stream that is already open keeps working.
* `CachedFileManager.CompleteUpdatesAsync` tells the file provider that the file changed, and returns `FileUpdateStatus.Complete`. It returns `Failed` when the file no longer exists, for example after the user deleted it in Files, or when the file provider can't be told.
* `DeleteAsync` deletes the user's file.
* If the app never writes the file, the user finds an empty file at the place they picked.
* The file's name is the name of `SuggestedSaveFile` if it is set, else `SuggestedFileName`, else a new GUID. `/`, `:` and control characters in it become `_`, whitespace and dots around it are removed, and it is kept within 251 bytes, so that the staged mode's transacted writes can add `.tmp` for their temporary file (see [Saving when the content is ready](#saving-when-the-content-is-ready)). Unless the name already ends with one of the `FileTypeChoices` extensions, the first one is added. Extensions with `/`, `\`, `:`, a control character or `..` are skipped. Without choices, the name's own extension is kept as one only if it is at most 16 bytes, including the dot, and has no whitespace.
* `SuggestedStartLocation`, `SettingsIdentifier`, `CommitButtonText` and the descriptions of the file type choices have no effect.
* Cancelling the operation that `PickSaveFileAsync` returns closes the sheet.
* UIKit can drop the sheet's presentation without notice. This happens when another presentation asked for before it is still appearing (such as a document picker or the share sheet, which wait seconds for their service), or when the controller it is presented from is dismissed before it appears. `PickSaveFileAsync` then throws an `InvalidOperationException` once the other controller has appeared or the presenter is gone.
* When the app dismisses the sheet, directly or with the controller it was presented from, the pick ends as if the user closed it. It ends about a second after the sheet is gone (longer when the file was already moved, see below), so that a save the user just finished can still come in.
* When the user closes the sheet, or the pick is cancelled, nothing is left behind.
* If the sheet has already moved the file when the pick ends without it, because the system reported a cancel after saving or the operation was cancelled just as the user saved, `PickSaveFileAsync` returns `null` or is cancelled as usual, and logs a warning. An empty file is then at the place the user picked, and may have replaced an existing file.
* When the sheet is gone after moving the file but the system hasn't reported it yet, `PickSaveFileAsync` waits up to 30 seconds for it.

`FileSavePicker` doesn't keep access to the file across launches of the app.

The [FileSavePicker example](#filesavepicker) above works as is.

### Saving when the content is ready

An app that would rather show the sheet once its content is written, such as an export that takes a while, can set `Uno.WinRTFeatureConfiguration.Storage.Pickers.IosFileSavePickerMode` to `IosFileSavePickerMode.ExportOnComplete`, for example in the `App` constructor:

```csharp
#if __IOS__
Uno.WinRTFeatureConfiguration.Storage.Pickers.IosFileSavePickerMode = Uno.IosFileSavePickerMode.ExportOnComplete;
#endif
```

In this mode, `PickSaveFileAsync` shows nothing and returns a staged file (see [Staged files](#staged-files)). `CachedFileManager.CompleteUpdatesAsync` then shows the sheet, which saves a copy of it.

> [!IMPORTANT]
> In the `ExportOnComplete` mode, the app writes a copy in its temporary directory, not the user's file. Writing to the file after `CompleteUpdatesAsync` returned `Complete` doesn't change the saved copy, and saving again means picking a place again. A file that isn't passed to `CompleteUpdatesAsync` is never saved.

* `PickSaveFileAsync` never returns `null`. Only the `StorageFile` it returns, also after it is renamed or moved, presents the sheet: a `StorageFile` for the same path from `GetFileFromPathAsync` is a plain local file, for which `CompleteUpdatesAsync` returns `Complete` without saving anything. The file's name is chosen as in the default mode.
* `CompleteUpdatesAsync` saves the file as it is on disk when the user saves it (data still buffered in an open stream isn't included). It returns:
  * `FileUpdateStatus.Complete` when the user saved the file. The saved copy's name can differ from the file's: the user can change it in the sheet, and when they keep an existing file of the same name, the system adds a number to it.
  * `FileUpdateStatus.Incomplete` when the user closed the sheet without saving the file, or when the app dismissed the sheet, directly or with the controller it was presented from. UIKit doesn't tell the picker about such a dismissal, so `Incomplete` is then returned about a second after the sheet is gone, so that a save the user just finished can still come in.
  * `FileUpdateStatus.Failed` when the file no longer exists when `CompleteUpdatesAsync` is called, for example after a save or `DeleteAsync`.
* Cancelling the operation that `CompleteUpdatesAsync` returns closes the sheet. When UIKit drops the sheet's presentation, as described above, `CompleteUpdatesAsync` throws an `InvalidOperationException`, and the file can be completed again.
* Once the user saved the file, it is deleted with its folder before `CompleteUpdatesAsync` returns `Complete`, as the WebAssembly download picker releases its file's content (a failure to delete it is logged, and the result stays `Complete`). After anything else, the file stays, and calling `CompleteUpdatesAsync` again presents the sheet again. `DeleteAsync` deletes the file and its folder sooner. Files that are left are deleted at the app's next run, the first time it calls `PickSaveFileAsync`.

### Custom save picker

An app can provide its own implementation, for example, using a combination of a `FolderPicker` and `ContentDialog`. A registered implementation is used instead of the save sheet, in both modes.

To provide your own custom implementation, create a class that implements the `IFileSavePickerExtension`. This class must have a `public` constructor with an `object` parameter. This will actually be an instance of `FileSavePicker` when invoked later. Then implement the `PickSaveFileAsync` method:

```csharp
#if __IOS__
namespace Custom.Pickers
{
    public class CustomFileSavePickerExtension : IFileSavePickerExtension
    {
        private readonly FileSavePicker _fileSavePicker;

        public CustomFileSavePickerExtension(object owner)
        {
            _fileSavePicker = (FileSavePicker)owner;
        }

        public async Task<StorageFile> PickSaveFileAsync(CancellationToken token)
        {
            // ... your own implementation
        }
    }
}
#endif
```

When done, register this extension in `App.cs` or `App.xaml.cs`:

```csharp
public App()
{
...
#if __IOS__
    ApiExtensibility.Register(
        typeof(Uno.Extensions.Storage.Pickers.IFileSavePickerExtension),
        picker => new CustomFileSavePickerExtension(picker));
#endif
...
}
```

As this is quite complex, you can find a working implementation of a folder-based save file picker in [Uno.Samples repository](https://github.com/unoplatform/Uno.Samples/tree/master/UI/FileSavePickeriOS). You can modify and adjust this implementation as you see fit for your specific use case.

### Photos and videos

With `SuggestedStartLocation` set to `PicturesLibrary` or `VideosLibrary`, `FileOpenPicker` opens the Photos picker, for one file or several. It shows photos, videos or both, depending on the extensions in `FileTypeFilter`, but it can't hide formats the filter doesn't list, such as GIF, or HEIC (the format iPhones take photos in). When the user picks a photo or video in such a format:

* If iOS can provide it in a format the filter lists, the picker returns it in that format. For example, a HEIC photo is returned as a JPEG when the filter lists `.jpg` or `.jpeg` but not `.heic`. A Live Photo is returned as its still photo, as a JPEG when the filter allows JPEG.
* Otherwise, it is left out: `PickMultipleFilesAsync` returns the other files the user picked, and `PickSingleFileAsync` returns `null`, as when the user cancels. A warning is logged.

Videos are only returned in their own file type. iPhones record `.mov` videos, so a filter that lists `.mp4` but not `.mov` leaves them out. With `*` in the filter, every photo and video is returned.

The returned files are copies in the app's temporary folder, named after the photo or video in the photo library, with the extension of the format they're returned in, such as `IMG_0001.jpeg`. The picked items are loaded at the same time, each copied file by file rather than loaded into memory, so large videos can be picked, but copying them, and converting them, can take a while. An item that can't be loaded, such as a photo stored only in iCloud while the device is offline, is left out, and an error is logged.

Uno Platform never deletes these copies, but iOS can delete the contents of the temporary folder while the app isn't running. Copy the files you want to keep to another folder, such as `ApplicationData.Current.LocalFolder`.

## File and folder names on iOS and macOS

On iOS, a file or folder name from a picker can look the same on screen as the name typed in your app and still be a different string. For a file named `Résumé.txt`, `file.Name == "Résumé.txt"` is `false`. This is because iOS returns accented and composite characters in decomposed form, even when the name is stored composed on disk: `é` (U+00E9) comes back as `e` followed by a combining acute accent (U+0065 U+0301). Uno passes these names on as iOS reports them.

This applies to the files and folders from the pickers and to the items in a picked folder, in their `Name`, `DisplayName`, `FileType` and `Path`. It affects:

* Latin letters with accents, including Vietnamese
* Greek letters with an accent, such as `ή`
* Cyrillic `й` and `ё`
* Arabic letters such as `أ` and `آ`
* Hangul syllables
* Japanese kana with voiced marks, such as `ダ` and `パ`
* Devanagari letters such as `क़`

On macOS, the file open picker returns names as they are stored on disk, which can be in either form, and the file save picker returns the name the user typed in decomposed form. The items listed in a picked folder on macOS also keep the name as it is stored on disk. So on macOS, too, don't assume either form: the advice below applies there as well.

To handle such names:

* **Comparing, storing or sending a name:** normalize it to the composed form first, the form typed text has. Do this before you compare it with a typed or stored name, before you store it, and before you send it to another system:

  ```csharp
  var name = file.Name.Normalize(); // NormalizationForm.FormC, the composed form
  ```

* **Accessing the file:** use `Path`, and pass it back to Uno, exactly as returned. Don't normalize it.

Keep in mind:

* With `InvariantGlobalization` enabled, `string.Normalize()` returns the string unchanged. Such an app needs a normalization implementation that carries its own Unicode data, or should keep globalization enabled, which is the default for iOS apps.
* The decomposed form isn't exactly Unicode's form D: a few compatibility characters, such as the angstrom sign `Å` (U+212B), keep the form they are stored in. This doesn't matter when both names are normalized to the composed form before comparing.
* The name a file is stored under and the name a picker reports for it can be different strings, so compare names only after normalizing both.
