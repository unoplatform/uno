using AwesomeAssertions;
using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Tests;

[TestClass]
public class Given_WorkspaceUnoSdkResolver
{
	private string _root = null!;

	[TestInitialize]
	public void CreateRoot() => _root = Directory.CreateTempSubdirectory("uno-sdk-workspace-").FullName;

	[TestCleanup]
	public void DeleteRoot()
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
	[Description("Reading the files in the background never blocks the user from saving or renaming them")]
	[DataRow("global.json")]
	[DataRow("App.csproj")]
	[DataRow("App.slnx")]
	[DataRow("App.sln")]
	public async Task When_A_File_Is_Read_Concurrently_Then_Writes_And_Renames_Are_Not_Blocked(string name)
	{
		File.WriteAllText(Path.Join(_root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"7.1.0"}}""");
		File.WriteAllText(Path.Join(_root, "App.csproj"), """<Project Sdk="Uno.Sdk" />""");
		File.WriteAllText(Path.Join(_root, "App.slnx"), """<Solution><Project Path="App.csproj" /></Solution>""");
		File.WriteAllText(Path.Join(_root, "App.sln"), """

			Microsoft Visual Studio Solution File, Format Version 12.00
			Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "App", "App.csproj", "{5B1D2C1E-6E0B-4E0E-9B7B-0B0F3C0E5A11}"
			EndProject
			Global
			EndGlobal
			""");
		var path = Path.Join(_root, name);
		var content = File.ReadAllText(path);
		var solution = Path.Join(_root, name.EndsWith(".sln", StringComparison.Ordinal) ? "App.sln" : "App.slnx");
		var resolver = new WorkspaceUnoSdkResolver(getEnvironmentVariable: _ => null);
		(await resolver.ResolveForSolutionAsync(solution)).WatchedFiles.Should().HaveCount(2, "the solution, project and global.json are all read");

		using var stop = new CancellationTokenSource();
		var reads = 0;
		var reader = Task.Run(async () =>
		{
			while (!stop.IsCancellationRequested)
			{
				await resolver.ResolveForSolutionAsync(solution);
				Interlocked.Increment(ref reads);
			}
		});

		try
		{
			for (var i = 0; i < 500; i++)
			{
				File.WriteAllText(path, content);
				File.Move(path, path + ".bak");
				File.Move(path + ".bak", path);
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
