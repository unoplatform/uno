using System.Text.Json;
using AwesomeAssertions;

namespace Uno.UI.Tasks.Tests;

/// <summary>
/// The Aspire feature references Uno.Extensions.Aspire and Uno.Extensions.Http.WinUI on every Uno Platform target and
/// on WinAppSDK, and neither without it.
/// </summary>
[TestClass]
public class Given_UnoSdkAspireFeature
{
	private static readonly string[] Packages = ["Uno.Extensions.Aspire", "Uno.Extensions.Http.WinUI"];

	[TestMethod]
	[DataRow("net10.0-desktop")]
	[DataRow("net10.0-browserwasm")]
	[DataRow("net10.0-android")]
	[DataRow("net10.0-ios")]
	[DataRow("net10.0-windows10.0.19041.0")]
	public void When_Aspire_Is_Listed_Then_The_Packages_Are_Referenced(string targetFramework)
	{
		Evaluate("Aspire", targetFramework).Should().Contain(Packages);
	}

	[TestMethod]
	[DataRow("net10.0-desktop")]
	[DataRow("net10.0-windows10.0.19041.0")]
	public void When_Aspire_Is_Not_Listed_Then_Neither_Package_Is_Referenced(string targetFramework)
	{
		Evaluate("", targetFramework).Should().NotContain(Packages);
	}

	private static string[] Evaluate(string features, string targetFramework)
	{
		var directory = Directory.CreateTempSubdirectory("uno-sdk-aspire-").FullName;
		try
		{
			var projectPath = Path.Join(directory, "Project.proj");
			File.WriteAllText(projectPath, $"""
				<Project>
					<PropertyGroup>
						<TargetFramework>{targetFramework}</TargetFramework>
						<OutputType>Exe</OutputType>
						<UnoSingleProject>true</UnoSingleProject>
						<UnoFeatures>{features}</UnoFeatures>
					</PropertyGroup>
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.IsPlatform.Before.props")}" />
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.IsPlatform.props")}" />
					<Import Project="{RepositoryPaths.Get("src", "Uno.Sdk", "targets", "Uno.Common.targets")}" />
				</Project>
				""");

			// From the repository root, so its global.json picks the SDK.
			var result = DotnetMSBuild.Run(RepositoryPaths.Root, [projectPath, "-getItem:PackageReference"]);
			result.ExitCode.Should().Be(0, result.Output);

			using var json = JsonDocument.Parse(result.StandardOutput);
			if (!json.RootElement.GetProperty("Items").TryGetProperty("PackageReference", out var references))
			{
				return [];
			}

			return references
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
