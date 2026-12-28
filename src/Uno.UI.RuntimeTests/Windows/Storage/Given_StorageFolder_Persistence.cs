#if HAS_UNO
#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Automation;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage;

/// <summary>
/// WebAssembly keeps the app's files in memory and saves them to IndexedDB, which all tabs share.
/// These tests write to IndexedDB directly to act as another tab.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_StorageFolder_Persistence
{
	private const string Helpers = """
		const folder = '/local';
		const open = () => new Promise((resolve, reject) => {
			const request = indexedDB.open(folder);
			request.onsuccess = () => resolve(request.result);
			request.onerror = () => reject(request.error);
		});
		const inOtherTab = async (mode, action) => {
			const db = await open();
			try {
				return await new Promise((resolve, reject) => {
					const transaction = db.transaction('FILE_DATA', mode);
					const request = action(transaction.objectStore('FILE_DATA'));
					transaction.oncomplete = () => resolve(request.result);
					transaction.onabort = () => reject(transaction.error);
				});
			} finally {
				db.close();
			}
		};
		const save = (path, text) => inOtherTab('readwrite', store =>
			store.put({ timestamp: new Date(), mode: 0o100666, contents: new TextEncoder().encode(text) }, path));
		const read = async path => {
			const entry = await inOtherTab('readonly', store => store.get(path));
			return !entry ? 'missing' : entry.contents ? new TextDecoder().decode(entry.contents) : 'folder';
		};
		const sync = async populate => {
			const storage = Windows.Storage.StorageFolder;
			while (storage._isSynchronizing) {
				await new Promise(resolve => setTimeout(resolve, 10));
			}
			await new Promise(resolve => storage.synchronizeFileSystem(populate, resolve));
		};
		""";

	private StorageFolder _folder = null!;

	[TestInitialize]
	public async Task Init()
	{
		_folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync($"persistence-{Guid.NewGuid():N}");
		await SaveAsync();
	}

	[TestCleanup]
	public async Task Cleanup()
	{
		await _folder.DeleteAsync();
		await SaveAsync();
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27877")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Another_Tab_Saves()
	{
		await WriteAsync("changed.txt", "old");
		await SaveAsync();

		await SaveInOtherTabAsync("changed.txt", "new");
		await SaveInOtherTabAsync("added.txt", "added");
		await SaveAsync();

		Assert.AreEqual("new", await ReadSavedAsync("changed.txt"));
		Assert.AreEqual("added", await ReadSavedAsync("added.txt"));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27877")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Both_Tabs_Save()
	{
		await WriteAsync("same.txt", "old");
		await WriteAsync("deleted.txt", "old");
		await SaveAsync();

		await SaveInOtherTabAsync("other.txt", "other tab");
		await SaveInOtherTabAsync("same.txt", "other tab");
		await WriteAsync("this.txt", "this tab");
		await WriteAsync("same.txt", "this tab");
		await (await _folder.GetFileAsync("deleted.txt")).DeleteAsync();
		await SaveAsync();

		Assert.AreEqual("other tab", await ReadSavedAsync("other.txt"));
		Assert.AreEqual("this tab", await ReadSavedAsync("this.txt"));
		Assert.AreEqual("this tab", await ReadSavedAsync("same.txt"), "The last save wins.");
		Assert.AreEqual("missing", await ReadSavedAsync("deleted.txt"));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27877")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Another_Tab_Deleted_The_Folder()
	{
		// Only the file is there, as if another tab deleted the folder while this file was added.
		await SaveInOtherTabAsync("deleted/file.txt", "content");
		await RunJsAsync("await sync(true);");

		Assert.AreEqual("content", await File.ReadAllTextAsync(Path.Combine(_folder.Path, "deleted", "file.txt")));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27877")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow("-journal")]
	[DataRow("-wal")]
	public async Task When_Another_Tab_Used_The_Same_Sqlite_Database(string suffix)
	{
		await WriteAsync("app.db", "SQLite format 3\0old");
		await SaveAsync();

		await SaveInOtherTabAsync("app.db" + suffix, "other tab");
		await SaveInOtherTabAsync("notes" + suffix, "not a database");
		await WriteAsync("app.db", "SQLite format 3\0new");
		await WriteAsync("notes", "this tab");
		await SaveAsync();

		Assert.AreEqual("missing", await ReadSavedAsync("app.db" + suffix), "It belongs to the database of the other tab.");
		Assert.AreEqual("not a database", await ReadSavedAsync("notes" + suffix));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27877")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Saving_Fails()
	{
		await RunJsAsync($$"""
			const put = IDBObjectStore.prototype.put;
			IDBObjectStore.prototype.put = function (...args) {
				const request = put.apply(this, args);
				this.transaction.abort();
				return request;
			};
			try {
				FS.writeFile('{{_folder.Path}}/file.txt', 'content');
				await sync(false);
			} finally {
				IDBObjectStore.prototype.put = put;
			}
			""");
		Assert.AreEqual("missing", await ReadSavedAsync("file.txt"));

		await SaveAsync();

		Assert.AreEqual("content", await ReadSavedAsync("file.txt"));
	}

	private Task WriteAsync(string name, string content)
		=> File.WriteAllTextAsync(Path.Combine(_folder.Path, name), content);

	private static Task SaveAsync() => RunJsAsync("await sync(false);");

	private Task SaveInOtherTabAsync(string name, string content)
		=> RunJsAsync($"await save('{_folder.Path}/{name}', '{content.Replace("\0", "\\0")}');");

	private Task<string> ReadSavedAsync(string name)
		=> RunJsAsync($"return await read('{_folder.Path}/{name}');");

	private static async Task<string> RunJsAsync(string script)
	{
		WasmSemanticDomHelper.InvokeBrowserJs($$"""
			(function () {
				const run = globalThis.__storagePersistenceTest = { state: 'running' };
				(async () => { {{Helpers}} {{script}} })().then(
					value => { run.value = value; run.state = 'done'; },
					error => { run.value = error; run.state = 'failed'; });
				return '';
			})()
			""");

		var deadline = DateTime.UtcNow.AddSeconds(10);
		string state;
		while ((state = WasmSemanticDomHelper.InvokeBrowserJs("globalThis.__storagePersistenceTest.state")) == "running")
		{
			Assert.IsTrue(DateTime.UtcNow < deadline, "IndexedDB did not answer in time.");
			await Task.Delay(20);
		}

		var value = WasmSemanticDomHelper.InvokeBrowserJs("String(globalThis.__storagePersistenceTest.value)");
		Assert.AreEqual("done", state, value);

		return value;
	}
}
#endif
