using Microsoft.Extensions.Logging.Abstractions;
using Uno.UI.RemoteControl.DevServer.Tests.Helpers;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.RemoteControl.DevServer.Tests;

[TestClass]
[DoNotParallelize]
public class Given_HostPlatformToken
{
	private const string Token = "uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD";
	private const string OtherToken = "uno_pat_ZYXWVUTSRQPONMLKJIHGFEDCBA9876543210zyxw";

	public TestContext? TestContext { get; set; }

	private CancellationToken CT => TestContext?.CancellationTokenSource.Token ?? CancellationToken.None;

	[TestMethod]
	[Description("A host started with a token registers that sign-in, and a controller start under another sign-in on its port is refused: exit code 8.")]
	public async Task When_StartedWithAToken_Then_ItRegistersThatSignIn()
	{
		await using var helper = new DevServerTestHelper(NullLogger.Instance, environmentVariables: Variables(Token));
		try
		{
			(await helper.StartAsync(CT)).Should().BeTrue();

			var registration = new AmbientRegistry(NullLogger.Instance).GetActiveDevServerForPort(helper.Port);
			registration.Should().NotBeNull();
			registration!.CredentialFingerprint.Should().Be(FingerprintOf(Token));

			var (exitCode, _) = await helper.RunHostOnceAsync($"--command=start --httpPort {helper.Port}", Variables(OtherToken), CT);
			exitCode.Should().Be(PlatformToken.SignInMismatchExitCode);
		}
		finally
		{
			await helper.StopAsync(CT);
		}
	}

	[TestMethod]
	[Description("A value that isn't a personal access token stops the host before it starts: exit code 1.")]
	public async Task When_StartedWithAMalformedToken_Then_ItExitsWithOne()
	{
		await using var helper = new DevServerTestHelper(NullLogger.Instance);

		var (exitCode, errorOutput) = await helper.RunHostOnceAsync($"--httpPort {helper.Port}", Variables("not-a-token"), CT);

		exitCode.Should().Be(1);
		errorOutput.Should().Contain(PlatformToken.NotATokenMessage);
	}

	private static Dictionary<string, string> Variables(string token) => new()
	{
		[PlatformToken.VariableName] = token,
		["UNO_PLATFORM_TELEMETRY_OPTOUT"] = "true",
	};

	private static string? FingerprintOf(string token)
	{
		PlatformToken.SetForTests(token);
		try
		{
			return PlatformToken.Fingerprint;
		}
		finally
		{
			PlatformToken.SetForTests(null);
		}
	}
}
