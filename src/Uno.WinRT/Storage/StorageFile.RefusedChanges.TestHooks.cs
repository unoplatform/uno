#nullable enable

using System;

namespace Windows.Storage
{
	partial class StorageFile
	{
		// For the runtime tests of the repair of a file iOS refuses to change in place. The runtime tests are compiled against the reference
		// assembly and run on every platform, so these exist everywhere.
#if __IOS__
		internal static void RefuseChangesForTests(string path, bool failRepairs = false, bool failNextReopen = false, bool replacedFileAcceptsChanges = false)
			=> global::Uno.Storage.Streams.Internal.RepairingFileStream.RefuseChangesForTests(path, failRepairs, failNextReopen, replacedFileAcceptsChanges);

		internal static void StopRefusingChangesForTests()
			=> global::Uno.Storage.Streams.Internal.RepairingFileStream.StopRefusingChangesForTests();

		internal static int RefusedFileRepairs => global::Uno.Storage.Streams.Internal.RepairingFileStream.Repairs;

		internal static ulong GetFileNumberForTests(string path)
			=> global::Uno.Storage.Streams.Internal.RepairingFileStream.GetFileNumber(path);
#else
		internal static void RefuseChangesForTests(string path, bool failRepairs = false, bool failNextReopen = false, bool replacedFileAcceptsChanges = false)
			=> throw new PlatformNotSupportedException();

		internal static void StopRefusingChangesForTests() { }

		internal static int RefusedFileRepairs => 0;

		internal static ulong GetFileNumberForTests(string path) => throw new PlatformNotSupportedException();
#endif
	}
}
