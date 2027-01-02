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
	[DataRow("uno.winui@6.0.0, UNO.RESIZETIZER@1.0.0")]
	[DataRow("Uno.WinUi@6.0.0, uno.Resizetizer@1.0.0")]
	public void When_Implicit_Packages_Are_Pinned_Centrally_With_Another_Casing_Then_Those_Pins_Are_Removed(string packageVersions)
	{
		var task = Run(implicitPackages: ["Uno.WinUI", "Uno.Resizetizer"], $"{packageVersions}, Newtonsoft.Json@13.0.3");

		task.RemovePackageVersions.Select(x => x.ItemSpec).Should().BeEquivalentTo(PackageList.Parse(packageVersions).Select(pin => pin.Id));
		task.ImplicitPackages.Select(x => x.ItemSpec).Should().BeEquivalentTo("Uno.WinUI", "Uno.Resizetizer");
	}

	[TestMethod]
	[DataRow("Uno.WinUI", "Uno.WinUI@5.0.0, Uno.Resizetizer@1.0.0", null, null)]
	[DataRow("Uno.WinUI", "Uno.Resizetizer@1.0.0", "6.0.0", null)]
	[DataRow("Uno.WinUI", "Uno.Resizetizer@1.0.0", null, "6.0.0")]
	[DataRow("uno.winui", "Uno.WinUI@5.0.0, Uno.Resizetizer@1.0.0", null, null)]
	[DataRow("Uno.WinUI", "uno.winui@5.0.0, Uno.Resizetizer@1.0.0", null, null)]
	[DataRow("UNO.WINUI", "Uno.Resizetizer@1.0.0", "6.0.0", null)]
	[DataRow("uno.winui", "Uno.Resizetizer@1.0.0", null, "6.0.0")]
	public void When_The_User_References_An_Implicit_Package_Then_Their_Reference_And_Pin_Are_Kept(string referenceId, string packageVersions, string? version, string? versionOverride)
	{
		var reference = Item(referenceId);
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

	[TestMethod]
	[DataRow("Uno.WinUI")]
	[DataRow("uno.winui")]
	public void When_The_User_References_An_Implicit_Package_Without_A_Version_Then_It_Warns_And_Adds_None(string referenceId)
	{
		var engine = new RecordingBuildEngine();

		var task = Run(
			implicitPackages: ["Uno.WinUI", "Uno.Resizetizer"],
			packageVersions: "Uno.Resizetizer@1.0.0",
			packageReferences: [Item(referenceId)],
			engine);

		task.ImplicitPackages.Select(x => x.ItemSpec).Should().Equal("Uno.Resizetizer");
		engine.Warnings.Select(w => w.Message).Should().ContainSingle()
			.Which.Should().Contain($"'{referenceId}'").And.Contain("Add a version").And.NotContain("removing");
	}

	[TestMethod]
	public void When_An_Implicit_Package_Is_Listed_Twice_With_Another_Casing_Then_It_Is_Added_Once()
	{
		var task = Run(implicitPackages: ["Uno.WinUI", "uno.winui"], packageVersions: "Uno.WinUI@6.0.0");

		task.ImplicitPackages.Select(x => x.ItemSpec).Should().Equal("Uno.WinUI");
		task.RemovePackageVersions.Select(x => x.ItemSpec).Should().Equal("Uno.WinUI");
	}

	/// <param name="packageVersions">The central pins, as <c>Package.Id@Version, …</c> (see <see cref="PackageList"/>).</param>
	/// <param name="engine">Pass one to check the warnings yourself; otherwise the run must log none.</param>
	private static ImplicitPackagesResolver_v0 Run(string[] implicitPackages, string packageVersions, ITaskItem[]? packageReferences = null, RecordingBuildEngine? engine = null)
	{
		BuiltUnoSdk.EnsurePackageManifest();
		var recording = engine ?? new RecordingBuildEngine();
		var task = new ImplicitPackagesResolver_v0
		{
			BuildEngine = recording,
			OutputType = "Exe",
			IntermediateOutput = Path.GetTempPath(),
			TargetFramework = BuiltUnoSdk.TargetFramework("netX-desktop"),
			ImplicitPackageReferences = [.. implicitPackages.Select(id => Item(id, ("ProjectSystem", "true")))],
			PackageReferences = packageReferences ?? [],
			PackageVersions = [.. PackageList.Parse(packageVersions).Select(pin => Item(pin.Id, ("Version", pin.Version)))],
		};

		task.Execute().Should().BeTrue(string.Join(Environment.NewLine, recording.Errors.Select(e => e.Message)));
		if (engine is null)
		{
			recording.Warnings.Should().BeEmpty();
		}
		return task;
	}
}
