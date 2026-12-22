using System.IO.Pipes;
using StreamJsonRpc;
using Uno.UI.RemoteControl.VS;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

[TestClass]
public class VsixChannelTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	private readonly string _pipeName = Guid.NewGuid().ToString("N");

	public interface IEcho
	{
		Task<string> EchoAsync(string value);
	}

	[TestMethod]
	[Description("Solution close cancels the hand-off and then waits for it, so a pending connection must stop promptly.")]
	public async Task When_CanceledWhileConnecting_Then_Throws()
	{
		using var cts = new CancellationTokenSource();

		var connect = VsixChannel.ConnectAsync(_pipeName, [], [], new RecordingVsLogger(), cts.Token);
		connect.IsCompleted.Should().BeFalse();
		await cts.CancelAsync();

		var act = () => connect.WaitAsync(Timeout);
		await act.Should().ThrowAsync<OperationCanceledException>();
	}

	[TestMethod]
	public async Task When_Connected_Then_RemoteServiceIsUsable_And_DisposeDisconnects()
	{
		using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
		var accept = server.WaitForConnectionAsync();

		var sut = await VsixChannel.ConnectAsync(_pipeName, [typeof(IEcho)], [], new RecordingVsLogger(), CancellationToken.None);
		await accept.WaitAsync(Timeout);
		using var serverRpc = JsonRpc.Attach(server, new Echo());

		var echo = (IEcho?)sut.Services.GetService(typeof(IEcho));
		(await echo!.EchoAsync("ping").WaitAsync(Timeout)).Should().Be("ping");

		await sut.DisposeAsync();

		await serverRpc.Completion.WaitAsync(Timeout);
		sut.Services.GetService(typeof(IEcho)).Should().BeNull();
	}

	[TestMethod]
	[Description("A remote service proxy closes the connection when disposed; the channel must also do it without one.")]
	public async Task When_DisposedWithoutRemoteService_Then_Disconnects()
	{
		using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
		var accept = server.WaitForConnectionAsync();

		var sut = await VsixChannel.ConnectAsync(_pipeName, [], [], new RecordingVsLogger(), CancellationToken.None);
		await accept.WaitAsync(Timeout);
		using var serverRpc = JsonRpc.Attach(server);

		await sut.DisposeAsync();

		await serverRpc.Completion.WaitAsync(Timeout);
	}

	private sealed class Echo : IEcho
	{
		public Task<string> EchoAsync(string value) => Task.FromResult(value);
	}
}
