using System;
using System.Collections.Generic;

namespace Uno;

partial class WinRTFeatureConfiguration
{
	public static class FileTypes
	{
		/// <summary>
		/// Allows definition of custom file type MIME mappings.
		/// </summary>
		public static Dictionary<string, string> FileTypeToMimeMapping { get; } = new Dictionary<string, string>();

		/// <summary>
		/// Allows definition of custom file type UTType mappings.
		/// </summary>
		public static Dictionary<string, string> FileTypeToUTTypeMapping { get; } = new Dictionary<string, string>();
	}

	public static class Storage
	{
		public static class Pickers
		{
#if __CROSSRUNTIME__
			/// <summary>
			/// Gets or sets a value indicating whether the file pickers based on
			/// JS File System Access API are used. When set to false, or if the user's
			/// browser doesn't support the File System Access APIs, FileOpenPicker
			/// and FileSavePicker will default to "upload" and "download"
			/// based pickers.
			/// </summary>
			/// <remarks>Applies to WASM only.</remarks>
			public static WasmPickerConfiguration WasmConfiguration { get; set; } = WasmPickerConfiguration.FileSystemAccessApiWithFallback;
#endif

			/// <summary>
			/// Gets or sets how the built-in FileSavePicker saves files on iOS, when no IFileSavePickerExtension is registered.
			/// </summary>
			/// <remarks>Applies to iOS only.</remarks>
			public static IosFileSavePickerMode IosFileSavePickerMode { get; set; } = IosFileSavePickerMode.PickDestination;
		}
	}
}

/// <summary>
/// How the built-in FileSavePicker saves files on iOS.
/// </summary>
public enum IosFileSavePickerMode
{
	/// <summary>
	/// PickSaveFileAsync shows the system's save sheet and returns an empty file at the place the user picked, or null when the user
	/// cancels. The app writes it at any time, as often as needed.
	/// </summary>
	PickDestination,

	/// <summary>
	/// PickSaveFileAsync shows nothing and returns an empty file in the app's temporary directory. CachedFileManager.CompleteUpdatesAsync
	/// then shows the system's save sheet, which saves a copy of the file where the user picks.
	/// </summary>
	ExportOnComplete,
}

#if __CROSSRUNTIME__
[Flags]
public enum WasmPickerConfiguration
{
	FileSystemAccessApi = 1,
	DownloadUpload = 2,
	FileSystemAccessApiWithFallback = FileSystemAccessApi | DownloadUpload,
}
#endif
