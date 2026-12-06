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
}
