using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.Resources;
using Windows.ApplicationModel.Resources.Core;
using Windows.Storage.Streams;
using static Microsoft.VisualStudio.TestTools.UnitTesting.ConditionMode;

namespace Uno.UI.RuntimeTests.Tests;

// Testing Append, Write and Read in one test method

[TestClass]
public partial class Given_Clipboard;
partial class Given_Clipboard // setup and cleanup
{
	// limit cross contamination, and (external pollution while running manually)
	[TestInitialize]
	public void Setup() => Clipboard.Clear();

#if !DEBUG // when running in debug, we want to still be able to inspect the clipboard content after a test failure
	[TestCleanup]
	public void Cleanup() => Clipboard.Clear();
#endif
}

partial class Given_Clipboard
{
	private const string TestString = "test-string-raw";
	private const string UriAddress = "https://platform.uno";
	private readonly byte[] TestByteArray = [3, 1, 2];
	private const string TestBmpBase64 = "Qk06AAAAAAAAADYAAAAoAAAAAQAAAAEAAAABABgAAAAAAAAAAADEDgAAxA4AAAAAAAAAAAAA686HAA==";
	private const string TestPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4AWJiZmT6DwAAAP//EKnFGgAAAAZJREFUAwABIQEIIJGZrwAAAABJRU5ErkJggg==";

	private const string OctetStreamFormat = "application/octet-stream";

	[TestMethod]
	[RunsOnUIThread]
	// note: do not enable this for wasm, without adjust default clipboard permission
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.IOS)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23962")]
	public async Task When_GetSet_Clipboard_Text()
	{
		var package = new DataPackage();
		package.SetText(TestString);

		Clipboard.SetContent(package);

		await DelayForClipboard();

		var view = Clipboard.GetContent();

		Assert.IsTrue(view.Contains(StandardDataFormats.Text));

		var text = await view.GetTextAsync();

		Assert.AreEqual(TestString, text);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32)]
	public async Task When_GetSet_Clipboard_ByteArray()
	{
		var package = new DataPackage();
		package.SetData(OctetStreamFormat, ToRAStream(TestByteArray));

		Clipboard.SetContent(package);

		var view = Clipboard.GetContent();
		var stream = await view.GetDataAsync(OctetStreamFormat) as IRandomAccessStream;
		var bytes = ToBytes(stream);

		CollectionAssert.AreEqual(TestByteArray, bytes);
	}

#if __SKIA__
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32)]
	public async Task When_GetSet_Clipboard_Bitmap_With_Png()
	{
		var package = new DataPackage();
		var bytes = Convert.FromBase64String(TestPngBase64);
		package.SetBitmap(await ToRAReferenceAsync(bytes));

		Clipboard.SetContent(package);

		var view = Clipboard.GetContent();
		var reference = await view.GetBitmapAsync();
		using var stream = await reference.OpenReadAsync();
		var results = ToBytes(stream);

#if UNO_DRAWING_SKIA
		SkiaImageAssert.ArePixelsEqual(bytes, results);
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32)]
	public async Task When_GetSet_Clipboard_Bitmap_With_Bmp()
	{
		var package = new DataPackage();
		var bytes = Convert.FromBase64String(TestBmpBase64);
		package.SetBitmap(await ToRAReferenceAsync(bytes));

		Clipboard.SetContent(package);

		var view = Clipboard.GetContent();
		var reference = await view.GetBitmapAsync();
		using var stream = await reference.OpenReadAsync();
		var results = ToBytes(stream);

#if UNO_DRAWING_SKIA
		SkiaImageAssert.ArePixelsEqual(bytes, results);
#endif
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25866")]
	public async Task When_Clipboard_Bitmap_Reopened_After_Dispose_Then_Reads_All_Of_It()
	{
		var package = new DataPackage();
		package.SetBitmap(await ToRAReferenceAsync(Convert.FromBase64String(TestBmpBase64)));
		Clipboard.SetContent(package);

		var reference = await Clipboard.GetContent().GetBitmapAsync();

		// An app opens the pasted bitmap to read its size, disposes it, then opens it again to read the content.
		ulong size;
		using (var first = await reference.OpenReadAsync())
		{
			size = first.Size;
		}

		Assert.AreNotEqual(0ul, size);
		using var second = await reference.OpenReadAsync();
		Assert.AreEqual(0ul, second.Position);
		Assert.AreEqual(size, (ulong)ToBytes(second).Length);
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS)]
	public async Task When_Bitmap_Opened_Twice_Then_Each_Stream_Has_All_Bytes()
	{
		var package = new DataPackage();
		var bytes = Convert.FromBase64String(TestPngBase64);
		package.SetBitmap(await ToRAReferenceAsync(bytes));

		Clipboard.SetContent(package);

		var reference = await WaitForBitmapAsync();
		var first = await ReadAllAsync(reference);
		var second = await ReadAllAsync(reference);

		Assert.IsTrue(first.Length > 0, "The first stream was empty.");
		CollectionAssert.AreEqual(first, second, "The second stream did not give the same bytes as the first.");

#if UNO_DRAWING_SKIA
		SkiaImageAssert.ArePixelsEqual(bytes, second);
#endif
	}

	// SetContent writes asynchronously on some platforms (macOS).
	private static async Task<RandomAccessStreamReference> WaitForBitmapAsync()
	{
		for (var i = 0; i < 30; i++)
		{
			var view = Clipboard.GetContent();
			if (view.Contains(StandardDataFormats.Bitmap))
			{
				return await view.GetBitmapAsync();
			}

			await UITestHelper.WaitForIdle();
		}

		Assert.Fail("The clipboard never offered a bitmap.");
		return null;
	}

	// Reads one OpenReadAsync stream to its end and disposes it, as an app would.
	private static async Task<byte[]> ReadAllAsync(RandomAccessStreamReference reference)
	{
		using var ras = await reference.OpenReadAsync();
		using var stream = ras.AsStreamForRead();
		using var buffer = new MemoryStream();
		await stream.CopyToAsync(buffer);

		return buffer.ToArray();
	}
