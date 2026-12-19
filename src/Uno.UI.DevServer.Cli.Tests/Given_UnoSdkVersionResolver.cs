using AwesomeAssertions;
using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Tests;

[TestClass]
public class Given_UnoSdkVersionResolver
{
	private static readonly Func<string, string?> NoEnvironment = _ => null;

	private string _root = null!;

	[TestInitialize]
	public void CreateRoot() => _root = Directory.CreateTempSubdirectory("uno-sdk-resolver-").FullName;

	[TestCleanup]
	public void DeleteRoot() => Directory.Delete(_root, recursive: true);

	[TestMethod]
	public void When_A_Project_Pins_The_Sdk_Without_GlobalJson_Then_Its_Version_Is_Used()
	{
		var project = WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />""");

		var result = Resolve([project]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.Package.Should().Be("Uno.Sdk");
		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.ProjectSdkAttribute);
		result.SourcePath.Should().Be(project);
		result.WatchedFiles.Should().Equal(project);
	}

	[TestMethod]
	[DataRow("""<Project Sdk="Microsoft.NET.Sdk;Uno.Sdk.Private/7.1.0-dev.5" />""", "Uno.Sdk.Private", "7.1.0-dev.5")]
	[DataRow("""<Project Sdk=" uno.sdk / 7.1.0 " />""", "Uno.Sdk", "7.1.0")]
	[DataRow("""<Project><Sdk Name="Uno.Sdk" Version="7.1.0" /></Project>""", "Uno.Sdk", "7.1.0")]
	[DataRow("""<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><Sdk Name="Uno.Sdk" Version="7.1.0" /></Project>""", "Uno.Sdk", "7.1.0")]
	public void When_A_Project_Pins_The_Sdk_Then_Each_Msbuild_Form_Is_Read(string content, string package, string version)
	{
		var result = Resolve([WriteProject("App/App.csproj", content)]);

		result.Package.Should().Be(package);
		result.Version.Should().Be(version);
	}

	[TestMethod]
	[DataRow("""<Project Sdk="Uno.Sdk" />""")]
	[DataRow("""<Project Sdk="Uno.Sdk/min=7.0.0" />""")]
	[DataRow("""<Project Sdk="Microsoft.NET.Sdk" />""")]
	[DataRow("""not xml""")]
	public void When_A_Project_Names_No_Version_Then_GlobalJson_Applies(string content)
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""");

		var result = Resolve([WriteProject("App/App.csproj", content)]);

