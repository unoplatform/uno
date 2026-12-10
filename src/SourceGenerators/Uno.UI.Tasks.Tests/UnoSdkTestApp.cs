using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// A single-project Uno app written to a test directory, with an offline feed of stub packages, which the tests
/// evaluate, restore and build with <c>dotnet msbuild</c> out of process.
/// </summary>
/// <remarks>
/// By default the app imports the SDK from this repository's source tree, and msbuild runs from the repository root.
/// With <see cref="UnoSdkTestAppOptions.PackedSdk"/>, it resolves the packed SDK from the feed through its
/// <c>Sdk</c> attribute instead, and msbuild runs from the test directory, outside the repository.
/// </remarks>
internal sealed class UnoSdkTestApp
{
	private readonly string _workingDirectory;

	private UnoSdkTestApp(string project, string[] targetFrameworks, LocalPackageFeed feed, string workingDirectory)
	{
		Project = project;
		TargetFrameworks = targetFrameworks;
		Feed = feed;
		_workingDirectory = workingDirectory;
	}

	public string Project { get; }

	public string[] TargetFrameworks { get; }

	/// <summary>The feed the app restores from, and its only package source.</summary>
	public LocalPackageFeed Feed { get; }

	/// <summary>Writes <c>App/App.csproj</c> under <paramref name="directory"/>, with the feed next to it.</summary>
	/// <param name="targetFrameworks">Semicolon-separated, with <c>netX</c> standing for the test host's .NET version.</param>
	public static UnoSdkTestApp Write(string directory, string targetFrameworks, UnoSdkTestAppOptions? options = null)
	{
		options ??= new();
		var feed = new LocalPackageFeed(directory);
		var app = Directory.CreateDirectory(Path.Join(directory, "App")).FullName;
		if (options.CentralVersions)
		{
			new XDocument(new XElement("Project",
				new XElement("PropertyGroup",
					new XElement("ManagePackageVersionsCentrally", "true"),
					options.TransitivePinning ? new XElement("CentralPackageTransitivePinningEnabled", "true") : null),
				new XElement("ItemGroup", PackageList.Parse(options.Pins).Select(pin => new XElement("PackageVersion", new XAttribute("Include", pin.Id), new XAttribute("Version", pin.Version))))))
				.Save(Path.Join(app, "Directory.Packages.props"));
		}

		var frameworks = targetFrameworks.Split(';').Select(BuiltUnoSdk.TargetFramework).ToArray();
		var project = Path.Join(app, "App.csproj");
		var content = new XElement("Project",
			new XElement("PropertyGroup",
				new XElement(frameworks.Length == 1 ? "TargetFramework" : "TargetFrameworks", string.Join(';', frameworks)),
				new XElement("OutputType", "Exe"),
				new XElement("UnoSingleProject", "true"),
				options.UnoFeatures is null ? null : new XElement("UnoFeatures", options.UnoFeatures),
				new XElement("NuGetAudit", "false"),
				new XElement("RestorePackagesPath", feed.PackagesFolder)),
			new XElement("ItemGroup", options.References));
		File.WriteAllText(Path.Join(app, "Program.cs"), "static class Program { static void Main() { } }");

		if (options.PackedSdk is { } sdk)
		{
			feed.AddPackage(sdk.Package);
			content.Add(new XAttribute("Sdk", options.SdkVersionInProject ? $"{PackedUnoSdk.PackageId}/{sdk.Version}" : PackedUnoSdk.PackageId));
			new XDocument(content).Save(project);
			return new UnoSdkTestApp(project, frameworks, feed, directory);
		}

		content.AddFirst(
			BuiltUnoSdk.UsingTasks(),
			new XElement("Import", new XAttribute("Project", RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.props"))));
		content.Add(new XElement("Import", new XAttribute("Project", RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.targets"))));
		new XDocument(content).Save(project);
		// From the repository root, so its global.json picks the SDK.
		return new UnoSdkTestApp(project, frameworks, feed, RepositoryPaths.Root);
	}

	/// <summary>The package references and central versions each target framework has once the SDK added its own.</summary>
	public PackageItem[] Resolve()
		=> [.. TargetFrameworks.SelectMany(targetFramework =>
		{
			var result = Run([Project, $"-p:TargetFramework={targetFramework}", "-t:UnoImplicitPackages", "-getItem:PackageReference", "-getItem:PackageVersion"]);
			result.ExitCode.Should().Be(0, result.Output);
			result.Output.Should().NotContain("has no available version", "a package missing from packages.json would be looked up on nuget.org");

			using var json = ParseOutput(result);
			var items = json.RootElement.GetProperty("Items");
			return ((string[])["PackageReference", "PackageVersion"]).SelectMany(kind => items.TryGetProperty(kind, out var array)
				? array.EnumerateArray().Select(item => new PackageItem(kind,
					item.GetProperty("Identity").GetString()!,
					Metadata(item, "VersionOverride") ?? Metadata(item, "Version"),
					Metadata(item, "IsImplicitlyDefined") == "True")).ToArray()
				: []).ToArray();
		})];

	/// <returns>The restored libraries, as <c>Package.Id/Version</c>.</returns>
	public string[] Restore(PackageItem[] resolved)
		=> AssertRestored(TryRestore(resolved));

	/// <summary>
	/// Restores against a feed holding a stub of every package version the project could ask for, after the ones
	/// <paramref name="seed"/> writes (e.g. with dependencies).
	/// </summary>
	public DotnetMSBuild.Result TryRestore(PackageItem[] resolved, Action<LocalPackageFeed>? seed = null)
	{
		seed?.Invoke(Feed);
		var missing = resolved
			.Where(p => p.Version is not null)
			.DistinctBy(p => (p.Id, p.Version))
			.Where(p => !Feed.Contains(p.Id, p.Version!));
		foreach (var package in missing)
		{
			Feed.WritePackage(package.Id, package.Version!);
		}

		return Run([Project, "-t:Restore", "-p:RestoreForce=true"]);
	}

	/// <returns>The restored libraries, as <c>Package.Id/Version</c>.</returns>
	public string[] AssertRestored(DotnetMSBuild.Result result)
	{
		result.ExitCode.Should().Be(0, result.Output);
		result.Output.Should().NotContainAny(["NU1008", "NU1009", "NU1010", "NU1011", "NU1504"]);

		using var assets = JsonDocument.Parse(File.ReadAllText(Path.Join(Path.GetDirectoryName(Project)!, "obj", "project.assets.json")));
		return [.. assets.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name)];
	}

	/// <summary>Builds the app, once restored.</summary>
	public DotnetMSBuild.Result Build(params string[] arguments)
		=> Run([Project, "-t:Build", .. arguments]);

	private DotnetMSBuild.Result Run(IEnumerable<string> arguments)
		=> DotnetMSBuild.Run(_workingDirectory, arguments, new Dictionary<string, string> { ["NUGET_PACKAGES"] = Feed.PackagesFolder });

	private static JsonDocument ParseOutput(DotnetMSBuild.Result result)
	{
		try
		{
			return JsonDocument.Parse(result.StandardOutput);
		}
		catch (JsonException e)
		{
			throw new InvalidOperationException($"msbuild did not print JSON:{Environment.NewLine}{result.Output}", e);
		}
	}

	private static string? Metadata(JsonElement item, string name)
		=> item.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text ? text : null;

	public record PackageItem(string Kind, string Id, string? Version, bool IsImplicitlyDefined);
}

internal sealed record UnoSdkTestAppOptions
{
	/// <summary>Whether the app turns on central package management, with <see cref="Pins"/> as its central versions.</summary>
	public bool CentralVersions { get; init; }

	/// <summary>The central pins, as <c>Package.Id@Version, …</c> (see <see cref="PackageList"/>).</summary>
	public string Pins { get; init; } = "";

	/// <summary>Whether the central pins also apply to transitive packages.</summary>
	public bool TransitivePinning { get; init; }

	/// <summary>The project's own items, e.g. <c>PackageReference</c>s.</summary>
	public XElement[] References { get; init; } = [];

	/// <summary>The project's <c>UnoFeatures</c>, if any.</summary>
	public string? UnoFeatures { get; init; }

	/// <summary>The packed SDK to resolve through the project's <c>Sdk</c> attribute, rather than importing the source tree's.</summary>
	public PackedUnoSdk? PackedSdk { get; init; }

	/// <summary>
	/// With <see cref="PackedSdk"/>, whether the <c>Sdk</c> attribute carries the version (<c>Uno.Sdk.Private/x.y.z</c>)
	/// or leaves it to <c>global.json</c>.
	/// </summary>
	public bool SdkVersionInProject { get; init; } = true;
}
