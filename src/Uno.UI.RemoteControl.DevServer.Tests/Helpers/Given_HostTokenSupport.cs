using Microsoft.Extensions.Logging;
using Uno.UI.DevServer.Cli;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
[DoNotParallelize]
public class Given_HostTokenSupport
{
	private const string Token = "uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD";
	private string _dir = null!;

	[TestInitialize]
	public void Setup() => _dir = Directory.CreateTempSubdirectory("host-probe").FullName;

	[TestCleanup]
	public void Cleanup()
	{
		PlatformToken.SetForTests(null);
		Directory.Delete(_dir, recursive: true);
	}

	[TestMethod]
	[Description("health reports why start would refuse in this shell: a workspace devserver under another sign-in (exit code 8), or with none running or only one start replaces, a host too old for the token (7).")]
	public void When_AskingWhyStartWouldRefuse_Then_StartsRulesApply()
	{
		var oldHost = Path.Join(_dir, "missing.dll");
		var unsigned = new ActiveServerInfo { ProcessId = 100, Port = 9000 };
		HostTokenSupport.StartIssue(unsigned, oldHost, []).Should().BeNull();
		HostTokenSupport.StartIssue(null, oldHost, []).Should().BeNull();

		PlatformToken.SetForTests(Token);
		var sameSignIn = new ActiveServerInfo { ProcessId = 100, Port = 9000, ParentProcessId = Environment.ProcessId, CredentialFingerprint = PlatformToken.Fingerprint };
		var leftover = new ActiveServerInfo { ProcessId = 100, Port = 9000, ParentProcessId = int.MaxValue };

		HostTokenSupport.StartIssue(unsigned, oldHost, [])!.Code.Should().Be(IssueCode.HostSignInMismatch);
		HostTokenSupport.StartIssue(sameSignIn, oldHost, []).Should().BeNull();
		HostTokenSupport.StartIssue(leftover, oldHost, [])!.Code.Should().Be(IssueCode.HostTooOldForTokens);
		HostTokenSupport.StartIssue(null, oldHost, [])!.Code.Should().Be(IssueCode.HostTooOldForTokens);
	}

	[TestMethod]
	public void When_NoToken_Then_AnyHostIsAllowed()
		=> HostTokenSupport.Allows(Path.Join(_dir, "missing.dll"), []).Should().BeTrue();

	[TestMethod]
	[Description("A host from before tokens would keep the token in its environment, so a client holding one doesn't start it.")]
	public void When_TokenAndHostPredatesTokens_Then_HostIsRefused()
	{
		PlatformToken.SetForTests(Token);
		var host = Path.Join(_dir, "Uno.UI.RemoteControl.Host.dll");
		TestAssemblies.Emit(host, "Uno.UI.RemoteControl.Host", "Program");

		HostTokenSupport.Allows(host, []).Should().BeFalse();
	}

	[TestMethod]
	public void When_TokenAndHostSupportsTokens_Then_HostIsAllowed()
	{
		PlatformToken.SetForTests(Token);
		var host = EmitTokenHost();

		HostTokenSupport.Allows(Path.ChangeExtension(host, ".exe"), []).Should().BeTrue();
	}

	[TestMethod]
	[Description("A licensing add-in whose SDK predates tokens would sign in with whatever the machine has saved, which may be another person.")]
	public void When_TokenAndLicensingAddInPredatesTokens_Then_HostIsRefused()
	{
		PlatformToken.SetForTests(Token);
		var host = EmitTokenHost();
		var addIn = EmitLicensingAddIn(sdkType: "LicensingService");

		HostTokenSupport.Refusal(host, [addIn]).Should().Be(HostTokenSupport.TooOldMessage);
	}

	[TestMethod]
	[Description("A licensing add-in without its SDK beside it is refused with a message that says so, not as too old.")]
	public void When_TokenAndLicensingSdkIsMissing_Then_TheMessageSaysSo()
	{
		PlatformToken.SetForTests(Token);
		var host = EmitTokenHost();
		var addIn = EmitLicensingAddIn(sdkType: null);

		HostTokenSupport.Refusal(host, [addIn]).Should().Contain(HostTokenSupport.LicensingSdkFileName).And.Contain(addIn);
	}

	[TestMethod]
	[Description("Add-ins that couldn't be resolved leave the licensing add-in unchecked, so a token client doesn't start the host.")]
	public void When_TokenAndAddInsAreUnknown_Then_HostIsRefused()
	{
		PlatformToken.SetForTests(Token);

		HostTokenSupport.Refusal(EmitTokenHost(), addIns: null).Should().Be(HostTokenSupport.AddInsUnknownMessage);
	}

