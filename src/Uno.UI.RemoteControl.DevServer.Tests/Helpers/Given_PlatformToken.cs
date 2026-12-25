using System.Diagnostics;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
[DoNotParallelize]
public class Given_PlatformToken
{
	private const string Token = "uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD";

	[TestCleanup]
	public void Cleanup()
	{
		Environment.SetEnvironmentVariable(PlatformToken.VariableName, null);
		PlatformToken.SetForTests(null);
	}

	[TestMethod]
	[Description("The token is kept in memory and removed from the environment, so child processes don't inherit it.")]
	public void When_VariableHoldsAToken_Then_ItIsCapturedAndCleared()
	{
		Environment.SetEnvironmentVariable(PlatformToken.VariableName, Token);

		PlatformToken.TryCapture().Should().BeTrue();

		PlatformToken.Value.Should().Be(Token);
		Environment.GetEnvironmentVariable(PlatformToken.VariableName).Should().BeNull();
	}

	[TestMethod]
	public void When_VariableHoldsSomethingElse_Then_CaptureFailsAndClearsIt()
	{
		Environment.SetEnvironmentVariable(PlatformToken.VariableName, "ghp_notatoken");

		PlatformToken.TryCapture().Should().BeFalse();

		PlatformToken.Value.Should().BeNull();
		Environment.GetEnvironmentVariable(PlatformToken.VariableName).Should().BeNull();
	}

	[TestMethod]
	public void When_VariableIsAbsent_Then_CaptureSucceedsWithoutToken()
	{
		PlatformToken.TryCapture().Should().BeTrue();

		PlatformToken.Value.Should().BeNull();
		PlatformToken.Fingerprint.Should().BeNull();
	}

	[TestMethod]
	[Description("Only the started host gets the token, set on its own start info.")]
	public void When_HandingOn_Then_OnlyThatStartInfoGetsTheToken()
	{
		PlatformToken.SetForTests(Token);
		var host = new ProcessStartInfo("dotnet");

		PlatformToken.HandOn(host);

		host.Environment[PlatformToken.VariableName].Should().Be(Token);
		Environment.GetEnvironmentVariable(PlatformToken.VariableName).Should().BeNull();
	}

	[TestMethod]
	[Description("The host a start command relaunches captures the token it was handed, so it registers the fingerprint its parent would have.")]
	public void When_TheRelaunchedHostCapturesTheHandedOnToken_Then_ItsFingerprintMatchesTheParents()
	{
		PlatformToken.SetForTests(Token);
		var parentFingerprint = PlatformToken.Fingerprint;
		var child = new ProcessStartInfo("dotnet");
		PlatformToken.HandOn(child);
		PlatformToken.SetForTests(null);
		Environment.SetEnvironmentVariable(PlatformToken.VariableName, child.Environment[PlatformToken.VariableName]);

		PlatformToken.TryCapture().Should().BeTrue();

		PlatformToken.Fingerprint.Should().NotBeNull().And.Be(parentFingerprint);
	}

	[TestMethod]
	public void When_Fingerprinting_Then_ItIsStableAndDoesNotRevealTheToken()
	{
		PlatformToken.SetForTests(Token);

		PlatformToken.Fingerprint.Should().HaveLength(32).And.Be(PlatformToken.ComputeFingerprint(Token)).And.NotContain("uno_pat_");
	}
}
