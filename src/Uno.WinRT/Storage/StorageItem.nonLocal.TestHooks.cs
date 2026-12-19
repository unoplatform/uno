#nullable enable

using System;
using System.Threading.Tasks;

namespace Windows.Storage
{
	// For the runtime tests of the operations on files that aren't local files. The runtime tests are compiled against the reference
	// assembly and run on every platform, so these exist everywhere.
	partial class StorageFile
	{
		/// <summary>A file of a kind the tests define, to run the code shared by every kind of file.</summary>
		internal static StorageFile CreateForTests(ImplementationBase implementation) => new StorageFile(implementation);

#if __ANDROID__
		/// <summary>A file of the Storage Access Framework kind, on a file the app owns.</summary>
		internal static StorageFile GetSafFileForTests(string path)
			=> GetFromSafDocument(AndroidX.DocumentFile.Provider.DocumentFile.FromFile(new Java.IO.File(path))!);
#else
		internal static StorageFile GetSafFileForTests(string path) => throw new PlatformNotSupportedException();
#endif
	}

	partial class StorageFolder
	{
		internal static StorageFolder CreateForTests(ImplementationBase implementation) => new StorageFolder(implementation);

#if __ANDROID__
		internal static StorageFolder GetSafFolderForTests(string path)
			=> GetFromSafDocument(AndroidX.DocumentFile.Provider.DocumentFile.FromFile(new Java.IO.File(path))!);
#else
		internal static StorageFolder GetSafFolderForTests(string path) => throw new PlatformNotSupportedException();
#endif

#if __WASM__
		/// <summary>The browser's origin private file system, a folder of the File System Access kind that needs no picker.</summary>
		internal static Task<StorageFolder?> GetBrowserPrivateFolderForTestsAsync() => GetPrivateRootAsync();
#else
		internal static Task<StorageFolder?> GetBrowserPrivateFolderForTestsAsync() => Task.FromResult<StorageFolder?>(null);
#endif
	}
}
