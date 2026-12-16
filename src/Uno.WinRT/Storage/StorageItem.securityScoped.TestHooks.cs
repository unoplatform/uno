#nullable enable

using System;
#if __IOS__
using Foundation;
#endif

namespace Windows.Storage
{
	// For the runtime tests of the iOS picker items: a file or folder as the iOS pickers return it, from a path.
	// The runtime tests are compiled against the reference assembly and run on every platform, so these exist everywhere.
	partial class StorageFile
	{
#if __IOS__
		internal static StorageFile GetSecurityScopedFileForTests(string path) => GetFromSecurityScopedUrl(NSUrl.FromFilename(path), null);
#else
		internal static StorageFile GetSecurityScopedFileForTests(string path) => throw new PlatformNotSupportedException();
#endif
	}

	partial class StorageFolder
	{
#if __IOS__
		internal static StorageFolder GetSecurityScopedFolderForTests(string path) => GetFromSecurityScopedUrl(NSUrl.FromFilename(path), null);
#else
		internal static StorageFolder GetSecurityScopedFolderForTests(string path) => throw new PlatformNotSupportedException();
#endif
	}
}
