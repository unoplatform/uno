using Microsoft.Extensions.Logging.Abstractions;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
[DoNotParallelize]
public class Given_AmbientRegistrySignIn
{
	private const string Token = "uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD";
	private const string OtherToken = "uno_pat_ZYXWVUTSRQPONMLKJIHGFEDCBA9876543210zyxwvu";

	[TestCleanup]
	public void Cleanup() => PlatformToken.SetForTests(null);

	[TestMethod]
	public void When_BothUseTheSameToken_Then_SignInMatches()
	{
		PlatformToken.SetForTests(Token);

		PlatformToken.IsSameSignIn(PlatformToken.ComputeFingerprint(Token)).Should().BeTrue();
	}

	[TestMethod]
	public void When_NeitherHasAToken_Then_SignInMatches()
		=> PlatformToken.IsSameSignIn(null).Should().BeTrue();

	[TestMethod]
	[Description("A token client never adopts a devserver signed in otherwise, including one from a version that records no fingerprint.")]
	[DataRow(null)]
	[DataRow(OtherToken)]
	public void When_ClientHasATokenAndDevServerDiffers_Then_SignInDiffers(string? runningToken)
	{
		PlatformToken.SetForTests(Token);

		PlatformToken.IsSameSignIn(runningToken is null ? null : PlatformToken.ComputeFingerprint(runningToken)).Should().BeFalse();
	}

	[TestMethod]
	[Description("A client without a token never adopts a devserver that runs on one.")]
	public void When_DevServerHasATokenAndClientHasNone_Then_SignInDiffers()
		=> PlatformToken.IsSameSignIn(PlatformToken.ComputeFingerprint(Token)).Should().BeFalse();

	[TestMethod]
	[Description("The lookups return a devserver whatever its sign-in, so each caller decides: replace an orphan, refuse, or report.")]
	public void When_DevServerHasAnotherSignIn_Then_LookupsStillReturnIt()
	{
		var registry = new AmbientRegistry(NullLogger.Instance);
		var solution = Path.Combine(Path.GetTempPath(), $"signin-{Guid.NewGuid():N}.sln");
		PlatformToken.SetForTests(OtherToken);
		registry.Register(solution, ppid: Environment.ProcessId, httpPort: 51791, ideChannelId: null);
		try
		{
			PlatformToken.SetForTests(Token);

			var bySolution = registry.GetActiveDevServerForPath(solution);
			var byPort = registry.GetActiveDevServerForPort(51791);

			bySolution.Should().NotBeNull();
			bySolution!.CredentialFingerprint.Should().Be(PlatformToken.ComputeFingerprint(OtherToken));
			byPort.Should().NotBeNull();
		}
		finally
		{
			registry.Unregister();
		}
	}

	[TestMethod]
	[Description("The refusal names the devserver in the way, so the user can find and stop it.")]
	public void When_FormattingTheMismatch_Then_ItNamesTheDevServer()
		=> PlatformToken.SignInMismatchMessage(4321, 51791).Should()
			.Contain("PID 4321").And.Contain("port 51791").And.Contain("different sign-in").And.Contain(PlatformToken.VariableName);
}
