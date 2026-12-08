#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage;

// A file picked on iOS is reached through a security scope, which each stream holds while it is open. The simulator starts a scope only
// outside the app's container, so these tests stand in for starting and stopping one, and record the file's content at each stop.
[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaIOS)]
public class Given_StorageFile_SecurityScope
{
	private string _folder = string.Empty;
	private string _path = string.Empty;
	private readonly List<string> _starts = new();
	private readonly List<string?> _contentAtStops = new();
	private IDisposable? _simulation;

	[TestInitialize]
	public void Initialize()
	{
		_folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "SecurityScopeTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_folder);
		_path = Path.Combine(_folder, "Report.txt");
		_starts.Clear();
		_contentAtStops.Clear();
		_simulation = StorageFile.SimulateSecurityScopesForTests(
			path => _starts.Add(path),
			path => _contentAtStops.Add(File.Exists(path) ? File.ReadAllText(path) : null));
	}

	[TestCleanup]
	public void Cleanup()
	{
		_simulation?.Dispose();
		Directory.Delete(_folder, recursive: true);
	}

	private int References => StorageFile.GetSecurityScopeReferencesForTests(_path);

	private StorageFile CreateFile(string content)
	{
		File.WriteAllText(_path, content);
		return StorageFile.GetSecurityScopedFileForTests(_path);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Is_Disposed_Then_Its_Scope_Is_Stopped()
	{
		var file = CreateFile("abc");

		var stream = await file.OpenStreamForReadAsync();
		Assert.AreEqual(1, References);

		stream.Dispose();

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Is_Disposed_Asynchronously_Then_Its_Scope_Is_Stopped()
	{
		var file = CreateFile("abc");

		var stream = await file.OpenStreamForReadAsync();
		await stream.DisposeAsync();

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Is_Closed_Then_Its_Scope_Is_Stopped()
	{
		var file = CreateFile("abc");

		var stream = await file.OpenStreamForReadAsync();
		stream.Close();

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Is_Disposed_Twice_Then_Its_Scope_Is_Stopped_Once()
	{
		var file = CreateFile("abc");

		var stream = await file.OpenStreamForReadAsync();
		stream.Dispose();
		stream.Dispose();
		await stream.DisposeAsync();

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Buffered_Write_Is_Disposed_Then_It_Lands_Before_The_Scope_Stops(bool disposeAsync)
	{
		var file = CreateFile("");

		var stream = await file.OpenStreamForWriteAsync();
		var bytes = Encoding.UTF8.GetBytes("0123456789");
		stream.Write(bytes, 0, bytes.Length);
		if (disposeAsync)
		{
			await stream.DisposeAsync();
		}
		else
		{
			stream.Dispose();
		}

		CollectionAssert.AreEqual(new[] { "0123456789" }, _contentAtStops);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_Two_Streams_Are_Open_Then_The_Scope_Stops_With_The_Last()
	{
		var file = CreateFile("abc");

		var first = await file.OpenStreamForReadAsync();
		var second = await file.OpenStreamForReadAsync();
		Assert.AreEqual(2, References);
		Assert.AreEqual(1, _starts.Count);

		first.Dispose();
		Assert.AreEqual(1, References);
		Assert.AreEqual(0, _contentAtStops.Count);

		second.Dispose();
		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Scope_Was_Stopped_Then_The_Next_Stream_Starts_It_Again()
	{
		var file = CreateFile("abc");

		(await file.OpenStreamForReadAsync()).Dispose();
		using (var stream = await file.OpenStreamForReadAsync())
		{
			Assert.AreEqual(1, References);
		}

		Assert.AreEqual(2, _starts.Count);
		Assert.AreEqual(2, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_Random_Access_Streams_Are_Disposed_Then_Their_Scopes_Are_Stopped()
	{
		var file = CreateFile("abc");

		using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
		{
			using (var input = stream.GetInputStreamAt(0))
			{
				await input.ReadAsync(new byte[3].AsBuffer(), 3, InputStreamOptions.None);
			}

			using (var output = stream.GetOutputStreamAt(3))
			{
				await output.WriteAsync(Encoding.UTF8.GetBytes("de").AsBuffer());
				await output.FlushAsync();
			}

			using var clone = stream.CloneStream();
			Assert.AreEqual(2, References);
		}

		Assert.AreEqual(0, References);
		CollectionAssert.AreEqual(new[] { "abcde" }, _contentAtStops);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_Text_Is_Written_And_Read_Then_No_Scope_Is_Left()
	{
		var file = CreateFile("abc");

		await FileIO.WriteTextAsync(file, "New");
		Assert.AreEqual("New", await FileIO.ReadTextAsync(file));

		Assert.AreEqual(0, References);
		Assert.AreEqual(_starts.Count, _contentAtStops.Count);
		Assert.AreEqual("New", _contentAtStops[^1]);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_The_Streams_Are_Closed_Then_The_File_Can_Still_Be_Used()
	{
		var file = CreateFile("abc");
		(await file.OpenStreamForReadAsync()).Dispose();

		var properties = await file.GetBasicPropertiesAsync();
		Assert.AreEqual(3ul, properties.Size);
		Assert.AreEqual("abc", await FileIO.ReadTextAsync(file));
		await file.DeleteAsync();

		Assert.IsFalse(File.Exists(_path));
		Assert.AreEqual(0, References);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Cannot_Be_Opened_Then_Its_Scope_Is_Stopped()
	{
		var file = StorageFile.GetSecurityScopedFileForTests(_path);

		await Assert.ThrowsExactlyAsync<FileNotFoundException>(() => file.OpenStreamForReadAsync());

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Stream_Is_Dropped_Then_Its_Scope_Is_Stopped_When_Collected()
	{
		var file = CreateFile("abc");

		await OpenAndDropAsync(file);
		CollectUntilReleased();

		Assert.AreEqual(0, References);
		Assert.AreEqual(1, _contentAtStops.Count);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_A_Write_Stream_Is_Dropped_Then_Its_Buffered_Write_Lands_Before_The_Scope_Stops()
	{
		var file = CreateFile("");

		await WriteAndDropAsync(file, "0123456789");
		CollectUntilReleased();

		CollectionAssert.AreEqual(new[] { "0123456789" }, _contentAtStops);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27349")]
	public async Task When_An_Xml_Document_Is_Loaded_And_Saved_Then_Each_Holds_A_Scope()
	{
		var file = CreateFile("<root><a /><b /><c /><d /></root>");

		var document = await XmlDocument.LoadFromFileAsync(file);

		Assert.AreEqual(4, document.DocumentElement.ChildNodes.Count);
		Assert.AreEqual(1, _starts.Count);

		document.LoadXml("<root><a /></root>");
		await document.SaveToFileAsync(file);

		Assert.AreEqual(2, _starts.Count);
		Assert.AreEqual(0, References);
		Assert.AreEqual(2, _contentAtStops.Count);
		var saved = new XmlDocument();
		saved.LoadXml(_contentAtStops[1]!);
		Assert.AreEqual("<root><a /></root>", saved.DocumentElement.GetXml());
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task OpenAndDropAsync(StorageFile file)
		=> GC.KeepAlive(await file.OpenStreamForReadAsync());

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static async Task WriteAndDropAsync(StorageFile file, string text)
	{
		var stream = await file.OpenStreamForWriteAsync();
		var bytes = Encoding.UTF8.GetBytes(text);
		stream.Write(bytes, 0, bytes.Length);
	}

	// Mono scans stacks conservatively, so a stale slot can keep a dropped stream alive through one collection.
	private void CollectUntilReleased()
	{
		for (var i = 0; i < 10 && References > 0; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
		}
	}
}
#endif
