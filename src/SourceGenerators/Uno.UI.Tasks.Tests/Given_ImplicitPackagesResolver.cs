using AwesomeAssertions;
using Microsoft.Build.Framework;
using Uno.Sdk.Tasks;
using static Uno.UI.Tasks.Tests.PackageCacheFixture;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// With central package management, the resolver hands back the user's <c>PackageVersion</c> items that its implicit
/// references would collide with (NU1009), and only those.
/// </summary>
[TestClass]
public class Given_ImplicitPackagesResolver
{
	[TestMethod]
	public void When_Implicit_Packages_Are_Pinned_Centrally_Then_Only_Those_Pins_Are_Removed()
	{
		var task = Run(
			implicitPackages: ["Uno.WinUI", "Uno.Resizetizer"],
			packageVersions: """
				Uno.WinUI@6.0.0
				Uno.Resizetizer@1.0.0
				Newtonsoft.Json@13.0.3
				""");

		task.RemovePackageVersions.Select(x => x.ItemSpec).Should().BeEquivalentTo("Uno.WinUI", "Uno.Resizetizer");
		task.ImplicitPackages.Select(x => x.ItemSpec).Should().BeEquivalentTo("Uno.WinUI", "Uno.Resizetizer");
		task.ImplicitPackages.Single(x => x.ItemSpec == "Uno.WinUI").GetMetadata("Version").Should().Be(BuiltUnoSdk.UnoVersion);
	}

	[TestMethod]
	public void When_No_Implicit_Package_Is_Pinned_Then_No_Pin_Is_Removed()
	{
		var task = Run(implicitPackages: ["Uno.WinUI"], packageVersions: "Newtonsoft.Json@13.0.3");

		task.RemovePackageVersions.Should().BeEmpty();
		task.ImplicitPackages.Select(x => x.ItemSpec).Should().Equal("Uno.WinUI");
	}

	[TestMethod]
	[DataRow("Uno.WinUI@5.0.0, Uno.Resizetizer@1.0.0", null, null)]
	[DataRow("Uno.Resizetizer@1.0.0", "6.0.0", null)]
	[DataRow("Uno.Resizetizer@1.0.0", null, "6.0.0")]
	public void When_The_User_References_An_Implicit_Package_Then_Their_Reference_And_Pin_Are_Kept(string packageVersions, string? version, string? versionOverride)
	{
		var reference = Item("Uno.WinUI");
		if (version is not null)
		{
			reference.SetMetadata("Version", version);
		}
		if (versionOverride is not null)
		{
			reference.SetMetadata("VersionOverride", versionOverride);
		}

		var task = Run(
			implicitPackages: ["Uno.WinUI", "Uno.Resizetizer"],
			packageVersions,
			packageReferences: [reference]);

		task.ImplicitPackages.Select(x => x.ItemSpec).Should().Equal("Uno.Resizetizer");
		task.RemovePackageVersions.Select(x => x.ItemSpec).Should().Equal("Uno.Resizetizer");
	}

	/// <param name="packageVersions">The central pins, as <c>Package.Id@Version, …</c> (see <see cref="PackageList"/>).</param>
	private static ImplicitPackagesResolver_v0 Run(string[] implicitPackages, string packageVersions, ITaskItem[]? packageReferences = null)
	{
		BuiltUnoSdk.EnsurePackageManifest();
		var engine = new RecordingBuildEngine();
		var task = new ImplicitPackagesResolver_v0
		{
			BuildEngine = engine,
			OutputType = "Exe",
			IntermediateOutput = Path.GetTempPath(),
			TargetFramework = BuiltUnoSdk.TargetFramework("netX-desktop"),
			ImplicitPackageReferences = [.. implicitPackages.Select(id => Item(id, ("ProjectSystem", "true")))],
			PackageReferences = packageReferences ?? [],
			PackageVersions = [.. PackageList.Parse(packageVersions).Select(pin => Item(pin.Id, ("Version", pin.Version)))],
		};

		task.Execute().Should().BeTrue(string.Join(Environment.NewLine, engine.Errors.Select(e => e.Message)));
		engine.Warnings.Should().BeEmpty();
		return task;
	}
}
