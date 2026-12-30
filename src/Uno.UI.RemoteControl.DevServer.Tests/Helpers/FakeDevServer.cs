using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;

namespace Uno.UI.RemoteControl.DevServer.Tests.Helpers;

/// <summary>
/// Accepts the WebSocket connections of a <see cref="RemoteControlClient"/> and can be stopped and started again on
/// the same port. Frames are read and ignored.
/// </summary>
internal sealed class FakeDevServer : IDisposable
{
	private readonly List<WebSocket> _sockets = [];
	private HttpListener? _listener;

	public int Port { get; } = GetFreePort();

	public void Start()
	{
		var listener = new HttpListener();
		listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
		listener.Start();
		_listener = listener;

		_ = AcceptAsync(listener);
	}

	/// <summary>Drops the open connections. New ones are still accepted.</summary>
	public void DropConnections()
	{
		lock (_sockets)
		{
			_sockets.ForEach(socket => socket.Abort());
			_sockets.Clear();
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
				lock (_sockets)
				{
					_sockets.Add(socket);
				}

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

	private static int GetFreePort()
	{
		using var probe = new TcpListener(IPAddress.Loopback, 0);
		probe.Start();
		return ((IPEndPoint)probe.LocalEndpoint).Port;
	}
}