#endif

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Android)]
	public async Task When_SetContent_Then_ContentChanged_Raised_Once()
	{
		await DelayForClipboard();

		var raised = 0;
		EventHandler<object> handler = (_, _) => raised++;
		Clipboard.ContentChanged += handler;
		try
		{
			var package = new DataPackage();
			package.SetText(TestString);
			Clipboard.SetContent(package);

			Assert.AreEqual(TestString, await ClipboardHelper.WaitForTextAsync(TestString));

			// Lets Android deliver its own clipboard callback for the write.
			await DelayForClipboard();

			Assert.AreEqual(1, raised);
		}
		finally
		{
			Clipboard.ContentChanged -= handler;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.Android)]
	public async Task When_Clear_Then_ContentChanged_Raised_Once()
	{
		await ClipboardHelper.SeedDummyData();
		await DelayForClipboard();

		var raised = 0;
		EventHandler<object> handler = (_, _) => raised++;
		Clipboard.ContentChanged += handler;
		try
		{
			Clipboard.Clear();
			await DelayForClipboard();

			Assert.AreEqual(1, raised);
		}
		finally
		{
			Clipboard.ContentChanged -= handler;
		}
	}

	private static async Task DelayForClipboard()
	{
		// On some platforms, clipboard operations are not immediately available.
		// On Android/iOS, SetContent dispatches the write asynchronously
		// via CoreDispatcher.Main.RunAsync. On Wasm, clipboard access is also async.
		var platform = RuntimeTestsPlatformHelper.CurrentPlatform;
		if ((RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.Android | RuntimeTestPlatforms.IOS).HasFlag(platform))
		{
			await Task.Delay(1000);
		}
	}

	// for winui at least: use ToRASTream for SetData, use ToRAReferenceAsync for SetBitmap
	private static IRandomAccessStream ToRAStream(byte[] buffer) => new MemoryStream(buffer).AsRandomAccessStream();
	private static async Task<RandomAccessStreamReference> ToRAReferenceAsync(byte[] buffer)
	{
		var stream = new InMemoryRandomAccessStream();
		await stream.WriteAsync(buffer.AsBuffer());
		stream.Seek(0);

		return RandomAccessStreamReference.CreateFromStream(stream);
	}

	private static byte[] ToBytes(IRandomAccessStream ras)
	{
		using var stream = ras.AsStreamForRead();
		using var buffer = new MemoryStream((int)ras.Size);
		stream.CopyTo(buffer);

		return buffer.ToArray();
	}
}
