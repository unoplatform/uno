using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
public class Given_SettingsCommand
{
	[TestMethod]
	[DataRow("login", true)]
	[DataRow("LOGOUT", true)]
	[DataRow("status", true)]
	[DataRow("token", true)]
	[DataRow("start", false)]
	[DataRow("health", false)]
	public void When_CheckingVerb_Then_AccountCommandsGoToSettings(string verb, bool expected)
		=> SettingsCommand.IsSettingsVerb(verb).Should().Be(expected);

	[TestMethod]
	[Description("Only a bare login opens the settings window; everything else runs in the console.")]
	public void When_CheckingHeadless_Then_OnlyBareLoginIsWindowed()
	{
		SettingsCommand.RunsHeadless(["login"], supportsTokens: true).Should().BeFalse();
		SettingsCommand.RunsHeadless(["login", "--with-token"], supportsTokens: true).Should().BeTrue();
		SettingsCommand.RunsHeadless(["status"], supportsTokens: true).Should().BeTrue();
		SettingsCommand.RunsHeadless(["token", "create"], supportsTokens: true).Should().BeTrue();
	}

	[TestMethod]
	[Description("An older settings app may open its window for --headless status or logout, so those keep the windowed path; an explicit login --headless still runs in the console.")]
	public void When_SettingsAppPredatesTokens_Then_OnlyExplicitHeadlessRunsInTheConsole()
	{
		SettingsCommand.RunsHeadless(["status"], supportsTokens: false).Should().BeFalse();
		SettingsCommand.RunsHeadless(["logout"], supportsTokens: false).Should().BeFalse();
		SettingsCommand.RunsHeadless(["login"], supportsTokens: false).Should().BeFalse();
		SettingsCommand.RunsHeadless(["login", "--headless"], supportsTokens: false).Should().BeTrue();
	}

	[TestMethod]
	public void When_AddingHeadless_Then_ItIsAppendedOnce()
	{
		SettingsCommand.WithHeadless(["status"]).Should().Equal("status", "--headless");
		SettingsCommand.WithHeadless(["login", "--headless"]).Should().Equal("login", "--headless");
	}

	[TestMethod]
	public void When_CheckingTokenCommands_Then_TokenAndWithTokenNeedSupport()
	{
		SettingsCommand.NeedsTokenSupport(["token", "create"]).Should().BeTrue();
		SettingsCommand.NeedsTokenSupport(["login", "--with-token"]).Should().BeTrue();
		SettingsCommand.NeedsTokenSupport(["logout"]).Should().BeFalse();
	}

	[TestMethod]
	[Description("A settings app without the token commands is reported as too old instead of opening its window.")]
	public void When_SettingsAppLacksTokenCommands_Then_ItIsNotSupported()
	{
		SettingsCommand.SupportsTokens(typeof(Given_SettingsCommand).Assembly.Location).Should().BeFalse();
		SettingsCommand.SupportsTokens(Path.Combine(Path.GetTempPath(), "missing", "Uno.Settings.dll")).Should().BeFalse();
	}

	[TestMethod]
	public void When_SettingsAppHasTokenCommands_Then_ItIsSupported()
	{
		var dir = Directory.CreateTempSubdirectory("settings-probe").FullName;
		try
		{
			var path = Path.Combine(dir, "Uno.Settings.dll");
			TestAssemblies.Emit(path, SettingsCommand.TokenCommandsNamespace, SettingsCommand.TokenCommandsType);

			SettingsCommand.SupportsTokens(path).Should().BeTrue();
		}
		finally
		{
			Directory.Delete(dir, recursive: true);
		}
	}
}
