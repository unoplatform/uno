using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml.Linq;
using AwesomeAssertions;
using Uno.UI.RemoteControl.Host.Helpers;

namespace Uno.UI.DevServer.Cli.Tests;

[TestClass]
public class Given_CsprojUserGenerator
{
	private string _root = null!;

	[TestInitialize]
	public void TestInitialize()
	{
		_root = Path.Join(Path.GetTempPath(), "uno-tests-csprojuser-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_root);
	}

	[TestCleanup]
	public void TestCleanup()
	{
		try
		{
			Directory.Delete(_root, recursive: true);
		}
		catch (IOException)
		{
			// Best effort: a leftover temp directory does not affect other tests.
		}
	}

	[TestMethod]
	[Description("Without a solution, the project itself gets the port, so the app it builds finds the DevServer (unoplatform/uno-private#2170)")]
	public async Task WhenGivenAProject_ItsCsprojUserGetsThePort()
	{
		var project = Path.Join(_root, "App.csproj");
		await File.WriteAllTextAsync(project, "<Project Sdk=\"Uno.Sdk/6.6.0\" />");

		await CsprojUserGenerator.SetCsprojUserPort(project, 51234);

		ReadPort(project + ".user").Should().Be("51234#");
	}

	[TestMethod]
	public async Task WhenTheProjectAlreadyHasACsprojUser_OnlyThePortChanges()
	{
		var project = Path.Join(_root, "App.csproj");
		await File.WriteAllTextAsync(project, "<Project Sdk=\"Uno.Sdk/6.6.0\" />");
		await File.WriteAllTextAsync(project + ".user", """
			<Project>
				<PropertyGroup>
					<UnoRemoteControlPort>1#</UnoRemoteControlPort>
					<ActiveDebugProfile>Desktop</ActiveDebugProfile>
				</PropertyGroup>
			</Project>
			""");

		await CsprojUserGenerator.SetCsprojUserPort(project, 51234);

		ReadPort(project + ".user").Should().Be("51234#");
		File.ReadAllText(project + ".user").Should().Contain("<ActiveDebugProfile>Desktop</ActiveDebugProfile>");
	}

	[TestMethod]
	public async Task WhenGivenAnotherFile_NothingIsWritten()
	{
		var file = Path.Join(_root, "App.txt");
		await File.WriteAllTextAsync(file, "");

		await CsprojUserGenerator.SetCsprojUserPort(file, 51234);

		Directory.GetFiles(_root).Should().Equal(file);
	}

	private static string? ReadPort(string csprojUser)
	{
		var document = XDocument.Load(csprojUser);
		return document.Root?.Descendants().FirstOrDefault(element => element.Name.LocalName == "UnoRemoteControlPort")?.Value;
	}
}
