using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// An app can pin the Uno.Sdk version in its <c>Sdk</c> attribute (<c>&lt;Project Sdk="Uno.Sdk/x.y.z"&gt;</c>) with no
/// <c>global.json</c>: NuGet resolves the SDK from the attribute alone, and the app restores and builds.
/// Runs the SDK packed from this repository, from a directory outside the repository, against a local feed.
/// </summary>
[TestClass]
public class Given_UnoSdkVersionInProject
{
	private static PackedUnoSdk? _sdk;

	private static PackedUnoSdk Sdk => _sdk ?? throw new InvalidOperationException("The SDK is packed in ClassInitialize.");

	[ClassInitialize]
	public static void PackSdk(TestContext _) => _sdk = PackedUnoSdk.Pack();

	[ClassCleanup]
	public static void DeleteSdk() => _sdk?.Dispose();

	[TestMethod]
	public void When_There_Is_No_GlobalJson_Then_The_App_Restores_And_Builds()
	{
		WithDirectory(directory =>
		{
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { PackedSdk = Sdk });

			app.Restore(app.Resolve()).Should().Contain($"Uno.WinUI/{Sdk.Version}");

			var result = app.Build();
			result.ExitCode.Should().Be(0, result.Output);
			result.Output.Should().NotContainAny(["UNOB0004", "UNOB0005"]);
		});
	}

	[TestMethod]
	public void When_UnoVersion_Is_Overridden_Then_UNOB0004_Points_At_The_Sdk_Attribute()
	{
		// Also shows the version check runs in the other tests' builds, so its absence there means something.
		WithDirectory(directory =>
		{
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { PackedSdk = Sdk });
			app.Restore(app.Resolve());

			var result = app.Build("-p:UnoVersion=1.0.0");
			result.ExitCode.Should().NotBe(0);
			result.Output.Should().Contain("UNOB0004").And.Contain("the project's Sdk attribute").And.NotContain("defined in global.json");
		});
	}

	[TestMethod]
	[DataRow(true, "0.0.1", DisplayName = "The project's version wins over global.json's")]
	[DataRow(false, null, DisplayName = "global.json applies when the project has no version")]
	public void When_GlobalJson_Pins_The_Sdk_Then_It_Applies_Only_Without_A_Version_In_The_Project(bool versionInProject, string? globalJsonVersion)
	{
		WithDirectory(directory =>
		{
			// A version that isn't on the feed: the app only resolves if NuGet ignores it.
			File.WriteAllText(Path.Join(directory, "global.json"),
				$$"""{ "msbuild-sdks": { "{{PackedUnoSdk.PackageId}}": "{{globalJsonVersion ?? Sdk.Version}}" } }""");
			var app = UnoSdkTestApp.Write(directory, "netX-desktop", new() { PackedSdk = Sdk, SdkVersionInProject = versionInProject });

			app.Restore(app.Resolve()).Should().Contain($"Uno.WinUI/{Sdk.Version}");
		});
	}

	private static void WithDirectory(Action<string> test)
		=> DotnetMSBuild.WithTempDirectory("uno-sdk-version-in-project-", directory =>
		{
			FindGlobalJsonAbove(directory).Should().BeNull("the app must build without a global.json; set TEMP to a folder with none above it");
			test(directory);
		});

	private static string? FindGlobalJsonAbove(string directory)
	{
		for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
		{
			var globalJson = Path.Join(current.FullName, "global.json");
			if (File.Exists(globalJson))
			{
				return globalJson;
			}
		}
		return null;
	}
}
