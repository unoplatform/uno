using Uno.UI.DevServer.Cli.Helpers;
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
	public void When_NoToken_Then_AnyHostIsAllowed()
		=> HostTokenSupport.Allows(Path.Combine(_dir, "missing.dll")).Should().BeTrue();

	[TestMethod]
	[Description("A host from before tokens would keep the token in its environment, so a client holding one doesn't start it.")]
	public void When_TokenAndHostPredatesTokens_Then_HostIsRefused()
	{
		PlatformToken.SetForTests(Token);
		var host = Path.Combine(_dir, "Uno.UI.RemoteControl.Host.dll");
		TestAssemblies.Emit(host, "Uno.UI.RemoteControl.Host", "Program");

		HostTokenSupport.Allows(host).Should().BeFalse();
	}

	[TestMethod]
	public void When_TokenAndHostSupportsTokens_Then_HostIsAllowed()
	{
		PlatformToken.SetForTests(Token);
		var host = Path.Combine(_dir, "Uno.UI.RemoteControl.Host.dll");
		TestAssemblies.Emit(host, typeof(PlatformToken).Namespace!, nameof(PlatformToken));

		HostTokenSupport.Allows(Path.ChangeExtension(host, ".exe")).Should().BeTrue();
	}
}
