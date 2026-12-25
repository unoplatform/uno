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
	public void When_BothUseTheSameToken_Then_DevServerIsReused()
	{
		PlatformToken.SetForTests(Token);
		var running = Registration(PlatformToken.ComputeFingerprint(Token));

		AmbientRegistry.EnsureSameSignIn(running).Should().BeSameAs(running);
	}

	[TestMethod]
	public void When_NeitherHasAToken_Then_DevServerIsReused()
	{
		var running = Registration(fingerprint: null);

		AmbientRegistry.EnsureSameSignIn(running).Should().BeSameAs(running);
	}

	[TestMethod]
	[Description("A token client never adopts a devserver signed in otherwise, including one from a version that records no fingerprint.")]
	[DataRow(null)]
	[DataRow(OtherToken)]
	public void When_ClientHasATokenAndDevServerDiffers_Then_ReuseIsRefused(string? runningToken)
	{
		PlatformToken.SetForTests(Token);
		var running = Registration(runningToken is null ? null : PlatformToken.ComputeFingerprint(runningToken));

		var reuse = () => AmbientRegistry.EnsureSameSignIn(running);

		reuse.Should().Throw<DevServerSignInMismatchException>().WithMessage("*different sign-in*")
			.Which.Registration.Should().BeSameAs(running);
	}

	[TestMethod]
	[Description("A client without a token never adopts a devserver that runs on one.")]
	public void When_DevServerHasATokenAndClientHasNone_Then_ReuseIsRefused()
	{
		var running = Registration(PlatformToken.ComputeFingerprint(Token));

		var reuse = () => AmbientRegistry.EnsureSameSignIn(running);

		reuse.Should().Throw<DevServerSignInMismatchException>();
	}

	[TestMethod]
	public void When_NoDevServerIsRunning_Then_NothingIsReused()
	{
		PlatformToken.SetForTests(Token);

		AmbientRegistry.EnsureSameSignIn(null).Should().BeNull();
	}

	private static AmbientRegistry.DevServerRegistration Registration(string? fingerprint)
		=> new() { ProcessId = 1, Port = 1234, CredentialFingerprint = fingerprint };
}
