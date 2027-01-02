#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	[TestClass]
	public class Given_StorageFile_Moves_Local : Given_StorageFile_Moves_Base
	{
		protected override async Task<StorageFolder> CreateFolderAsync()
			=> await ApplicationData.Current.LocalFolder.CreateFolderAsync("uno-moves-" + Guid.NewGuid().ToString("N"));

		protected override bool RenamesToAnotherSpelling => true;
	}
}
