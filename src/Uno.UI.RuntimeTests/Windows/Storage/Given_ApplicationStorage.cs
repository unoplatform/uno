using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	[TestClass]
	public class Given_ApplicationStorage
	{

		[TestMethod]
		public async Task When_FileDoesNotExistsInPackage()
		{
			var fileExists = await Uno.Storage.StorageFileHelper.ExistsInPackage("Asset_InvalidFile.xml");

			Assert.IsFalse(fileExists);
		}

		[TestMethod]
		public async Task When_FileExistsInPackage_Nested()
		{
			var fileExists = await Uno.Storage.StorageFileHelper.ExistsInPackage("Assets/Fonts/RoteFlora.ttf");

			Assert.IsTrue(fileExists);
		}

		[TestMethod]
		public async Task When_FileExistsInPackage_RootPath()
		{
			var fileExists = await Uno.Storage.StorageFileHelper.ExistsInPackage("Asset_GetFileFromApplicationUriAsync.xml");

			Assert.IsTrue(fileExists);
		}

		[TestMethod]
		public async Task When_ResourceFileExistsInPackage_Nested()
		{
			var fileExists = await Uno.Storage.StorageFileHelper.ExistsInPackage("Assets/Icons/menu.png");

			Assert.IsTrue(fileExists);
		}

		[TestMethod]
		[DataRow("Assets/Asset With Spaces.svg", true)]
		[DataRow("Assets/0_leading_number_asset.png", true)]
		[DataRow("Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf", true)]
		[DataRow("Assets/Fonts/OpenSans/OpenSans.ttf.manifest", true)]
		[DataRow("Assets/NoSuchFolder/RoteFlora.ttf", false)]
		[DataRow("Assets/NoSuchFolder/0_leading_number_asset.png", false)]
		public async Task When_ExistsInPackage_Matches_GetFileFromApplicationUriAsync(string path, bool expected)
		{
			Assert.AreEqual(expected, await Uno.Storage.StorageFileHelper.ExistsInPackage(path));

			var opened = false;
			try
			{
				// Skia returns a file for a missing path and fails only on reading it.
				var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///" + path));
				using var stream = await file.OpenStreamForReadAsync();
				opened = true;
			}
			catch (Exception) when (!expected)
			{
			}

			Assert.AreEqual(expected, opened, "ExistsInPackage must agree with what GetFileFromApplicationUriAsync can open.");
		}

		[TestMethod]
		public async Task When_GetFileFromApplicationUriAsync_RootPath()
		{
			var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Asset_GetFileFromApplicationUriAsync.xml"));

			var content = await FileIO.ReadTextAsync(file);

			Assert.AreEqual("<SomeContent/>", content);
		}

		[TestMethod]
		public async Task When_GetFileFromApplicationUriAsync_Nested()
		{
			var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Asset_GetFileFromApplicationUriAsync_Nested.xml"));

			var content = await FileIO.ReadTextAsync(file);

			Assert.AreEqual("<SomeContent/>", content);
		}

		[TestMethod]
		public async Task When_GetFileFromApplicationUriAsync_Image()
		{
			var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Button.png"));

			Assert.IsGreaterThan<uint>(0, (await FileIO.ReadBufferAsync(file)).Length);
		}

		[TestMethod]
		public async Task When_GetFileFromApplicationUriAsync_Image_Nested()
		{
			var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Icons/menu.png"));

			Assert.IsGreaterThan<uint>(0, (await FileIO.ReadBufferAsync(file)).Length);
		}
	}
}
