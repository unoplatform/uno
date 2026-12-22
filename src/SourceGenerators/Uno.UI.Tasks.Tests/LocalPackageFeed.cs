using System.IO.Compression;
using System.Xml.Linq;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// An offline NuGet feed of stub packages, with a NuGet.Config that makes it the only source for projects under
/// <c>directory</c>, and <see cref="PackagesFolder"/> their global packages folder.
/// </summary>
internal sealed class LocalPackageFeed
{
	private readonly string _path;

	public LocalPackageFeed(string directory)
	{
		_path = Directory.CreateDirectory(Path.Join(directory, "feed")).FullName;
		PackagesFolder = Path.Join(directory, "packages");
		new XDocument(new XElement("configuration",
			new XElement("config", new XElement("add", new XAttribute("key", "globalPackagesFolder"), new XAttribute("value", PackagesFolder))),
			new XElement("packageSources", new XElement("clear"), new XElement("add", new XAttribute("key", "fixture"), new XAttribute("value", _path))),
			new XElement("packageSourceMapping", new XElement("clear")),
			new XElement("fallbackPackageFolders", new XElement("clear"))))
			.Save(Path.Join(directory, "NuGet.Config"));
	}

	/// <summary>
	/// Where restore, and the SDK resolver, extract packages. Also set <c>NUGET_PACKAGES</c> to it for msbuild, which
	/// otherwise wins over the NuGet.Config setting.
	/// </summary>
	public string PackagesFolder { get; }

	public bool Contains(string id, string version) => File.Exists(PackagePath(id, version));

	/// <summary>Adds a package built elsewhere, e.g. the packed Uno.Sdk.</summary>
	public void AddPackage(string nupkg) => File.Copy(nupkg, Path.Join(_path, Path.GetFileName(nupkg)), overwrite: true);

	public void WritePackage(string id, string version, params (string Id, string Range)[] dependencies)
	{
		using var archive = ZipFile.Open(PackagePath(id, version), ZipArchiveMode.Create);
		var metadata = new XElement("metadata", new XElement("id", id), new XElement("version", version),
			new XElement("authors", "Uno SDK test fixture"), new XElement("description", "Offline restore fixture"));
		if (dependencies.Length > 0)
		{
			metadata.Add(new XElement("dependencies", dependencies.Select(dependency =>
				new XElement("dependency", new XAttribute("id", dependency.Id), new XAttribute("version", dependency.Range)))));
		}
		using (var stream = archive.CreateEntry(id + ".nuspec").Open())
		{
			new XDocument(new XElement("package", metadata)).Save(stream);
		}
		archive.CreateEntry("lib/netstandard2.0/_._");
		// A tools folder makes NuGet define the package's Pkg* path property, as the real Uno.WinUI's does.
		archive.CreateEntry("tools/_._");
	}

	private string PackagePath(string id, string version) => Path.Join(_path, $"{id}.{version}.nupkg");
}
