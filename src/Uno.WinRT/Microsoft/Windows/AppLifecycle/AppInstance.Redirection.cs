#nullable enable

#if !__WASM__ && !__ANDROID__ && !__IOS__ && !__MACCATALYST__

using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Uno.Foundation.Logging;

namespace Microsoft.Windows.AppLifecycle;

/// <remarks>
/// Cross-process redirection over a Unix domain socket, one per key, so the single-instancing
/// pattern Windows apps already write — <see cref="FindOrRegisterForKey"/>, then
/// <see cref="RedirectActivationToAsync"/> when <see cref="IsCurrent"/> is false — behaves the
/// same way on desktop Linux and macOS as it does on Windows.
/// </remarks>
public partial class AppInstance
{
	private static readonly JsonSerializerOptions _serializerOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

	private bool _isCurrent = true;
	private bool _ownsKey;
	private Socket? _listener;
	private CancellationTokenSource? _acceptLoop;
	private string? _socketPath;

	/// <summary>Where the per-key sockets live: the session runtime directory when there is one.</summary>
	internal static string RegistryDirectory
	{
		get
		{
			var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
			var root = string.IsNullOrEmpty(runtime)
				? Path.Combine(Path.GetTempPath(), "uno-appinstance-" + Environment.UserName)
				: Path.Combine(runtime, "uno-appinstance");

			Directory.CreateDirectory(root);
			return root;
		}
	}

	private static string SocketPathFor(string key)
	{
		var safe = string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
		return Path.Combine(RegistryDirectory, safe + ".sock");
	}

	private static AppInstance RegisterOrConnect(string key)
	{
		var path = SocketPathFor(key);

		if (TryConnect(path, out var socket))
		{
			return new AppInstance { _key = key, _isCurrent = false, _listener = socket, _socketPath = path };
		}

		// No live owner: take the key. A socket file left behind by a crashed process refuses
		// connections too, so deleting it before listening is the recovery path.
		try
		{
			File.Delete(path);
		}
		catch (IOException)
		{
		}

		var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
		listener.Bind(new UnixDomainSocketEndPoint(path));
		listener.Listen(8);

		// The owner is the current process itself, not a lookalike: GetCurrent() must return the same
		// object so that the launch pipeline's NotifyLaunched() and any Activated subscription land on
		// the instance that owns the key.
		var instance = _current;
		instance._key = key;
		instance._isCurrent = true;
		instance._ownsKey = true;
		instance._listener = listener;
		instance._socketPath = path;
		instance._acceptLoop = new CancellationTokenSource();
		_ = instance.AcceptAsync(instance._acceptLoop.Token);

		return instance;
	}

	private static bool TryConnect(string path, out Socket socket)
	{
		socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
		try
		{
			socket.Connect(new UnixDomainSocketEndPoint(path));
			return true;
		}
		catch (SocketException)
		{
			socket.Dispose();
			socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
			return false;
		}
	}

	private async Task AcceptAsync(CancellationToken token)
	{
		while (!token.IsCancellationRequested && _listener is { } listener)
		{
			Socket connection;
			try
			{
				connection = await listener.AcceptAsync(token);
			}
			catch (Exception)
			{
				return;
			}

			_ = Task.Run(() => HandleAsync(connection, token), token);
		}
	}

	private async Task HandleAsync(Socket connection, CancellationToken token)
	{
		try
		{
			using (connection)
			using (var stream = new NetworkStream(connection, ownsSocket: false))
			using (var reader = new StreamReader(stream))
			{
				while (await reader.ReadLineAsync(token) is { } line)
				{
					if (ActivationMessage.TryParse(line, out var message))
					{
						var arguments = message.ToActivationArguments();
						this.Log().Debug($"redirection received: {arguments.Kind}");
						SetOrRaiseActivation(arguments);
					}
				}
			}
		}
		catch (Exception e)
		{
			this.Log().Warn("redirection connection failed", e);
		}
	}

	private sealed record ActivationMessage(string Kind, string? CommandLine, string? Uri)
	{
		public static bool TryParse(string line, out ActivationMessage message)
		{
			try
			{
				var parsed = JsonSerializer.Deserialize<ActivationMessage>(line, _serializerOptions);
				if (parsed is not null)
				{
					message = parsed;
					return true;
				}
			}
			catch (JsonException)
			{
			}

			message = new ActivationMessage(nameof(ExtendedActivationKind.Launch), null, null);
			return false;
		}

		public AppActivationArguments ToActivationArguments()
			=> Kind == nameof(ExtendedActivationKind.Protocol) && Uri is { } uri
				? AppActivationArguments.CreateProtocol(new ProtocolActivatedEventArgs(new Uri(uri), ApplicationExecutionState.Running))
				: AppActivationArguments.CreateLaunch(new LaunchActivatedEventArgs(ActivationKind.Launch, CommandLine ?? string.Empty));

		public static ActivationMessage From(AppActivationArguments args)
			=> args.Data switch
			{
				ProtocolActivatedEventArgs protocol => new ActivationMessage(nameof(ExtendedActivationKind.Protocol), null, protocol.Uri?.AbsoluteUri),
				LaunchActivatedEventArgs launch => new ActivationMessage(nameof(ExtendedActivationKind.Launch), launch.Arguments, null),
				_ => new ActivationMessage(nameof(ExtendedActivationKind.Launch), Environment.CommandLine, null),
			};
	}
}

#endif
