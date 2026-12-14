using System.IO.Compression;
using System.Xml.Linq;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// An offline NuGet feed of stub packages, with a NuGet.Config that makes it the only source for projects under
/// <c>directory</c>.
/// </summary>
internal sealed class LocalPackageFeed
{
	private readonly string _path;

	public LocalPackageFeed(string directory)
	{
		_path = Directory.CreateDirectory(Path.Join(directory, "feed")).FullName;
		new XDocument(new XElement("configuration",
			new XElement("packageSources", new XElement("clear"), new XElement("add", new XAttribute("key", "fixture"), new XAttribute("value", _path))),
			new XElement("packageSourceMapping", new XElement("clear")),
			new XElement("fallbackPackageFolders", new XElement("clear"))))
			.Save(Path.Join(directory, "NuGet.Config"));
	}

	public bool Contains(string id, string version) => File.Exists(PackagePath(id, version));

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
	}

	private string PackagePath(string id, string version) => Path.Join(_path, $"{id}.{version}.nupkg");
}
