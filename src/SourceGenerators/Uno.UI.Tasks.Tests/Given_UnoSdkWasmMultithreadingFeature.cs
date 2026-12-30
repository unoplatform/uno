using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// The WasmMultithreading feature sets WasmEnableThreads for an app on browserwasm. The threaded runtime works on
/// net10.0 only for now: the other versions still build threaded, and get UNOB0038.
/// </summary>
[TestClass]
public class Given_UnoSdkWasmMultithreadingFeature
{
	[TestMethod]
	[DataRow("WasmMultithreading", "net10.0-browserwasm", "Exe", "", "true")]
	[DataRow("Skia; wasmMultithreading", "net10.0-browserwasm", "Exe", "", "true")]
	[DataRow("WasmMultithreading", "net10.0-browserwasm", "Exe", "false", "false")]
	[DataRow("WasmMultithreading", "net11.0-browserwasm", "Exe", "", "true")]
	[DataRow("WasmMultithreading", "net11.0-browserwasm", "Exe", "false", "false")]
	[DataRow("WasmMultithreading", "net10.0-desktop", "Exe", "", "")]
	[DataRow("WasmMultithreading", "net10.0-android", "Exe", "", "")]
	[DataRow("WasmMultithreading", "net10.0-browserwasm", "Library", "", "")]
	[DataRow("", "net10.0-browserwasm", "Exe", "", "")]
	public void When_Evaluating_Then_WasmEnableThreads_Is_Set_On_BrowserWasm_Heads(
		string features, string targetFramework, string outputType, string wasmEnableThreads, string expected)
	{
		var result = RunProject(features, targetFramework, outputType, wasmEnableThreads, ["-getProperty:WasmEnableThreads"]);

		result.ExitCode.Should().Be(0, result.Output);
		result.StandardOutput.Trim().Should().Be(expected);
	}

	[TestMethod]
	[DataRow("WasmMultithreading", "net11.0-browserwasm", "Exe", "", true)]
	[DataRow("WasmMultithreading", "net11.0-browserwasm", "Exe", "false", false)]
	[DataRow("WasmMultithreading", "net10.0-browserwasm", "Exe", "", false)]
	[DataRow("WasmMultithreading", "net11.0-desktop", "Exe", "", false)]
	[DataRow("WasmMultithreading", "net11.0-browserwasm", "Library", "", false)]
	[DataRow("", "net11.0-browserwasm", "Exe", "", false)]
	public void When_Compiling_Then_Multithreading_Outside_Net10_Is_A_Warning(
		string features, string targetFramework, string outputType, string wasmEnableThreads, bool expected)
	{
		var result = RunProject(features, targetFramework, outputType, wasmEnableThreads, ["-t:CoreCompile"]);

		result.ExitCode.Should().Be(0, result.Output);
		if (expected)
		{
			result.Output.Should().Contain("warning UNOB0038");
		}
		else
		{
			result.Output.Should().NotContain("UNOB0038");
		}
	}

	private static DotnetMSBuild.Result RunProject(string features, string targetFramework, string outputType, string wasmEnableThreads, string[] arguments)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-wasm-mt-").FullName;
		try
		{
			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<PropertyGroup>
						<TargetFramework>{targetFramework}</TargetFramework>
						<OutputType>{outputType}</OutputType>
						<UnoSingleProject>true</UnoSingleProject>
						<UnoFeatures>{features}</UnoFeatures>
						<WasmEnableThreads>{wasmEnableThreads}</WasmEnableThreads>
						<!-- This target writes under IntermediateOutputPath, which a project without the .NET SDK does not have. -->
						<UnoDisableGenerateGlobalUsingsMock>true</UnoDisableGenerateGlobalUsingsMock>
					</PropertyGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.Common.targets")}" />
					<Target Name="CoreCompile" />
				</Project>
				""");

			// From the repository root, so its global.json picks the SDK.
			return DotnetMSBuild.Run(RepositoryPaths.Root, [projectPath, .. arguments]);
		}
		finally
		{
			DotnetMSBuild.TryDeleteDirectory(directory);
		}
	}
}
