using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// UseInterpreter is a Mono-only property. The Uno SDK sets it for non-optimized mobile builds only when the Mono
/// runtime is used, so CoreCLR builds (.NET 11) don't get the "has no effect" warning.
/// </summary>
[TestClass]
public class Given_UnoSdkUseInterpreter
{
	[TestMethod]
	[DataRow("Uno.SingleProject.iOS.targets")]
	[DataRow("Uno.SingleProject.tvOS.targets")]
	[DataRow("Uno.SingleProject.Android.targets")]
	public void When_Mono_Runtime_Is_Not_Used_Then_UseInterpreter_Is_Not_Set(string targetsFile)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-useinterpreter-").FullName;
		try
		{
			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<PropertyGroup>
						<UseMonoRuntime>false</UseMonoRuntime>
						<iOSProjectFolder>{directory}/</iOSProjectFolder>
						<tvOSProjectFolder>{directory}/</tvOSProjectFolder>
						<AndroidProjectFolder>{directory}/</AndroidProjectFolder>
					</PropertyGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", targetsFile)}" />
				</Project>
				""");

			var result = DotnetMSBuild.Run(RepositoryPaths.Root, [projectPath, "-getProperty:UseInterpreter"]);
			result.ExitCode.Should().Be(0, result.Output);
			result.StandardOutput.Trim().Should().BeEmpty(result.Output);
		}
		finally
		{
			DotnetMSBuild.TryDeleteDirectory(directory);
		}
	}

	[TestMethod]
	[DataRow("Uno.SingleProject.iOS.targets")]
	[DataRow("Uno.SingleProject.tvOS.targets")]
	[DataRow("Uno.SingleProject.Android.targets")]
	public void When_Mono_Runtime_Is_Used_Then_Debug_Build_Sets_UseInterpreter(string targetsFile)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-useinterpreter-").FullName;
		try
		{
			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<PropertyGroup>
						<UseMonoRuntime>true</UseMonoRuntime>
						<iOSProjectFolder>{directory}/</iOSProjectFolder>
						<tvOSProjectFolder>{directory}/</tvOSProjectFolder>
						<AndroidProjectFolder>{directory}/</AndroidProjectFolder>
					</PropertyGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", targetsFile)}" />
				</Project>
				""");

			var result = DotnetMSBuild.Run(RepositoryPaths.Root, [projectPath, "-getProperty:UseInterpreter"]);
			result.ExitCode.Should().Be(0, result.Output);
			result.StandardOutput.Trim().Should().Be("True", result.Output);
		}
		finally
		{
			DotnetMSBuild.TryDeleteDirectory(directory);
		}
	}

	[TestMethod]
	[DataRow("net10.0-android", "True")]
	[DataRow("net10.0-ios", "True")]
	[DataRow("net10.0-tvos", "True")]
	[DataRow("net11.0-android", "")]
	[DataRow("net11.0-ios", "")]
	[DataRow("net11.0-tvos", "")]
	public void When_Debug_Mobile_Runtime_Defaults_Are_Used_Then_UseInterpreter_Matches_Runtime(string targetFramework, string expectedValue)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-useinterpreter-").FullName;
		try
		{
			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.props")}" />
					<PropertyGroup>
						<UnoSingleProject>true</UnoSingleProject>
						<iOSProjectFolder>{directory}/</iOSProjectFolder>
						<tvOSProjectFolder>{directory}/</tvOSProjectFolder>
						<AndroidProjectFolder>{directory}/</AndroidProjectFolder>
					</PropertyGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "Sdk", "Sdk.targets")}" />
				</Project>
				""");

			var result = DotnetMSBuild.Run(RepositoryPaths.Root,
				[projectPath, $"-p:TargetFramework={targetFramework}", "-p:Configuration=Debug", "-getProperty:UseInterpreter"]);
			result.ExitCode.Should().Be(0, result.Output);
			result.StandardOutput.Trim().Should().Be(expectedValue, result.Output);
		}
		finally
		{
			DotnetMSBuild.TryDeleteDirectory(directory);
		}
	}
}
