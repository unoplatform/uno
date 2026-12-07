#if __UNO__
#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

#pragma warning disable MSTEST0016 // Test class should have at least one test method - https://github.com/microsoft/testfx/issues/4543

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	// File System Access files and folders, in the browser's origin private file system: the pickers' would need a user gesture.
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public class Given_StorageFile_Moves_BrowserFileSystem : Given_StorageFile_Moves_Base
	{
		protected override bool SupportsIsEqual => false;

		protected override async Task<StorageFolder> CreateFolderAsync()
		{
			var root = await StorageFolder.GetBrowserPrivateFolderForTestsAsync()
				?? throw new InvalidOperationException("The browser has no origin private file system.");
			return await root.CreateFolderAsync("uno-moves-" + Guid.NewGuid().ToString("N"));
		}
	}
}
#endif
