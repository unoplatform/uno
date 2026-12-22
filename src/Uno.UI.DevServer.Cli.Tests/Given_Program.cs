using AwesomeAssertions;

namespace Uno.UI.DevServer.Cli.Tests;

[TestClass]
public class Given_Program
{
	[TestMethod]
	[Description("--sdk-version and --sdk-package apply to every command, so they are taken out before the command sees its arguments")]
	public void When_Sdk_Flags_Are_Given_Then_They_Are_Extracted()
	{
		var remaining = Program.ExtractUnoSdkOverride(
			["--sdk-package", "Uno.Sdk.Private", "start", "--sdk-version", "6.6.0-dev.1", "--solution", "App.slnx"],
			out var unoSdkOverride,
			out var error);

		error.Should().BeNull();
		remaining.Should().Equal("start", "--solution", "App.slnx");
		unoSdkOverride.Should().Be(new Helpers.UnoSdkOverride("Uno.Sdk.Private", "6.6.0-dev.1"));
	}

	[TestMethod]
	[Description("The --name=value form works too, as for --solution")]
	public void When_Sdk_Flags_Have_Inline_Values_Then_They_Are_Extracted()
	{
		var remaining = Program.ExtractUnoSdkOverride(["disco", "--sdk-version=6.6.0-dev.1", "--sdk-package=Uno.Sdk.Private"], out var unoSdkOverride, out var error);

		error.Should().BeNull();
		remaining.Should().Equal("disco");
		unoSdkOverride.Should().Be(new Helpers.UnoSdkOverride("Uno.Sdk.Private", "6.6.0-dev.1"));
	}

	[TestMethod]
	[Description("What follows 'app' belongs to the tool, which may have a parameter of the same name")]
	public void When_Sdk_Flags_Follow_App_Then_They_Are_Left_To_The_Tool()
	{
		var remaining = Program.ExtractUnoSdkOverride(["--sdk-version", "6.6.0", "--solution-dir", "app", "app", "some_tool", "--sdk-version", "1"], out var unoSdkOverride, out var error);

		error.Should().BeNull();
		remaining.Should().Equal("--solution-dir", "app", "app", "some_tool", "--sdk-version", "1");
		unoSdkOverride.Version.Should().Be("6.6.0");
	}

	[TestMethod]
	[DataRow("--sdk-version")]
	[DataRow("--sdk-version=")]
	[DataRow("--sdk-version", "--json")]
	public void When_A_Sdk_Flag_Has_No_Value_Then_It_Is_An_Error(params string[] args)
	{
		Program.ExtractUnoSdkOverride(["disco", .. args], out _, out var error);

		error.Should().Be("Missing value after --sdk-version.");
	}
}
