using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Tests;

[TestClass]
public class Given_GlobalJsonLocator
{
	private string _root = null!;

	[TestInitialize]
	public void TestInitialize()
	{
		_root = Path.Join(Path.GetTempPath(), "uno-tests-globaljson-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_root);
	}

	[TestCleanup]
	public void TestCleanup()
	{
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// Best effort: an antivirus or indexer can still hold a file in the temp folder.
		}
	}

	[TestMethod]
	[Description("Reading global.json in the background never blocks the user from saving or renaming it")]
	public async Task WhenGlobalJsonIsReadConcurrently_WritesAndRenamesAreNotBlocked()
	{
		var globalJsonPath = Path.Join(_root, "global.json");
		var renamedPath = Path.Join(_root, "global.json.bak");
		await File.WriteAllTextAsync(globalJsonPath, """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");

		using var stop = new CancellationTokenSource();
		var reads = 0;
		var reader = Task.Run(async () =>
		{
			while (!stop.IsCancellationRequested)
			{
				await GlobalJsonLocator.ParseGlobalJsonFileForUnoSdkAsync(globalJsonPath);
				Interlocked.Increment(ref reads);
			}
		});

		try
		{
			for (var i = 0; i < 500; i++)
			{
				File.WriteAllText(globalJsonPath, $$$"""{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.{{{i}}}"}}""");
				File.Move(globalJsonPath, renamedPath);
				File.Move(renamedPath, globalJsonPath);
			}
		}
		finally
		{
			stop.Cancel();
			await reader;
		}

		Volatile.Read(ref reads).Should().BePositive("the reader must have overlapped the writes");
	}
}
