using System.IO;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

/// <summary>
/// Regression tests that verify the VS extension reflection-probed types and constructor signatures
/// in EntryPoint.cs remain stable. The VS extension (DevServerLauncher) uses reflection to probe
/// these type names and constructor signatures. Any change would break the extension.
/// </summary>
[TestClass]
public class EntryPointRegressionTests
{
	private static string GetEntryPointSourcePath()
	{
		// Navigate from test assembly output to the VS project source
		var testDir = Path.GetDirectoryName(typeof(EntryPointRegressionTests).Assembly.Location)!;
		var srcRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
		return Path.Combine(srcRoot, "Uno.UI.RemoteControl.VS", "EntryPoint.cs");
	}

	private static string ReadEntryPointSource()
	{
		var path = GetEntryPointSourcePath();
		if (!File.Exists(path))
		{
			Assert.Inconclusive($"EntryPoint.cs not found at expected path: {path}. This test requires the source tree.");
		}

		return File.ReadAllText(path);
	}

	[TestMethod]
	public void EntryPoint_Namespace_IsCorrect()
	{
		var source = ReadEntryPointSource();
		source.Should().Contain("namespace Uno.UI.RemoteControl.VS;");
	}

	[TestMethod]
	public void EntryPoint_ClassName_IsPublicPartial()
	{
		var source = ReadEntryPointSource();
		source.Should().Contain("public partial class EntryPoint");
	}

	[TestMethod]
	public void EntryPoint_V2Constructor_HasGlobalPropertiesProvider()
	{
		var source = ReadEntryPointSource();
		// V2 constructor signature: (DTE2, string, AsyncPackage, Action<Func<Task<Dictionary<string, string>>>>, Func<Task>)
		source.Should().Contain("Action<Func<Task<Dictionary<string, string>>>> globalPropertiesProvider");
	}

	[TestMethod]
	public void EntryPoint_V3Constructor_HasVsixChannelHandle()
	{
		var source = ReadEntryPointSource();
		// V3 constructor signature: (DTE2, string, AsyncPackage, string vsixChannelHandle)
		source.Should().Contain("string vsixChannelHandle)");
	}

	[TestMethod]
	[Description("The VS extension awaits an IAsyncDisposable flavor when the loaded EntryPoint exposes one and falls " +
		"back to IDisposable for older DevServer packages. All three contracts must stay on the class.")]
	public void EntryPoint_ExposesAsyncAndSyncDispose()
	{
		var source = ReadEntryPointSource();

		var declaration = source.Split('\n').Single(line => line.Contains("public partial class EntryPoint :"));
		declaration.Should().Contain("IDisposable");
		declaration.Should().Contain(" IAsyncDisposable");
		declaration.Should().Contain("VsThreading.IAsyncDisposable");

		source.Should().Contain("using VsThreading = Microsoft.VisualStudio.Threading;");
		source.Should().Contain("public void Dispose()");
		source.Should().Contain("public ValueTask DisposeAsync()");
		source.Should().Contain("Task VsThreading.IAsyncDisposable.DisposeAsync()");
	}

	[TestMethod]
	[Description("The IDE channel client must be connected with the dev-server token: nothing else disposes it, " +
		"so a client left by an exited or replaced host would keep waiting for a pipe that never comes (#24419).")]
	public void EntryPoint_IdeChannelClient_IsTiedToDevServerLifetime()
	{
		ReadEntryPointSource().Should().Contain("_ideChannelClient.ConnectToHost(devServerCt.Token);");
	}

	[TestMethod]
	[Description("EnsureServerAsync must consult DevServerHostDiscovery before spawning a host. " +
		"Without this call, the legacy in-process spawn races with the CLI-driven launch flow " +
		"(uno.studio VS extension, future VS Code / Rider plugins) and the user ends up with two " +
		"phantom DevServer hosts on different ports for the same solution.")]
	public void EntryPoint_EnsureServerAsync_ConsultsDevServerHostDiscoveryBeforeSpawn()
	{
		var source = ReadEntryPointSource();

		// The probe must be wired in before the spawn (the `var pipeGuid = Guid.NewGuid();` line).
		source.Should().Contain("DevServerHostDiscovery");
		source.Should().Contain("TryFindHostAsync");

		// Cheap structural pin: the probe call comes before the spawn argument string.
		var probeIndex = source.IndexOf("TryFindHostAsync", StringComparison.Ordinal);
		var spawnIndex = source.IndexOf("Uno.UI.RemoteControl.Host.dll", StringComparison.Ordinal);
		probeIndex.Should().BeGreaterThan(0, "the discovery probe must be present");
		spawnIndex.Should().BeGreaterThan(0, "the legacy spawn line must still exist");
		probeIndex.Should().BeLessThan(spawnIndex, "the probe must run before the spawn so we can short-circuit");
	}
}
