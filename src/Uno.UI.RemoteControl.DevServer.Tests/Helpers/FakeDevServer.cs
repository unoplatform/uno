using System.Net;
using System.Net.WebSockets;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

/// <summary>
/// Accepts the WebSocket connections of a <see cref="RemoteControlClient"/> and can be stopped and started again on
/// the same port. Frames are read and ignored.
/// </summary>
internal sealed class FakeDevServer : IDisposable
{
	private readonly List<HttpListenerContext> _connections = [];
	private readonly SemaphoreSlim _accepted = new(0);
	private HttpListener? _listener;

	public int Port { get; } = DevServerTestHelper.GetRandomPort();

	public void Start()
	{
		var listener = new HttpListener();
		listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
		listener.Start();
		_listener = listener;

		_ = AcceptAsync(listener);
	}

	/// <summary>
	/// Waits for the next connection. A client can see its connection open before the server has it: dropping the
	/// connections without waiting would miss it.
	/// </summary>
	public async Task WaitForConnectionAsync()
		=> (await _accepted.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeTrue("the client should connect");

	/// <summary>Drops the open connections. New ones are still accepted.</summary>
	public void DropConnections()
	{
		lock (_connections)
		{
			// WebSocket.Abort leaves the TCP connection of an HttpListener open.
			_connections.ForEach(connection => connection.Response.Abort());
			_connections.Clear();
		}
	}

	public void Stop()
	{
		_listener?.Close();
		_listener = null;
		DropConnections();
	}

	public void Dispose() => Stop();

	private async Task AcceptAsync(HttpListener listener)
	{
		try
		{
			while (true)
			{
				var context = await listener.GetContextAsync();
				var socket = (await context.AcceptWebSocketAsync(subProtocol: null)).WebSocket;
				lock (_connections)
				{
					_connections.Add(context);
				}

				_accepted.Release();

				_ = DrainAsync(socket);
			}
		}
		catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
		{
			// Stopped
		}
	}

	private static async Task DrainAsync(WebSocket socket)
	{
		var buffer = new byte[4096];
		try
		{
			while (socket.State is WebSocketState.Open)
			{
				await socket.ReceiveAsync(buffer, CancellationToken.None);
			}
		}
		catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException or IOException)
		{
			// Dropped
		}
	}
}
