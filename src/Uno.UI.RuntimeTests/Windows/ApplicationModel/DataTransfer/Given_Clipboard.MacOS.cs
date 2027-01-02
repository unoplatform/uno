#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using static Microsoft.VisualStudio.TestTools.UnitTesting.ConditionMode;

namespace Uno.UI.RuntimeTests.Tests;

partial class Given_Clipboard // macOS pasteboard written by another app
{
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Screenshot_On_Pasteboard_Then_Bitmap_Opens_Twice()
	{
		// A screenshot taken to the clipboard carries PNG with a TIFF representation, and no file.
		var png = Convert.FromBase64String(TestPngBase64);
		MacPasteboard.Write(new Dictionary<string, object> { ["public.png"] = png, ["public.tiff"] = MacPasteboard.ToTiff(png) });

		var reference = await WaitForBitmapAsync();

		CollectionAssert.AreEqual(png, await ReadAllAsync(reference), "first open");
		CollectionAssert.AreEqual(png, await ReadAllAsync(reference), "second open");
		Assert.IsFalse(Clipboard.GetContent().Contains(StandardDataFormats.StorageItems));
	}

	private const string TestGifBase64 = "R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==";

	// As on Windows, a copied file is a storage item and never a bitmap, an image file included.
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.MacOS)]
	[DataRow(".txt", false)]
	[DataRow(".txt", true)]
	[DataRow(".svg", false)]
	[DataRow(".png", false)]
	[DataRow(".gif", false)]
	public async Task When_File_Copied_Then_StorageItem_And_No_Bitmap(string extension, bool referenceUrl)
	{
		var content = extension switch
		{
			".png" => Convert.FromBase64String(TestPngBase64),
			".gif" => Convert.FromBase64String(TestGifBase64),
			".svg" => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>"),
			_ => Encoding.UTF8.GetBytes("uno-clipboard-file"),
		};
		var path = CreateTempFile(extension, content);
		try
		{
			MacPasteboard.Write(CopiedFileItem(path, referenceUrl));

			var view = Clipboard.GetContent();

			Assert.IsFalse(view.Contains(StandardDataFormats.Bitmap), "The file was offered as a bitmap.");
			Assert.AreEqual(Path.GetFileName(path), await view.GetTextAsync());

			var file = await GetSingleFileAsync(view);
			Assert.AreEqual(Path.GetFileName(path), file.Name);
			CollectionAssert.AreEqual(content, File.ReadAllBytes(file.Path));
		}
		finally
		{
			File.Delete(path);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Two_Image_Files_Copied_Then_Both_Are_StorageItems_And_No_Bitmap()
	{
		var png = Convert.FromBase64String(TestPngBase64);
		var paths = new[] { CreateTempFile(".png", png), CreateTempFile(".png", png) };
		try
		{
			MacPasteboard.Write(CopiedFileItem(paths[0], referenceUrl: false), CopiedFileItem(paths[1], referenceUrl: false));

			var view = Clipboard.GetContent();

			Assert.IsFalse(view.Contains(StandardDataFormats.Bitmap));
			var items = await view.GetStorageItemsAsync();
			CollectionAssert.AreEqual(paths.Select(Path.GetFileName).ToArray(), items.Select(i => i.Name).ToArray());
		}
		finally
		{
			Array.ForEach(paths, File.Delete);
		}
	}

	// A pasteboard item for a copied file: its URL, its name as plain text, and an icon as image data.
	private static Dictionary<string, object> CopiedFileItem(string path, bool referenceUrl) => new()
	{
		["public.file-url"] = MacPasteboard.FileUrl(path, referenceUrl),
		["public.utf8-plain-text"] = Path.GetFileName(path),
		["public.tiff"] = MacPasteboard.ToTiff(Convert.FromBase64String(TestPngBase64)),
	};

	private static async Task<StorageFile> GetSingleFileAsync(DataPackageView view)
	{
		Assert.IsTrue(view.Contains(StandardDataFormats.StorageItems), "The file wasn't offered as a storage item.");

		var items = await view.GetStorageItemsAsync();

		Assert.IsNotNull(items, "No storage items were read.");
		Assert.AreEqual(1, items.Count);
		return (StorageFile)items[0];
	}

	// A space and a non-ASCII letter, which a file URL percent-encodes.
	private static string CreateTempFile(string extension, byte[] content)
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno clipboard \u00e9 {Guid.NewGuid():N}{extension}");
		File.WriteAllBytes(path, content);
		return path;
	}

	private static class MacPasteboard
	{
		private const string LibObjC = "/usr/lib/libobjc.A.dylib";

		// One pasteboard item per dictionary; a string value is written as a string, a byte[] as data.
		public static void Write(params Dictionary<string, object>[] items)
		{
			var pasteboard = objc_msgSend(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard"));
			objc_msgSend(pasteboard, sel_registerName("clearContents"));

			var array = objc_msgSend(objc_getClass("NSMutableArray"), sel_registerName("array"));
			foreach (var entries in items)
			{
				var item = objc_msgSend(objc_msgSend(objc_msgSend(objc_getClass("NSPasteboardItem"), sel_registerName("alloc")), sel_registerName("init")), sel_registerName("autorelease"));
				foreach (var (type, value) in entries)
				{
					var written = value is string text
						? objc_msgSend_bool(item, sel_registerName("setString:forType:"), ToNSString(text), ToNSString(type))
						: objc_msgSend_bool(item, sel_registerName("setData:forType:"), ToNSData((byte[])value), ToNSString(type));
					Assert.IsTrue(written, type);
				}

				objc_msgSend(array, sel_registerName("addObject:"), item);
			}

			Assert.IsTrue(objc_msgSend_bool(pasteboard, sel_registerName("writeObjects:"), array));
		}

		public static string FileUrl(string path, bool reference)
		{
			if (!reference)
			{
				return new Uri(path).AbsoluteUri;
			}

			var url = objc_msgSend(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), ToNSString(path));
			// file:///.file/id=...
			url = objc_msgSend(url, sel_registerName("fileReferenceURL"));

			return Marshal.PtrToStringUTF8(objc_msgSend(objc_msgSend(url, sel_registerName("absoluteString")), sel_registerName("UTF8String")))!;
		}

		public static unsafe byte[] ToTiff(byte[] image)
		{
			var rep = objc_msgSend(objc_getClass("NSBitmapImageRep"), sel_registerName("imageRepWithData:"), ToNSData(image));
			var tiff = objc_msgSend(rep, sel_registerName("TIFFRepresentation"));
			var bytes = objc_msgSend(tiff, sel_registerName("bytes"));

			return new ReadOnlySpan<byte>((void*)bytes, (int)objc_msgSend(tiff, sel_registerName("length"))).ToArray();
		}

		private static nint ToNSString(string value)
			=> objc_msgSend_string(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), value);

		private static unsafe nint ToNSData(byte[] data)
		{
			fixed (byte* ptr = data)
			{
				return objc_msgSend_bytes(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), ptr, (nuint)data.Length);
			}
		}

		[DllImport(LibObjC)]
		private static extern nint objc_getClass(string name);

		[DllImport(LibObjC)]
		private static extern nint sel_registerName(string name);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern nint objc_msgSend(nint receiver, nint selector);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern nint objc_msgSend(nint receiver, nint selector, nint arg);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		[return: MarshalAs(UnmanagedType.I1)]
		private static extern bool objc_msgSend_bool(nint receiver, nint selector, nint arg1, nint arg2);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		[return: MarshalAs(UnmanagedType.I1)]
		private static extern bool objc_msgSend_bool(nint receiver, nint selector, nint arg);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern nint objc_msgSend_string(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string arg);

		[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
		private static extern unsafe nint objc_msgSend_bytes(nint receiver, nint selector, byte* bytes, nuint length);
	}
}
#endif
