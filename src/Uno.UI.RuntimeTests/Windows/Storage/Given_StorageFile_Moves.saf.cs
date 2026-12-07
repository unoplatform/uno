#if __UNO__
#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

#pragma warning disable MSTEST0016 // Test class should have at least one test method - https://github.com/microsoft/testfx/issues/4543

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	// Storage Access Framework files and folders, on files the app owns: a provider's would need the user to pick them.
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaAndroid)]
	public class Given_StorageFile_Moves_Saf : Given_StorageFile_Moves_Base
	{
		protected override Task<StorageFolder> CreateFolderAsync()
		{
			var path = Path.Combine(Path.GetTempPath(), "uno-moves-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(path);
			return Task.FromResult(StorageFolder.GetSafFolderForTests(path));
		}
	}
}
#endif
