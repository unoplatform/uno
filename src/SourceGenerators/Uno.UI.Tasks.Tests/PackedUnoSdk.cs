using System.IO.Compression;
using System.Xml.Linq;
using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// The Uno.Sdk package packed from this repository into a temp folder, for tests that resolve the SDK as an app does,
/// through <c>&lt;Project Sdk="Uno.Sdk.Private/x.y.z"&gt;</c>.
/// </summary>
internal sealed class PackedUnoSdk : IDisposable
{
	public const string PackageId = "Uno.Sdk.Private";

	private readonly string _directory;

	private PackedUnoSdk(string directory, string package, string version)
	{
		_directory = directory;
		Package = package;
		Version = version;
	}

	/// <summary>The <c>.nupkg</c> path.</summary>
	public string Package { get; }

	/// <summary>The package version, which is also the Uno version it pins.</summary>
	public string Version { get; }

	/// <summary>
	/// Builds and packs <c>Uno.Sdk.csproj</c> with its own output folders, so it races with no other build of it, and
	/// with <c>UnoSdkDeleteCachedPackage=false</c>, so it leaves the NuGet cache alone.
	/// </summary>
	public static PackedUnoSdk Pack()
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-pack-").FullName;
		var feed = Path.Join(directory, "feed") + Path.DirectorySeparatorChar;
		var obj = Path.Join(directory, "obj") + Path.DirectorySeparatorChar;
		var result = DotnetMSBuild.Run(RepositoryPaths.Root,
		[
			RepositoryPaths.Get("src", "Uno.Sdk", "Uno.Sdk.csproj"),
			// Build, not Pack: with GeneratePackageOnBuild, Pack expects the build output to exist already.
			"-t:Build",
			"-p:UnoSdkDeleteCachedPackage=false",
			// The SDK compiles from a copy in obj: out of the repository, no .editorconfig applies and IDE0055 fails the build.
			"-p:RunAnalyzersDuringBuild=false",
			$"-p:PackageOutputPath={feed}",
			$"-p:OutputPath={Path.Join(directory, "bin")}{Path.DirectorySeparatorChar}",
			$"-p:IntermediateOutputPath={obj}",
			$"-p:NuspecOutputPath={obj}",
		]);
		result.ExitCode.Should().Be(0, result.Output);

		var package = Directory.GetFiles(feed, $"{PackageId}.*.nupkg").Should().ContainSingle().Subject;
		return new PackedUnoSdk(directory, package, ReadVersion(package));
	}

	public void Dispose() => DotnetMSBuild.TryDeleteDirectory(_directory);

	private static string ReadVersion(string package)
	{
		using var archive = ZipFile.OpenRead(package);
		using var nuspec = archive.GetEntry($"{PackageId}.nuspec")!.Open();
		var metadata = XDocument.Load(nuspec).Root!.Elements().Single(element => element.Name.LocalName == "metadata");
		return metadata.Elements().Single(element => element.Name.LocalName == "version").Value;
	}
}