		result.Version.Should().Be("7.0.5");
		result.Source.Should().Be(UnoSdkSource.GlobalJson);
		result.SourcePath.Should().Be(globalJson);
	}

	[TestMethod]
	public void When_A_Project_And_GlobalJson_Disagree_Then_The_Project_Wins_With_A_Warning()
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""");
		var project = WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />""");

		var result = Resolve([project]);

		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.ProjectSdkAttribute);
		result.GlobalJsonPath.Should().Be(globalJson);
		result.GlobalJsonPin.Should().Be(new UnoSdkPin("Uno.Sdk", "7.0.5"));
		result.WatchedFiles.Should().BeEquivalentTo([globalJson, project]);
		result.Warnings.Should().ContainSingle().Which.Should().Contain(globalJson).And.Contain("7.0.5").And.Contain(project).And.Contain("7.1.0");
	}

	[TestMethod]
	public void When_A_Project_And_GlobalJson_Agree_Then_There_Is_No_Warning()
	{
		WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.1.0" } }""");

		var result = Resolve([WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />""")]);

		result.Source.Should().Be(UnoSdkSource.ProjectSdkAttribute);
		result.Warnings.Should().BeEmpty();
	}

	[TestMethod]
	[Description("NuGet versions are case-insensitive, so this isn't a disagreement")]
	public void When_Pins_Differ_Only_By_Case_Then_They_Agree()
	{
		var app = WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0-DEV.1" />""");
		var other = WriteProject("Other/Other.csproj", """<Project Sdk="Uno.Sdk/7.1.0-dev.1" />""");

		var result = Resolve([app, other]);

		result.Version.Should().Be("7.1.0-DEV.1");
		result.Warnings.Should().BeEmpty();
	}

	[TestMethod]
	public void When_Projects_Pin_Different_Versions_Then_The_Error_Names_Both()
	{
		WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""");
		var app = WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />""");
		var library = WriteProject("Lib/Lib.csproj", """<Project Sdk="Uno.Sdk/7.0.5" />""");
		var plain = WriteProject("Plain/Plain.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");

		var result = Resolve([app, plain, library]);

		result.IsResolved.Should().BeFalse();
		result.Error.Should().Contain(app).And.Contain("7.1.0").And.Contain(library).And.Contain("7.0.5");
	}

	[TestMethod]
	public void When_Projects_Pin_The_Same_Version_Then_It_Is_Used()
	{
		var result = Resolve([
			WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />"""),
			WriteProject("Lib/Lib.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />"""),
		]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.Version.Should().Be("7.1.0");
	}

	[TestMethod]
	[DataRow("""{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""", "Uno.Sdk")]
	[DataRow("""{ /* comment */ "msbuild-sdks": { "Uno.Sdk.Private": "7.0.5", }, }""", "Uno.Sdk.Private")]
	public void When_Only_GlobalJson_Pins_The_Sdk_Then_It_Is_Used(string content, string package)
	{
		var globalJson = WriteFile("global.json", content);

		var result = UnoSdkVersionResolver.Resolve([], Path.Combine(_root, "src"), getEnvironmentVariable: NoEnvironment);

		result.Package.Should().Be(package);
		result.Version.Should().Be("7.0.5");
		result.Source.Should().Be(UnoSdkSource.GlobalJson);
		result.SourcePath.Should().Be(globalJson);
	}

	[TestMethod]
	public void When_GlobalJson_Is_Only_In_A_Parent_And_Parents_Are_Excluded_Then_It_Is_Not_Used()
	{
		WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""");
		var directory = Directory.CreateDirectory(Path.Combine(_root, "src")).FullName;

		var result = UnoSdkVersionResolver.Resolve([], directory, searchParents: false, getEnvironmentVariable: NoEnvironment);

		result.IsResolved.Should().BeFalse();
		result.GlobalJsonPath.Should().BeNull();
	}

	[TestMethod]
	public void When_Nothing_Pins_The_Sdk_Then_The_Variables_Apply()
	{
		var result = Resolve([], Environment(("UNO_SDK_VERSION", "7.2.0"), ("UNO_SDK_PACKAGE", "Uno.Sdk.Private")));

		result.Package.Should().Be("Uno.Sdk.Private");
		result.Version.Should().Be("7.2.0");
		result.Source.Should().Be(UnoSdkSource.EnvironmentVariable);
		result.SourcePath.Should().Be("UNO_SDK_VERSION");
	}

	[TestMethod]
	public void When_Nothing_Pins_The_Sdk_Then_The_Flags_Apply_Over_The_Variables()
	{
		var result = Resolve([], Environment(("UNO_SDK_VERSION", "7.2.0")), new UnoSdkOverride(null, "7.3.0"));

		result.Package.Should().Be("Uno.Sdk");
		result.Version.Should().Be("7.3.0");
		result.Source.Should().Be(UnoSdkSource.CommandLine);
		result.SourcePath.Should().Be("--sdk-version");
	}

	[TestMethod]
	public void When_A_File_Pins_The_Sdk_Then_A_Different_Flag_Is_Ignored_With_A_Warning()
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.0.5" } }""");

		var result = Resolve([], getEnvironmentVariable: NoEnvironment, commandLine: new UnoSdkOverride(null, "7.3.0"));

		result.Version.Should().Be("7.0.5");
		result.Source.Should().Be(UnoSdkSource.GlobalJson);
		result.Warnings.Should().ContainSingle().Which.Should().Contain("--sdk-version").And.Contain("7.3.0").And.Contain(globalJson);
	}

	[TestMethod]
	[DataRow(null, "Uno.Sdk", "--sdk-package is set without --sdk-version")]
	[DataRow("7.3.0", "Other.Sdk", "--sdk-package must be Uno.Sdk or Uno.Sdk.Private")]
	public void When_A_Flag_Is_Invalid_Then_The_Error_Says_Why(string? version, string package, string expected)
	{
		var result = Resolve([], getEnvironmentVariable: NoEnvironment, commandLine: new UnoSdkOverride(package, version));

		result.IsResolved.Should().BeFalse();
		result.Error.Should().Contain(expected);
	}

	[TestMethod]
	public void When_Nothing_Pins_The_Sdk_Then_The_Error_Lists_What_Was_Checked()
	{
		var globalJson = WriteFile("global.json", """{ "sdk": { "version": "10.0.100" } }""");

		var result = Resolve([WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk" />""")]);

		result.IsResolved.Should().BeFalse();
		result.GlobalJsonPath.Should().Be(globalJson);
		result.Error.Should().Contain("Sdk attribute").And.Contain(globalJson).And.Contain("UNO_SDK_VERSION").And.Contain("--sdk-version");
	}

	[TestMethod]
	public void When_GlobalJson_Is_Invalid_Then_It_Is_Reported_And_Skipped()
	{
		var globalJson = WriteFile("global.json", "{ not json");

		var result = Resolve([WriteProject("App/App.csproj", """<Project Sdk="Uno.Sdk/7.1.0" />""")]);

		result.Version.Should().Be("7.1.0");
		result.Warnings.Should().ContainSingle().Which.Should().Contain(globalJson);
	}

	[TestMethod]
	public void When_An_App_Uses_GlobalJson_And_A_Library_Pins_Another_Version_Then_The_App_Version_Wins_With_A_Warning()
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.1.0" } }""");
		var library = WriteProject("Lib/Lib.csproj", """<Project Sdk="Uno.Sdk/7.0.5" />""");
		var app = WriteProject("App/App.csproj", AppProject("Uno.Sdk"));

		var result = Resolve([library, app]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.GlobalJson);
		result.SourcePath.Should().Be(globalJson);
		result.Warnings.Should().ContainSingle().Which.Should().Contain(library).And.Contain("7.0.5").And.Contain("MSB4240");
		result.WatchedFiles.Should().BeEquivalentTo([globalJson, library, app]);
	}

	[TestMethod]
	[DataRow("Exe")]
	[DataRow("WinExe")]
	[DataRow(" winexe ")]
	public void When_An_App_And_A_Library_Pin_Different_Versions_Then_The_App_Wins_With_A_Warning(string outputType)
	{
		var library = WriteProject("Lib/Lib.csproj", """<Project Sdk="Uno.Sdk/7.0.5" />""");
		var app = WriteProject("App/App.csproj", AppProject("Uno.Sdk/7.1.0", outputType));

		var result = Resolve([library, app]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.ProjectSdkAttribute);
		result.SourcePath.Should().Be(app);
		result.Warnings.Should().ContainSingle().Which.Should().Contain(library);
	}

	[TestMethod]
	public void When_Apps_Use_Different_Versions_Then_The_Error_Names_Both()
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.1.0" } }""");
		var first = WriteProject("First/First.csproj", AppProject("Uno.Sdk"));
		var second = WriteProject("Second/Second.csproj", AppProject("Uno.Sdk/7.0.5"));

		var result = Resolve([first, second]);

		result.IsResolved.Should().BeFalse();
		result.Problem.Should().Be(UnoSdkProblem.ProjectsDisagree);
		result.Error.Should().Contain(first).And.Contain(globalJson).And.Contain("7.1.0").And.Contain(second).And.Contain("7.0.5");
	}

	[TestMethod]
	public void When_No_App_Has_A_Version_Then_A_Library_Pin_Is_Not_Used()
	{
		var result = Resolve([
			WriteProject("Lib/Lib.csproj", """<Project Sdk="Uno.Sdk/7.0.5" />"""),
			WriteProject("App/App.csproj", AppProject("Uno.Sdk")),
		]);

		result.IsResolved.Should().BeFalse();
		result.Problem.Should().Be(UnoSdkProblem.NotFound);
		result.Error.Should().Contain("No app project pins one");
	}

	[TestMethod]
	[DataRow("7.1.0", true)]
	[DataRow("7.1.0-dev.72", true)]
	[DataRow("7", true)]
	[DataRow("7.1.0.4", true)]
	[DataRow("7.1.0-beta.1+sha.5114f85", true)]
	[DataRow("", false)]
	[DataRow("..", false)]
	[DataRow("7..0", false)]
	[DataRow("7.1.0.4.5", false)]
	[DataRow("7.1.0\n", false)]
	[DataRow("7.1.0/../..", false)]
	[DataRow(@"..\..\Windows", false)]
	[DataRow(@"\\server\share", false)]
	[DataRow(@"C:\packages", false)]
	[DataRow("\u0667.1.0", false)]
	public void When_Checking_A_Version_Then_Only_NuGet_Versions_Pass(string version, bool expected)
		=> UnoSdkVersionResolver.IsNuGetVersion(version).Should().Be(expected);

	[TestMethod]
	public void When_A_Project_Pins_A_Path_As_Version_Then_It_Is_Ignored_With_A_Warning()
	{
		WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.1.0" } }""");
		var app = WriteProject("App/App.csproj", """<Project><Sdk Name="Uno.Sdk" Version="\\server\share" /></Project>""");

		var result = Resolve([app]);

		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.GlobalJson);
		result.Warnings.Should().ContainSingle().Which.Should().Contain(app).And.Contain(@"\\server\share");
	}

	[TestMethod]
	public void When_GlobalJson_Pins_A_Path_As_Version_Then_It_Is_Ignored_With_A_Warning()
	{
		var globalJson = WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "..\\..\\share" } }""");

		var result = Resolve([WriteProject("App/App.csproj", AppProject("Uno.Sdk"))]);

		result.IsResolved.Should().BeFalse();
		result.Warnings.Should().ContainSingle().Which.Should().Contain(globalJson);
	}

	[TestMethod]
	public void When_A_Variable_Is_Not_A_NuGet_Version_Then_It_Is_An_Error()
	{
		var result = Resolve([], Environment(("UNO_SDK_VERSION", @"\\server\share")));

		result.IsResolved.Should().BeFalse();
		result.Problem.Should().Be(UnoSdkProblem.InvalidOverride);
		result.Error.Should().Contain("UNO_SDK_VERSION").And.Contain(@"\\server\share");
	}

	[TestMethod]
	public void When_No_Listed_Project_Uses_The_Sdk_Then_The_Overrides_Do_Not_Apply()
	{
		var result = Resolve(
			[WriteProject("Tool/Tool.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""")],
			Environment(("UNO_SDK_VERSION", "7.1.0")),
			new UnoSdkOverride(null, "7.1.0"));

		result.IsResolved.Should().BeFalse();
		result.Problem.Should().Be(UnoSdkProblem.NotFound);
		result.Error.Should().Contain("None of the projects uses the Uno.Sdk").And.Contain("UNO_SDK_VERSION").And.Contain("--sdk-version");
	}

	[TestMethod]
	public void When_A_Listed_Project_Uses_The_Sdk_Without_A_Version_Then_The_Overrides_Apply()
	{
		var result = Resolve([WriteProject("App/App.csproj", AppProject("Uno.Sdk"))], Environment(("UNO_SDK_VERSION", "7.1.0")));

		result.IsResolved.Should().BeTrue(result.Error);
		result.Version.Should().Be("7.1.0");
		result.Source.Should().Be(UnoSdkSource.EnvironmentVariable);
	}

	[TestMethod]
	public void When_A_Project_Cannot_Be_Read_Then_The_Error_Says_So()
	{
		var app = WriteProject("App/App.csproj", "<Project Sdk=\"Uno.Sdk/7.1.0\"><PropertyGroup>");

		var result = Resolve([app]);

		result.IsResolved.Should().BeFalse();
		result.Problem.Should().Be(UnoSdkProblem.Unreadable);
		result.Error.Should().Contain($"Failed to read {app}");
		result.ReadErrors.Should().ContainSingle().Which.Should().Contain(app);
		result.WatchedFiles.Should().Contain(app);
		result.Warnings.Should().BeEmpty("the error already says it");
	}

	[TestMethod]
	public void When_A_Project_Cannot_Be_Read_But_GlobalJson_Pins_Then_It_Resolves_With_A_Warning()
	{
		WriteFile("global.json", """{ "msbuild-sdks": { "Uno.Sdk": "7.1.0" } }""");
		var app = WriteProject("App/App.csproj", "");

		var result = Resolve([app]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.ReadErrors.Should().ContainSingle();
		result.Warnings.Should().ContainSingle().Which.Should().Contain($"Failed to read {app}");
	}

	[TestMethod]
	public void When_GlobalJson_Cannot_Be_Read_Then_The_Error_Says_So()
	{
		var globalJson = WriteFile("global.json", "{ \"msbuild-sdks\": ");

		var result = Resolve([WriteProject("App/App.csproj", AppProject("Uno.Sdk"))]);

		result.Problem.Should().Be(UnoSdkProblem.Unreadable);
		result.Error.Should().Contain($"Failed to read {globalJson}");
		result.ReadErrors.Should().ContainSingle();
	}

	[TestMethod]
	[DataRow("Setup/Setup.vdproj", true)]
	[DataRow("Missing/Missing.csproj", false)]
	public void When_A_Project_Is_Not_Xml_By_Design_Or_Is_Missing_Then_It_Is_Not_A_Read_Error(string path, bool exists)
	{
		var other = exists ? WriteFile(path, "\"DeployProject\" { }") : Path.Combine(_root, path);

		var result = Resolve([WriteProject("App/App.csproj", AppProject("Uno.Sdk/7.1.0")), other]);

		result.IsResolved.Should().BeTrue(result.Error);
		result.ReadErrors.Should().BeEmpty();
		result.Warnings.Should().BeEmpty();
	}

	private static string AppProject(string sdk, string outputType = "Exe")
		=> $"""<Project Sdk="{sdk}"><PropertyGroup><OutputType>{outputType}</OutputType></PropertyGroup></Project>""";

	private UnoSdkResolution Resolve(string[] projects, Func<string, string?>? getEnvironmentVariable = null, UnoSdkOverride? commandLine = null)
		=> UnoSdkVersionResolver.Resolve(projects, _root, commandLine: commandLine, getEnvironmentVariable: getEnvironmentVariable ?? NoEnvironment);

	private static Func<string, string?> Environment(params (string Name, string Value)[] variables)
		=> name => variables.FirstOrDefault(variable => variable.Name == name).Value;

	private string WriteProject(string relativePath, string content) => WriteFile(relativePath, content);

	private string WriteFile(string relativePath, string content)
	{
		var path = Path.Combine(_root, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
		return path;
	}
}
