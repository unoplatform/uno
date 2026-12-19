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
			var app = UnoSdkTestApp.Write(directory, targetFrameworks, new()
			{
				CentralVersions = true,
				Pins = $"Uno.WinUI@{PinnedVersion}, Uno.Resizetizer@{PinnedVersion}, Newtonsoft.Json@13.0.3",
				References = [new XElement("PackageReference", new XAttribute("Include", "Newtonsoft.Json"))],
			});

			var libraries = app.Restore(app.Resolve());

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
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { CentralVersions = true, Pins = $"{Navigation}@{PinnedVersion}", UnoFeatures = "Navigation" });

			var resolved = app.Resolve();
			var sdkVersion = resolved.Should().ContainSingle(item => item.Kind == "PackageReference" && item.Id == Navigation, "the navigation feature brings it in")
				.Which.Version;
			sdkVersion.Should().NotBeNull().And.NotBe(PinnedVersion);

			var libraries = app.Restore(resolved);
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
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { CentralVersions = centralVersions, Pins = $"Uno.WinUI@{PinnedVersion}", References = [reference] });

			var resolved = app.Resolve();
			resolved.Where(item => item.Kind == "PackageReference" && item.Id == "Uno.WinUI").Should().ContainSingle()
				.Which.IsImplicitlyDefined.Should().BeFalse("the SDK must not add its own reference next to the user's");

			var libraries = app.Restore(resolved);
			libraries.Should().Contain($"Uno.WinUI/{expected}");
		});
	}

	[TestMethod]
	[DataRow(false, "1.0.0", "2.0.0")]
	[DataRow(true, "3.0.0", "3.0.0")]
	[DataRow(true, "1.0.0", null)]
	public void When_A_Dependency_Of_An_Implicit_Package_Is_Pinned_Centrally_Then_NuGet_Applies_The_Pin(bool transitivePinning, string pinnedVersion, string? expected)
	{
		const string Dependency = "Uno.Fixture.Dependency";
		WithDirectory(directory =>
		{
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { CentralVersions = true, Pins = $"{Dependency}@{pinnedVersion}", TransitivePinning = transitivePinning });

			var resolved = app.Resolve();
			resolved.Should().ContainSingle(item => item.Kind == "PackageVersion" && item.Id == Dependency)
				.Which.Version.Should().Be(pinnedVersion, "the SDK only drops the pins on the packages it adds itself");

			var result = app.TryRestore(resolved, feed =>
			{
				feed.WritePackage("Uno.WinUI", BuiltUnoSdk.UnoVersion, (Dependency, "2.0.0"));
				feed.WritePackage(Dependency, "2.0.0");
			});
			if (expected is null)
			{
				result.ExitCode.Should().NotBe(0);
				result.Output.Should().Contain("NU1109", "a transitive pin below what Uno.WinUI needs is a downgrade");
				return;
			}

			var libraries = app.AssertRestored(result);
			libraries.Should().Contain($"{Dependency}/{expected}");
			libraries.Should().Contain($"Uno.WinUI/{BuiltUnoSdk.UnoVersion}");
		});
	}

	private static void WithDirectory(Action<string> test)
		=> DotnetMSBuild.WithTempDirectory("uno-sdk-central-versions-", test);
}
