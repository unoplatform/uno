#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests;

// A drag from outside the page can't be made in a test: these dispatch DragEvents whose DataTransfer is built by script. Such files are not
// backed by files on disk, so in Chromium getAsFileSystemHandle() resolves to null for them, and their content comes from getAsFile().
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_BrowserDropItems
{
	[TestMethod]
	public async Task When_Dropped_Files_Have_No_Handle()
	{
		// getAsFileSystemHandle() resolves to null for a file not backed by a file on disk (a script-made File, for example).
		var files = "make([['first.txt', 'text/plain', 'one'], ['second.png', 'image/png', 'png!']])";
		var result = await DropAsync(enter: files, drop: files);

		CollectionAssert.AreEqual(new[] { "first.txt", "second.png" }, result.Names);
		CollectionAssert.AreEqual(new[] { "3", "4" }, result.Sizes);

		// Bitmap is read from a single image: whether a drop of several files offers it is a separate rule.
		var image = "make([['single.png', 'image/png', 'png!']])";
		result = await DropAsync(enter: image, drop: image);

		CollectionAssert.AreEqual(new[] { "single.png" }, result.Names);
		Assert.AreEqual("4 bytes", result.Bitmap);
	}

	[TestMethod]
	public async Task When_Drop_Lists_More_Items_Than_Enter()
	{
		// Safari lists at most one item at dragenter, and every item at the drop. Strings, so that no file handle is involved.
		var result = await DropAsync(
			enter: "strings([['text/plain', 'https://example.com/page']])",
			drop: "strings([['text/plain', 'https://example.com/page'], ['text/uri-list', 'https://example.com/page']])");

		Assert.IsTrue(result.DropFormats.Contains(StandardDataFormats.WebLink), string.Join(", ", result.DropFormats));
		Assert.AreEqual("https://example.com/page", result.WebLink);
		Assert.AreEqual("https://example.com/page", result.Text);
	}

	[TestMethod]
	public async Task When_Enter_Lists_No_Items_But_Has_Files()
	{
		// Safari lists no item at dragenter when the item's type is empty, while dataTransfer.types still contains "Files".
		var result = await DropAsync(
			enter: "({ items: { length: 0 }, types: ['Files'], effectAllowed: 'all', dropEffect: 'none' })",
			drop: "make([['notes', '', 'hello']])");

		Assert.IsTrue(result.DragOverFormats.Contains(StandardDataFormats.StorageItems), string.Join(", ", result.DragOverFormats));
		CollectionAssert.AreEqual(new[] { "notes" }, result.Names);
		CollectionAssert.AreEqual(new[] { "5" }, result.Sizes);
		Assert.IsFalse(result.DropFormats.Contains(StandardDataFormats.Bitmap), string.Join(", ", result.DropFormats));
	}

	[TestMethod]
	public async Task When_Folder_Dropped_Without_Handle()
	{
		// Safari and Firefox have no getAsFileSystemHandle(): a dropped folder comes as a directory entry, which lists its entries in
		// batches and can't be changed.
		var drop = "folder('photos', [[['a.txt', '1'], ['b.txt', '22']], [['c.txt', '333'], ['sub', null]]])";
		var result = await DropAsync(enter: drop, drop: drop);

		var folder = (StorageFolder)result.Items.Single();
		Assert.AreEqual("photos", folder.Name);

		var items = await folder.GetItemsAsync();
		CollectionAssert.AreEqual(new[] { "a.txt", "b.txt", "c.txt", "sub" }, items.Select(item => item.Name).ToArray());
		Assert.IsInstanceOfType<StorageFolder>(items[3]);
		Assert.AreEqual(3UL, (await (await folder.GetFileAsync("c.txt")).GetBasicPropertiesAsync()).Size);

		// The entries API resolves paths, which a folder handle doesn't: only a plain name is looked up.
		await Assert.ThrowsExactlyAsync<FileNotFoundException>(async () => await folder.GetFileAsync(".."));
		await Assert.ThrowsExactlyAsync<FileNotFoundException>(async () => await folder.GetFileAsync("sub/../a.txt"));

		await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(async () => await folder.CreateFileAsync("new.txt"));
	}

	private static async Task<DropResult> DropAsync(string enter, string drop)
	{
		var target = new Border { Width = 200, Height = 200, AllowDrop = true, Background = new SolidColorBrush(Colors.LightGreen) };
		var result = new DropResult();
		var dropped = new TaskCompletionSource();

		target.DragOver += (s, e) =>
		{
			result.DragOverFormats = e.DataView.AvailableFormats.ToArray();
			e.AcceptedOperation = e.DataView.AvailableFormats.Count > 0 ? DataPackageOperation.Copy : DataPackageOperation.None;
		};
		target.Drop += async (s, e) =>
		{
			try
			{
				result.Dropped = true;
				result.DropFormats = e.DataView.AvailableFormats.ToArray();
				if (e.DataView.Contains(StandardDataFormats.Bitmap))
				{
					using var stream = await (await e.DataView.GetBitmapAsync()).OpenReadAsync();
					result.Bitmap = $"{stream.Size} bytes";
				}

				if (e.DataView.Contains(StandardDataFormats.Text))
				{
					result.Text = await e.DataView.GetTextAsync();
				}

				if (e.DataView.Contains(StandardDataFormats.WebLink))
				{
					result.WebLink = (await e.DataView.GetWebLinkAsync()).ToString();
				}

				if (e.DataView.Contains(StandardDataFormats.StorageItems))
				{
					foreach (var item in await e.DataView.GetStorageItemsAsync())
					{
						result.Items.Add(item);
						result.Names.Add(item.Name);
						if (item is StorageFile file)
						{
							result.Sizes.Add((await file.GetBasicPropertiesAsync()).Size.ToString(CultureInfo.InvariantCulture));
						}
					}
				}

				dropped.TrySetResult();
			}
			catch (Exception ex)
			{
				dropped.TrySetException(ex);
			}
		};

		var bounds = await UITestHelper.Load(target);
		var x = (bounds.Left + bounds.Width / 2).ToString(CultureInfo.InvariantCulture);
		var y = (bounds.Top + bounds.Height / 2).ToString(CultureInfo.InvariantCulture);

		WasmSemanticDomHelper.InvokeBrowserJs(
			"(function(){" +
			"const make = files => { const dt = new DataTransfer(); for (const [name, type, content] of files) dt.items.add(new File([content], name, { type })); return dt; };" +
			"const strings = values => { const dt = new DataTransfer(); for (const [type, value] of values) dt.items.add(value, type); return dt; };" +
			FolderScript +
			$"const fire = (type, dataTransfer) => {{ const ev = new DragEvent(type, {{ bubbles: true, cancelable: true, clientX: {x}, clientY: {y} }});" +
			" Object.defineProperty(ev, 'dataTransfer', { value: dataTransfer }); document.dispatchEvent(ev); };" +
			$"const enter = {enter};" +
			"fire('dragenter', enter); fire('dragover', enter); fire('dragover', enter);" +
			$"fire('drop', {drop});" +
			"return 'ok';" +
			"})()");

		try
		{
			await dropped.Task.WaitAsync(TimeSpan.FromSeconds(10));
		}
		catch (TimeoutException) when (!result.Dropped)
		{
			Assert.Fail("No Drop was raised: the drag was not accepted. DragOver formats: " + string.Join(", ", result.DragOverFormats));
		}

		return result;
	}

	// folder(name, batches) makes the drag of a folder whose items have no getAsFileSystemHandle(), as in Safari and Firefox. Each batch is
	// one call of readEntries(), and an entry whose content is null is a subfolder. Like the entries API, getFile() resolves a path.
	private const string FolderScript =
		"""
		const folder = (name, batches) => {
			const fileEntry = (entryName, content) => ({ isFile: true, isDirectory: false, name: entryName, fullPath: `/${name}/${entryName}`,
				file: done => done(new File([content], entryName, { type: 'text/plain' })) });
			const folderEntry = entryName => ({ isFile: false, isDirectory: true, name: entryName, fullPath: `/${name}/${entryName}`,
				createReader: () => ({ readEntries: done => done([]) }) });
			const made = batches.map(batch => batch.map(([entryName, content]) => content === null ? folderEntry(entryName) : fileEntry(entryName, content)));
			const find = (path, isFile) => made.flat().find(e => e.name === path.split('/').pop() && e.isFile === isFile);
			const lookup = isFile => (path, options, done, fail) => {
				const found = find(path, isFile);
				found ? done(found) : fail(new DOMException('Not found', 'NotFoundError'));
			};
			const entry = { isFile: false, isDirectory: true, name, fullPath: `/${name}`, getFile: lookup(true), getDirectory: lookup(false),
				createReader: () => { const pending = made.slice(); return { readEntries: done => done(pending.shift() ?? []) }; } };
			const item = { kind: 'file', type: '', getAsFile: () => null, webkitGetAsEntry: () => entry };
			return { items: { length: 1, 0: item }, types: ['Files'], effectAllowed: 'all', dropEffect: 'none' };
		};
		""";

	private sealed class DropResult
	{
		public string[] DragOverFormats { get; set; } = [];

		public string[] DropFormats { get; set; } = [];

		public bool Dropped { get; set; }

		public string? Bitmap { get; set; }

		public string? Text { get; set; }

		public string? WebLink { get; set; }

		public List<IStorageItem> Items { get; } = [];

		public List<string> Names { get; } = [];

		public List<string> Sizes { get; } = [];
	}
}
#endif
