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
	[DataRow("""<style name="Tabs" parent="Widget.Design.TabLayout" />""")]
	[DataRow("""<style name="Input" parent="ThemeOverlay.Design.TextInputEditText" />""")]
	[DataRow("""<style name="Tab" parent="TextAppearance.Design.Tab" />""")]
	public void When_Resources_Use_Material_Then_Material_Is_Referenced(string resource)
		=> Evaluate(resource).Should().Contain(Material);

	[TestMethod]
	public void When_An_Axml_Layout_Uses_Material_Then_Material_Is_Referenced()
		=> Evaluate(AppCompatTheme, layout: ("Main.axml", "<com.google.android.material.button.MaterialButton />")).Should().Contain(Material);

	[TestMethod]
	public void When_The_Manifest_Names_A_Material_Theme_Then_Material_Is_Referenced()
		=> Evaluate(AppCompatTheme, manifest: """<manifest><application android:theme="@style/Theme.MaterialComponents.Light" /></manifest>""").Should().Contain(Material);

	[TestMethod]
	public void When_Resources_Use_The_Platform_Material_Theme_Then_Material_Is_Not_Referenced()
		=> Evaluate("""<style name="AppTheme" parent="@android:style/Theme.Material.Light" />""").Should().NotContain(Material);

	[TestMethod]
	public void When_An_App_Style_Only_Has_Material_In_Its_Name_Then_Material_Is_Not_Referenced()
		=> Evaluate("""<style name="MyMaterialish" parent="Theme.AppCompat.Light.NoActionBar" />""").Should().NotContain(Material);

	[TestMethod]
	public void When_There_Is_No_Xml_Resource_And_No_Manifest_Then_Material_Is_Not_Referenced()
		=> Evaluate(resource: null).Should().Contain("Xamarin.AndroidX.AppCompat").And.NotContain(Material);

	[TestMethod]
	public void When_The_Project_References_Material_Itself_Then_It_Is_Not_Referenced_Twice()
		=> Evaluate("""<style name="AppTheme" parent="Theme.Material3.DayNight" />""", packageReference: $"""<PackageReference Include="{Material}" Version="1.12.0.5" />""")
			.Should().ContainSingle(package => package == Material);

	[TestMethod]
	public void When_A_Resource_File_Is_Missing_Then_Material_Is_Not_Referenced()
		=> Evaluate(AppCompatTheme, layout: ("Missing.xml", null)).Should().NotContain(Material);

	[TestMethod]
	public void When_The_Project_Is_A_Library_Then_Material_Is_Not_Referenced()
		=> Evaluate("""<style name="AppTheme" parent="Theme.MaterialComponents.Light" />""", outputType: "Library").Should().NotContain(Material);

	[TestMethod]
	public void When_Building_An_Android_Head_Then_SwipeRefreshLayout_Is_Not_Referenced()
		=> Evaluate(AppCompatTheme).Should().NotContain("Xamarin.AndroidX.SwipeRefreshLayout");

	private static string[] Evaluate(string? resource, string outputType = "Exe", (string Name, string? Content)? layout = null, string? manifest = null, string? packageReference = null)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-android-material-").FullName;
		try
		{
			if (resource is not null)
			{
				File.WriteAllText(Path.Join(directory, "Styles.xml"), $"<resources>{resource}</resources>");
			}

			File.WriteAllText(Path.Join(directory, "icon.png"), "not xml");
			if (layout?.Content is { } layoutContent)
			{
				File.WriteAllText(Path.Join(directory, layout.Value.Name), layoutContent);
			}

			if (manifest is not null)
			{
				File.WriteAllText(Path.Join(directory, "AndroidManifest.xml"), manifest);
			}

			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					{string.Concat(BuiltUnoSdk.UsingTasks())}
					<PropertyGroup>
						<TargetFramework>{BuiltUnoSdk.TargetFramework("netX-android")}</TargetFramework>
						<OutputType>{outputType}</OutputType>
						<UnoSingleProject>true</UnoSingleProject>
						<AndroidManifest>AndroidManifest.xml</AndroidManifest>
						<IntermediateOutputPath>obj/</IntermediateOutputPath>
					</PropertyGroup>
					<ItemGroup>
						<AndroidResource Include="{(resource is null ? null : "Styles.xml;")}icon.png;{layout?.Name}" />
						{packageReference}
					</ItemGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.Common.targets")}" />
				</Project>
				""");

			// From the repository root, so its global.json picks the SDK.
			var result = DotnetMSBuild.Run(RepositoryPaths.Root,
				[projectPath, "-t:UnoImplicitPackages", "-getItem:PackageReference"]);
			result.ExitCode.Should().Be(0, result.Output);

			using var json = JsonDocument.Parse(result.StandardOutput);
			return json.RootElement.GetProperty("Items").GetProperty("PackageReference")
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
