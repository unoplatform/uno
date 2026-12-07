using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// Central package management and the Uno.Sdk implicit packages coexist at restore: a central pin on an implicit
/// package is dropped (no NU1009), and a package the user references themselves is left to them.
/// Runs the SDK from source with the task assembly built from this repository, against a local feed of stub packages.
/// </summary>
[TestClass]
public class Given_UnoSdkCentralPackageVersions
{
	private const string PinnedVersion = "6.0.0";

	[TestMethod]
	[DataRow("netX-desktop")]
	[DataRow("netX-desktop;netX")]
	public void When_An_Implicit_Package_Is_Pinned_Centrally_Then_Restore_Uses_The_Sdk_Version(string targetFrameworks)
	{
		WithDirectory(directory =>
		{
			var app = WriteApp(directory, targetFrameworks, centralVersions: true,
				pins: $"Uno.WinUI@{PinnedVersion}, Uno.Resizetizer@{PinnedVersion}, Newtonsoft.Json@13.0.3",
				references: [new XElement("PackageReference", new XAttribute("Include", "Newtonsoft.Json"))]);

			var libraries = Restore(directory, app, Resolve(app));

			libraries.Should().Contain($"Uno.WinUI/{BuiltUnoSdk.UnoVersion}");
			libraries.Should().Contain(library => library.StartsWith("Uno.Resizetizer/", StringComparison.Ordinal), "the second pinned implicit package must still be restored");
			libraries.Should().Contain("Newtonsoft.Json/13.0.3", "pins on the user's own packages are kept");
		});
	}

	[TestMethod]
	public void When_An_Extensions_Package_Is_Pinned_Centrally_Then_Restore_Uses_The_Sdk_Version()
	{
		const string Navigation = "Uno.Extensions.Navigation.WinUI";
		WithDirectory(directory =>
		{
			var app = WriteApp(directory, "netX-desktop", centralVersions: true, pins: $"{Navigation}@{PinnedVersion}", references: [], unoFeatures: "Navigation");

			var resolved = Resolve(app);
			var sdkVersion = resolved.Should().ContainSingle(item => item.Kind == "PackageReference" && item.Id == Navigation, "the navigation feature brings it in")
				.Which.Version;
			sdkVersion.Should().NotBeNull().And.NotBe(PinnedVersion);

			var libraries = Restore(directory, app, resolved);
			libraries.Should().Contain($"{Navigation}/{sdkVersion}");
		});
	}

	[TestMethod]
	[DataRow(true, null, null, PinnedVersion)]
	[DataRow(true, "VersionOverride", "6.0.1", "6.0.1")]
	[DataRow(false, "Version", "6.0.2", "6.0.2")]
	public void When_The_User_References_An_Implicit_Package_Then_Their_Version_Wins(bool centralVersions, string? attribute, string? version, string expected)
	{
		WithDirectory(directory =>
		{
			var reference = new XElement("PackageReference", new XAttribute("Include", "Uno.WinUI"));
			if (attribute is not null)
			{
				reference.Add(new XAttribute(attribute, version!));
			}
			var app = WriteApp(directory, "netX-desktop", centralVersions, pins: $"Uno.WinUI@{PinnedVersion}", references: [reference]);

			var resolved = Resolve(app);
			resolved.Where(item => item.Kind == "PackageReference" && item.Id == "Uno.WinUI").Should().ContainSingle()
				.Which.IsImplicitlyDefined.Should().BeFalse("the SDK must not add its own reference next to the user's");

			var libraries = Restore(directory, app, resolved);
			libraries.Should().Contain($"Uno.WinUI/{expected}");
		});
	}

	/// <param name="targetFrameworks">Semicolon-separated, with <c>netX</c> standing for the test host's .NET version.</param>
	/// <param name="pins">The central pins, as <c>Package.Id@Version, …</c> (see <see cref="PackageList"/>).</param>
	/// <param name="unoFeatures">The project's <c>UnoFeatures</c>, if any.</param>
	private static App WriteApp(string directory, string targetFrameworks, bool centralVersions, string pins, XElement[] references, string? unoFeatures = null)
	{
		var app = Directory.CreateDirectory(Path.Join(directory, "App")).FullName;
		if (centralVersions)
		{
			new XDocument(new XElement("Project",
				new XElement("PropertyGroup", new XElement("ManagePackageVersionsCentrally", "true")),
				new XElement("ItemGroup", PackageList.Parse(pins).Select(pin => new XElement("PackageVersion", new XAttribute("Include", pin.Id), new XAttribute("Version", pin.Version))))))
				.Save(Path.Join(app, "Directory.Packages.props"));
		}

		var frameworks = targetFrameworks.Split(';').Select(BuiltUnoSdk.TargetFramework).ToArray();
		var project = Path.Join(app, "App.csproj");
		new XDocument(new XElement("Project",
			BuiltUnoSdk.UsingTasks(),
			new XElement("Import", new XAttribute("Project", RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.props"))),
			new XElement("PropertyGroup",
				new XElement(frameworks.Length == 1 ? "TargetFramework" : "TargetFrameworks", string.Join(';', frameworks)),
				new XElement("OutputType", "Exe"),
				new XElement("UnoSingleProject", "true"),
				unoFeatures is null ? null : new XElement("UnoFeatures", unoFeatures),
				new XElement("NuGetAudit", "false"),
				new XElement("RestorePackagesPath", Path.Join(directory, "packages"))),
			new XElement("ItemGroup", references),
			new XElement("Import", new XAttribute("Project", RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.targets")))))
			.Save(project);
		return new App(project, frameworks);
	}

	/// <summary>The package references and central versions each target framework has once the SDK added its own.</summary>
	private static PackageItem[] Resolve(App app)
		=> [.. app.TargetFrameworks.SelectMany(targetFramework =>
		{
			// From the repository root, so its global.json picks the SDK.
			var result = DotnetMSBuild.Run(RepositoryPaths.Root,
				[app.Project, $"-p:TargetFramework={targetFramework}", "-t:UnoImplicitPackages", "-getItem:PackageReference", "-getItem:PackageVersion"]);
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

	/// <summary>Restores against a feed holding a stub of every package version the project could ask for.</summary>
	private static string[] Restore(string directory, App app, PackageItem[] resolved)
	{
		var feed = new LocalPackageFeed(directory);
		foreach (var package in resolved.Where(p => p.Version is not null).DistinctBy(p => (p.Id, p.Version)))
		{
			feed.WritePackage(package.Id, package.Version!);
		}

		var result = DotnetMSBuild.Run(RepositoryPaths.Root, [app.Project, "-t:Restore", "-p:RestoreForce=true"]);
		result.ExitCode.Should().Be(0, result.Output);
		result.Output.Should().NotContainAny(["NU1008", "NU1009", "NU1010", "NU1011", "NU1504"]);

		using var assets = JsonDocument.Parse(File.ReadAllText(Path.Join(Path.GetDirectoryName(app.Project)!, "obj", "project.assets.json")));
		return [.. assets.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name)];
	}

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

	private static void WithDirectory(Action<string> test)
		=> DotnetMSBuild.WithTempDirectory("uno-sdk-central-versions-", test);

	private record App(string Project, string[] TargetFrameworks);

	private record PackageItem(string Kind, string Id, string? Version, bool IsImplicitlyDefined);
}
