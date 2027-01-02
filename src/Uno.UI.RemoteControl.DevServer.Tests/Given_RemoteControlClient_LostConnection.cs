using System.Collections.Concurrent;
using Uno.UI.RemoteControl.DevServer.Tests.Helpers;
using static Uno.UI.RemoteControl.RemoteControlStatus;
using UnoLogLevel = Uno.Foundation.Logging.LogLevel;

namespace Uno.UI.RemoteControl.DevServer.Tests;

/// <summary>
/// What <see cref="RemoteControlClient"/> reports and logs when the dev-server goes away and comes back.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class Given_RemoteControlClient_LostConnection
{
	private const string MessageContent = "some/path";
	private static readonly TimeSpan _retryInterval = TimeSpan.FromMilliseconds(200);

	// Longer than the retry interval, and long enough for a busy machine to see that the socket is closed.
	private static readonly TimeSpan _settleDelay = TimeSpan.FromSeconds(1);

	private readonly FakeDevServer _server = new();
	// Filled from the senders and from the keep-alive timers.
	private readonly ConcurrentQueue<string> _refused = new();
	private readonly ConcurrentQueue<ConnectionState> _states = new();

	[TestInitialize]
	public void Setup() => RemoteControlClientLogs.Clear();

	[TestCleanup]
	public void Cleanup() => _server.Dispose();

	[TestMethod]
	[Description("While the dev-server is down: one warning, no error, and each refused message at Debug.")]
	public async Task When_ServerIsDown_Then_OneWarningAndRefusedSendsAtDebug()
	{
		await using var client = await ConnectAsync();
		_server.Stop();

		await SendAfterRetryIntervalAsync(client, count: 3);
		await SendAfterRetryIntervalAsync(client, count: 1);

		_refused.Should().HaveCount(4, "SendMessageFailed is raised for each refused message");
		RemoteControlClientLogs.At(UnoLogLevel.Error).Should().BeEmpty();
		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().ContainSingle(
			"a second failed attempt is not a second loss").Which.Should().Contain("lost").And.Contain($"127.0.0.1:{_server.Port}");
		RemoteControlClientLogs.At(UnoLogLevel.Debug).Where(m => m.Contains(ProcessorsDiscovery.Name)).Should().HaveCount(4)
			.And.NotContain(m => m.Contains(MessageContent), "the content of a message is never logged");
	}

	[TestMethod]
	[Description("A failed reconnect has no transport: it must not be reported as Connected.")]
	public async Task When_ReconnectFails_Then_StatusIsDisconnected()
	{
		await using var client = await ConnectAsync();
		_server.Stop();
		_states.Clear();

		await SendAfterRetryIntervalAsync(client, count: 1);

		client.Status.State.Should().Be(ConnectionState.Disconnected);
		_states.SkipWhile(state => state is not ConnectionState.Reconnecting).Should().NotBeEmpty()
			.And.NotContain(ConnectionState.Connected, "Hot Design and the App MCP client register again on Connected");
	}

	[TestMethod]
	[Description("A loss inside the retry interval: the send is refused, not thrown, which would stop the keep-alive.")]
	public async Task When_LostWithinRetryInterval_Then_SendIsRefused()
	{
		await using var client = await ConnectAsync();
		client.ConnectionRetryInterval = TimeSpan.FromMinutes(1);
		_server.Stop();
		await Task.Delay(_settleDelay);

		await SendAsync(client);

		client.Status.State.Should().Be(ConnectionState.Disconnected);
		_refused.Should().ContainSingle();
	}

	[TestMethod]
	[Description("When the dev-server is back: one information line, and a later loss is a new warning.")]
	public async Task When_ServerIsBack_Then_OneNote_And_NextLossWarnsAgain()
	{
		await using var client = await ConnectAsync();
		_server.Stop();
		await SendAfterRetryIntervalAsync(client, count: 1);

		_server.Start();
		await SendAfterRetryIntervalAsync(client, count: 3);
		await _server.WaitForConnectionAsync();

		client.Status.State.Should().Be(ConnectionState.Connected);
		_refused.Should().ContainSingle("only the message sent while the server was down is refused");
		RemoteControlClientLogs.At(UnoLogLevel.Information).Should().ContainSingle().Which.Should().Contain("restored");
		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().ContainSingle();

		_server.Stop();
		await SendAfterRetryIntervalAsync(client, count: 1);

		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().HaveCount(2);
	}

	[TestMethod]
	[Description("Messages sent at the same time share one reconnect, so the loss and the return are logged once each.")]
	public async Task When_ConcurrentSends_Then_LossAndReturnAreLoggedOnce()
	{
		await using var client = await ConnectAsync();
		_server.DropConnections();
		await Task.Delay(_settleDelay);
		_states.Clear();

		await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => SendAsync(client))));

		_refused.Should().BeEmpty("the server still accepts connections");
		_states.Should().ContainSingle(state => state == ConnectionState.Reconnecting);
		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().ContainSingle();
		RemoteControlClientLogs.At(UnoLogLevel.Information).Should().ContainSingle();
	}

	[TestMethod]
	[Description("A StatusChanged handler that sends while the client starts to reconnect does not start a second reconnect.")]
	public async Task When_HandlerSendsOnReconnecting_Then_OneReconnect()
	{
		await using var client = await ConnectAsync();
		Task? sent = null;
		var isSending = false;
		client.StatusChanged += (_, status) =>
		{
			if (status.State is ConnectionState.Reconnecting && !isSending)
			{
				isSending = true;
				sent = SendAsync(client);
			}
		};
		_server.DropConnections();

		await SendAfterRetryIntervalAsync(client, count: 1);
		await sent!;

		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().ContainSingle();
		RemoteControlClientLogs.At(UnoLogLevel.Information).Should().ContainSingle();
	}

	[TestMethod]
	[Description("A client disposed by a StatusChanged handler does not come back to life.")]
	public async Task When_HandlerDisposesOnReconnecting_Then_NoReconnect()
	{
		var client = await ConnectAsync();
		var disposed = Task.CompletedTask;
		client.StatusChanged += (_, status) =>
		{
			if (status.State is ConnectionState.Reconnecting)
			{
				disposed = client.DisposeAsync().AsTask();
			}
		};
		_server.DropConnections();

		await SendAfterRetryIntervalAsync(client, count: 1);
		await disposed;

		_refused.Should().ContainSingle();
		RemoteControlClientLogs.At(UnoLogLevel.Information).Should().BeEmpty("the client does not reconnect");
	}

	[TestMethod]
	[Description("An app that never connected gets the startup error, and nothing more for each message.")]
	public async Task When_NeverConnected_Then_OnlyTheStartupErrorIsLogged()
	{
		await using var client = CreateClient();
		await client.WaitForConnection();

		await SendAfterRetryIntervalAsync(client, count: 3);

		client.Status.State.Should().Be(ConnectionState.ConnectionFailed);
		_refused.Should().HaveCount(3);
		RemoteControlClientLogs.At(UnoLogLevel.Error).Should().ContainSingle().Which.Should().Contain("all endpoints failed");
		RemoteControlClientLogs.At(UnoLogLevel.Warning).Should().BeEmpty("a connection that never existed is not lost");
	}

	private async Task<RemoteControlClient> ConnectAsync()
	{
		_server.Start();
		var client = CreateClient();
		await client.WaitForConnection();
		await _server.WaitForConnectionAsync();
		client.Status.State.Should().Be(ConnectionState.Connected);

		return client;
	}

	private RemoteControlClient CreateClient()
	{
		var client = RemoteControlClient.Initialize(typeof(object), [new ServerEndpointAttribute("127.0.0.1", _server.Port)]);
		client.ConnectionRetryInterval = _retryInterval;
		client.SendMessageFailed += (_, args) =>
		{
			// The keep-alive timer also sends, at times the tests do not control.
			if (args.Message is ProcessorsDiscovery)
			{
				_refused.Enqueue(args.Message.Name);
			}
		};
		client.StatusChanged += (_, status) =>
		{
			// The event is also raised for a late pong, with the same state.
			lock (_states)
			{
				if (_states.IsEmpty || _states.Last() != status.State)
				{
					_states.Enqueue(status.State);
				}
			}
		};

		return client;
	}

	private static async Task SendAfterRetryIntervalAsync(RemoteControlClient client, int count)
	{
		await Task.Delay(_settleDelay);
		for (var i = 0; i < count; i++)
		{
			await SendAsync(client);
		}
	}

	private static Task SendAsync(RemoteControlClient client)
		=> client.SendMessage(new ProcessorsDiscovery(MessageContent));
}