	[TestMethod]
	public void When_TokenAndLicensingAddInSupportsTokens_Then_HostIsAllowed()
	{
		PlatformToken.SetForTests(Token);
		var host = EmitTokenHost();
		var addIn = EmitLicensingAddIn(HostTokenSupport.LicensingSdkTokenType);
		var otherAddIn = Path.Join(_dir, "other", "Some.Other.AddIn.dll");

		HostTokenSupport.Allows(host, [addIn, otherAddIn]).Should().BeTrue();
	}

	[TestMethod]
	[Description("The start path ends the command with exit code 7 and the documented message.")]
	public void When_EnsuringAnOldHost_Then_ItExitsWithTooOld()
	{
		PlatformToken.SetForTests(Token);

		var ensure = () => HostTokenSupport.EnsureAllows(Path.Join(_dir, "missing.dll"), []);

		var thrown = ensure.Should().Throw<CommandExitException>().Which;
		thrown.ExitCode.Should().Be(7);
		thrown.Message.Should().Be(HostTokenSupport.TooOldMessage);
	}

	[TestMethod]
	[Description("A host that can't be read is refused like an old one, but says why in the log, at Debug so it never reaches a command's stdout.")]
	public void When_HostCannotBeRead_Then_TheReasonIsLogged()
	{
		PlatformToken.SetForTests(Token);
		var logger = new CollectingLogger();

		HostTokenSupport.Allows(Path.Join(_dir, "missing.exe"), [], logger).Should().BeFalse();

		logger.Messages.Should().ContainSingle();
		logger.Messages[0].Level.Should().Be(LogLevel.Debug);
		logger.Messages[0].Message.Should().Contain("missing.dll");
	}

	[TestMethod]
	public void When_SplittingUnresolvedAddIns_Then_TheyStayUnknown()
		=> HostTokenSupport.SplitAddIns(null).Should().BeNull();

	[TestMethod]
	public void When_SplittingNoAddIns_Then_ListIsEmpty()
		=> HostTokenSupport.SplitAddIns("").Should().BeEmpty();

	[TestMethod]
	public void When_SplittingAddIns_Then_EachPathIsReturned()
		=> HostTokenSupport.SplitAddIns(" a.dll ; b.dll;").Should().Equal("a.dll", "b.dll");

	[TestMethod]
	[Description("A later --addins in the passed-through arguments is the list the host loads, so it is the one checked.")]
	[DataRow(new[] { "--addins", "old.dll" })]
	[DataRow(new[] { "--addins=old.dll" })]
	[DataRow(new[] { "addins=old.dll" })]
	[DataRow(new[] { "/addins", "old.dll" })]
	[DataRow(new[] { "--metadata-updates", "true", "--AddIns", "old.dll" })]
	public void When_ArgumentsOverrideTheAddIns_Then_TheOverrideIsEffective(string[] passthrough)
		=> HostTokenSupport.EffectiveAddIns("resolved.dll", passthrough).Should().Be("old.dll");

	[TestMethod]
	[DataRow(new[] { "--metadata-updates", "true" })]
	[DataRow(new[] { "---addins", "old.dll" })]
	public void When_ArgumentsDoNotOverrideTheAddIns_Then_TheResolvedListIsEffective(string[] passthrough)
		=> HostTokenSupport.EffectiveAddIns("resolved.dll", passthrough).Should().Be("resolved.dll");

	private string EmitTokenHost()
	{
		var host = Path.Join(_dir, "Uno.UI.RemoteControl.Host.dll");
		TestAssemblies.Emit(host, typeof(PlatformToken).Namespace!, nameof(PlatformToken));
		return host;
	}

	private string EmitLicensingAddIn(string? sdkType)
	{
		var addInDir = Directory.CreateDirectory(Path.Join(_dir, "devserver")).FullName;
		var addIn = Path.Join(addInDir, HostTokenSupport.LicensingAddInFileName);
		TestAssemblies.Emit(addIn, "Uno.Settings.DevServer", "Entry");
		if (sdkType is not null)
		{
			TestAssemblies.Emit(Path.Join(addInDir, HostTokenSupport.LicensingSdkFileName), HostTokenSupport.LicensingSdkTokenNamespace, sdkType);
		}

		return addIn;
	}

	private sealed class CollectingLogger : ILogger
	{
		public List<(LogLevel Level, string Message)> Messages { get; } = [];

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			=> Messages.Add((logLevel, formatter(state, exception)));
	}
}
