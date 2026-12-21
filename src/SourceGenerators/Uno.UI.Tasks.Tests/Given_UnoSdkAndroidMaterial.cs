using System.Text.Json;
using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// Nothing in Uno Platform uses Google Material or SwipeRefreshLayout, so an Android head gets neither by default.
/// Material stays for a head whose Android resources name it, so an app with a Material <c>AppTheme</c> still builds.
/// </summary>
[TestClass]
public class Given_UnoSdkAndroidMaterial
{
	private const string Material = "Xamarin.Google.Android.Material";
	private const string AppCompatTheme = """<style name="AppTheme" parent="Theme.AppCompat.Light.NoActionBar" />""";

	[TestMethod]
	public void When_Resources_Use_An_AppCompat_Theme_Then_Material_Is_Not_Referenced()
		=> Evaluate(AppCompatTheme).Should().Contain("Xamarin.AndroidX.AppCompat").And.NotContain(Material);

	[TestMethod]
	[DataRow("""<style name="AppTheme" parent="Theme.MaterialComponents.Light" />""")]
	[DataRow("""<style name="AppTheme" parent="Theme.Material3.DayNight.NoActionBar" />""")]
	[DataRow("""<style name="Fab" parent="Widget.MaterialComponents.FloatingActionButton" />""")]
	[DataRow("""<com.google.android.material.button.MaterialButton />""")]
	public void When_Resources_Use_Material_Then_Material_Is_Referenced(string resource)
		=> Evaluate(resource).Should().Contain(Material);

	[TestMethod]
	public void When_The_Project_Is_A_Library_Then_Material_Is_Not_Referenced()
		=> Evaluate("""<style name="AppTheme" parent="Theme.MaterialComponents.Light" />""", outputType: "Library").Should().NotContain(Material);

	[TestMethod]
	public void When_Building_An_Android_Head_Then_SwipeRefreshLayout_Is_Not_Referenced()
		=> Evaluate(AppCompatTheme).Should().NotContain("Xamarin.AndroidX.SwipeRefreshLayout");

	private static string[] Evaluate(string resource, string outputType = "Exe")
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-android-material-").FullName;
		try
		{
			File.WriteAllText(Path.Join(directory, "Styles.xml"), $"<resources>{resource}</resources>");
			File.WriteAllText(Path.Join(directory, "icon.png"), "not xml");

			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<PropertyGroup>
						<TargetFramework>{BuiltUnoSdk.TargetFramework("netX-android")}</TargetFramework>
						<OutputType>{outputType}</OutputType>
						<UnoSingleProject>true</UnoSingleProject>
					</PropertyGroup>
					<ItemGroup>
						<AndroidResource Include="Styles.xml;icon.png" />
					</ItemGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.Common.targets")}" />
					<!-- Runs the hooks on the real target's name without loading the packaged SDK task assembly. -->
					<Target Name="UnoImplicitPackages" />
				</Project>
				""");

			// From the repository root, so its global.json picks the SDK.
			var result = DotnetMSBuild.Run(RepositoryPaths.Root,
				[projectPath, "-t:UnoImplicitPackages", "-getItem:_UnoProjectSystemPackageReference"]);
			result.ExitCode.Should().Be(0, result.Output);

			using var json = JsonDocument.Parse(result.StandardOutput);
			return json.RootElement.GetProperty("Items").GetProperty("_UnoProjectSystemPackageReference")
				.EnumerateArray()
				.Select(item => item.GetProperty("Identity").GetString()!)
				.ToArray();
		}
		finally
		{
			DotnetMSBuild.TryDeleteDirectory(directory);
		}
	}
}
