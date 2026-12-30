#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using Uno.Extensions;
using Uno.Foundation;
using Uno.Foundation.Logging;
using Uno.UI.RemoteControl.Helpers;
using Uno.UI.RemoteControl.HotReload;
using Uno.UI.RemoteControl.HotReload.Messages;
using Uno.UI.RemoteControl.Messages;
using Uno.UI.RemoteControl.Messaging;
using Windows.Storage;
using static Uno.UI.RemoteControl.RemoteControlStatus;

namespace Uno.UI.RemoteControl;

public partial class RemoteControlClient : IRemoteControlClient, IAsyncDisposable
{
	// Pre-configured options for the next Initialize call, set by PreConfigureNextInstance.
	private static RemoteControlClientOptions? _pendingInstanceOptions;

	// All clients created via Initialize/CreateAdditional, tracked as weak references
	// so disposed/collected clients are automatically pruned.
	private static readonly List<WeakReference<RemoteControlClient>> _clients = new();
	private static readonly object _clientsLock = new();

	private readonly string? _additionalServerProcessorsDiscoveryPath;
	private readonly bool _autoRegisterAppIdentity;
	private readonly IFrameTransport? _connectionTransportOverride;

	public delegate void RemoteControlFrameReceivedEventHandler(object sender, ReceivedFrameEventArgs args);

	public delegate void RemoteControlClientEventEventHandler(object sender, ClientEventEventArgs args);

	public delegate void SendMessageFailedEventHandler(object sender, SendMessageFailedEventArgs args);

	public static RemoteControlClient? Instance
	{
		get => _instance;
		private set
		{
			_instance = value;

			if (value is { })
			{
				while (Interlocked.Exchange(ref _waitingList, null) is { } waitingList)
				{
					foreach (var action in waitingList)
					{
						action(value);
					}
				}
			}
		}
	}

	/// <summary>
	/// Gets all currently active (non-disposed, non-collected) remote control clients,
	/// including both the default <see cref="Instance"/> and additional clients created
	/// for secondary apps loaded in shared ALCs.
	/// </summary>
	public static IReadOnlyList<RemoteControlClient> ActiveClients
	{
		get
		{
			lock (_clientsLock)
			{
				// Prune dead references and return alive clients
				var alive = new List<RemoteControlClient>(_clients.Count);
				_clients.RemoveAll(wr => !wr.TryGetTarget(out _));
				foreach (var wr in _clients)
				{
					if (wr.TryGetTarget(out var client))
					{
						alive.Add(client);
					}
				}

				return alive;
			}
		}
	}

	private static IReadOnlyCollection<Action<RemoteControlClient>>? _waitingList;

	/// <summary>
	/// Add a callback to be called when the Instance is available.
	/// </summary>
	/// <remarks>
	/// Will be called synchronously if the instance is already available, no need to check for it before.
	/// </remarks>
	public static void OnRemoteControlClientAvailable(Action<RemoteControlClient> action)
	{
		if (Instance is { } i1)
		{
			action(i1);
		}
		else
		{
			// Thread-safe way to add the action to a waiting list for the client to be available
			while (true)
			{
				var waitingList = _waitingList;
				IReadOnlyCollection<Action<RemoteControlClient>> newList = waitingList is null
					? [action]
					: [.. waitingList, action];

				if (Instance is { } i2) // Last chance to avoid the waiting list
				{
					action(i2);
					break;
				}

				if (ReferenceEquals(Interlocked.CompareExchange(ref _waitingList, newList, waitingList), waitingList))
				{
					break;
				}
			}
		}
	}

	/// <summary>
	/// Removes queued <see cref="OnRemoteControlClientAvailable"/> callbacks whose target lives in a collectible
	/// (non-default) <see cref="AssemblyLoadContext"/>. Such callbacks are registered by code in a previewed app's
	/// ALC waiting for the default <see cref="Instance"/>; when that app only ever creates additional clients
	/// (<see cref="CreateAdditional"/>, with SetAsDefaultInstance=false) the waiting list never drains, so the
	/// captured per-ALC closures pin the collectible ALC after unload. Called on ALC teardown.
	/// </summary>
	internal static void RemoveCollectibleAlcWaitingCallbacks()
	{
		while (true)
		{
			var current = _waitingList;
			if (current is null || current.Count == 0)
			{
				return;
			}

			var changed = false;
			var kept = new List<Action<RemoteControlClient>>(current.Count);
			foreach (var action in current)
			{
				var filtered = FilterCollectibleInvocations(action, IsCollectibleTarget);
				if (filtered is null)
				{
					changed = true; // every invocation-list entry was collectible — drop the callback
				}
				else
				{
					changed |= !ReferenceEquals(filtered, action); // some entries dropped, callback rebuilt
					kept.Add(filtered);
				}
			}

			if (!changed)
			{
				return; // nothing collectible to remove
			}

			IReadOnlyCollection<Action<RemoteControlClient>>? next = kept.Count == 0 ? null : kept.ToArray();
			if (ReferenceEquals(Interlocked.CompareExchange(ref _waitingList, next, current), current))
			{
				return;
			}
		}

		static bool IsCollectibleTarget(Action<RemoteControlClient> action)
		{
			var declaringType = action.Target?.GetType() ?? action.Method.DeclaringType;
			if (declaringType is null)
			{
				return false;
			}

			var alc = AssemblyLoadContext.GetLoadContext(declaringType.Assembly);
			return alc is not null && alc != AssemblyLoadContext.Default && alc.IsCollectible;
		}
	}

	/// <summary>
	/// Filters a (possibly multicast) waiting-list callback down to the invocation-list entries that do
	/// NOT satisfy <paramref name="isCollectible"/>. A combined delegate's <c>Target</c>/<c>Method</c>
	/// reflect only one invocation-list entry, so classifying the whole delegate by those would wrongly
	/// drop unrelated callbacks fused into it. This walks each entry individually and rebuilds a delegate
	/// from the survivors.
	/// </summary>
	/// <returns>
	/// The same instance when no entry is collectible; a new delegate of the surviving entries when only
	/// some are; or <c>null</c> when every entry is collectible (the callback should be removed entirely).
	/// </returns>
	internal static Action<RemoteControlClient>? FilterCollectibleInvocations(
		Action<RemoteControlClient> action,
		Func<Action<RemoteControlClient>, bool> isCollectible)
	{
		var invocationList = action.GetInvocationList();
		if (invocationList.Length == 1)
		{
			return isCollectible(action) ? null : action;
		}

		var survivors = new List<Delegate>(invocationList.Length);
		var removedAny = false;
		foreach (var entry in invocationList)
		{
			if (isCollectible((Action<RemoteControlClient>)entry))
			{
				removedAny = true;
			}
			else
			{
				survivors.Add(entry);
			}
		}

		if (!removedAny)
		{
			return action;
		}

		// Rebuild the survivor delegate once rather than re-combining on each kept entry.
		return (Action<RemoteControlClient>?)Delegate.Combine(survivors.ToArray());
	}

	/// <summary>
	/// Initializes the remote control client for the current application.
	/// </summary>
	/// <param name="appType">The type of the application entry point (usually your App type).</param>
	/// <returns>The initialized RemoteControlClient singleton instance.</returns>
	/// <remarks>
	/// This is the primary initialization entry point used by applications. It is invoked by generated code
	/// in debug builds (see Uno XAML source generator) and relies on discovery of the dev-server endpoint via
	/// environment variables or assembly attributes emitted at build time by the IDE integration.
	/// </remarks>
	public static RemoteControlClient Initialize(Type appType)
	{
		var pendingOptions = Interlocked.Exchange(ref _pendingInstanceOptions, null);
		var options = pendingOptions ?? RemoteControlClientOptions.DefaultClient;

		return CreateClient(appType, endpoints: null, additionalServerProcessorsDiscoveryPath: null, options: options);
	}

	/// <summary>
	/// Initializes the remote control client with explicit server endpoints.
	/// </summary>
	/// <param name="appType">The type of the application entry point.</param>
	/// <param name="endpoints">Optional list of fallback endpoints to try when connecting to the dev-server.</param>
	/// <returns>The initialized RemoteControlClient singleton instance.</returns>
	/// <remarks>
	/// This overload is internal and mainly intended for tests and advanced scenarios. It allows providing explicit
	/// endpoints that will be used as a fallback in addition to values coming from environment variables or
	/// assembly-level attributes. Typical application code should call <see cref="Initialize(Type)"/>.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	internal static RemoteControlClient Initialize(Type appType, ServerEndpointAttribute[]? endpoints)
		=> CreateClient(appType, endpoints, additionalServerProcessorsDiscoveryPath: null, options: RemoteControlClientOptions.DefaultClient);

	/// <summary>
	/// Initializes the remote control client with explicit server endpoints and an additional processors discovery path.
	/// </summary>
	/// <param name="appType">The type of the application entry point.</param>
	/// <param name="endpoints">Optional list of fallback endpoints to try when connecting to the dev-server.</param>
	/// <param name="additionalServerProcessorsDiscoveryPath">An optional absolute or relative path used to discover additional server processors.</param>
	/// <param name="autoRegisterAppIdentity">Whether to automatically register the app identity (mvid - platform...) with the dev-server.</param>
	/// <returns>The initialized RemoteControlClient singleton instance.</returns>
	/// <remarks>
	/// This overload is internal and primarily used by tests to inject additional server processors or assemblies
	/// during discovery, and to control the endpoints to connect to. Application code should use <see cref="Initialize(Type)"/>.
	/// </remarks>
	[EditorBrowsable(EditorBrowsableState.Never)]
	internal static RemoteControlClient Initialize(
		Type appType,
		ServerEndpointAttribute[]? endpoints,
		string? additionalServerProcessorsDiscoveryPath,
		bool autoRegisterAppIdentity = true)
		=> CreateClient(
			appType,
			endpoints,
			additionalServerProcessorsDiscoveryPath,
			RemoteControlClientOptions.DefaultClient with { AutoRegisterAppIdentity = autoRegisterAppIdentity });

	/// <summary>
	/// Creates an additional remote control client independent from <see cref="Instance"/>.
	/// </summary>
	/// <param name="appType">The type of the application entry point.</param>
	/// <param name="transport">The pre-connected transport to use for this client.</param>
	/// <param name="options">Additional client options. Defaults to <see cref="RemoteControlClientOptions.AdditionalClient"/>.</param>
	/// <returns>The initialized additional client instance.</returns>
	public static RemoteControlClient CreateAdditional(Type appType, IFrameTransport transport, RemoteControlClientOptions? options = null)
	{
		if (transport is null)
		{
			throw new ArgumentNullException(nameof(transport));
		}

		var effectiveOptions = (options ?? RemoteControlClientOptions.AdditionalClient) with { ConnectionTransportOverride = transport };
		if (effectiveOptions.SetAsDefaultInstance)
		{
			throw new ArgumentException("Additional client options must not set SetAsDefaultInstance=true.", nameof(options));
		}

		return CreateClient(appType, endpoints: null, additionalServerProcessorsDiscoveryPath: null, effectiveOptions);
	}

	private static RemoteControlClient CreateClient(
		Type appType,
		ServerEndpointAttribute[]? endpoints,
		string? additionalServerProcessorsDiscoveryPath,
		RemoteControlClientOptions options)
	{
		Messaging.RemoteControlJsonOptions.SetSourceGeneratedContext(RemoteControlJsonContext.Default);

		var client = new RemoteControlClient(
			appType,
			endpoints,
			additionalServerProcessorsDiscoveryPath,
			options);

		// Track every client as a weak reference for ActiveClients enumeration.
		lock (_clientsLock)
		{
			// Prune dead references while we're here
			_clients.RemoveAll(wr => !wr.TryGetTarget(out _));
			_clients.Add(new WeakReference<RemoteControlClient>(client));
		}

		if (options.SetAsDefaultInstance)
		{
			var previous = Instance;
			Instance = client;
			if (previous is not null && !ReferenceEquals(previous, client))
			{
				_ = DisposePreviousInstanceAsync(previous);
			}
		}

		return client;
	}

	private static async Task DisposePreviousInstanceAsync(RemoteControlClient client)
	{
		try { await client.DisposeAsync(); }
		catch { /* Best effort cleanup */ }
	}

	public event RemoteControlFrameReceivedEventHandler? FrameReceived;
	public event RemoteControlClientEventEventHandler? ClientEvent;
	public event SendMessageFailedEventHandler? SendMessageFailed;

	/// <summary>
	/// Application type used to initialize this client.
	/// </summary>
	public Type AppType { get; }

	/// <summary>
	/// Pre-configures options for the next <see cref="Initialize(Type)"/> call.
	/// Used by host applications to inject a DevServer transport and specify that
	/// the nested app should be the default instance in its ALC.
	/// </summary>
	/// <param name="options">
	/// The options to apply to the next <see cref="Initialize(Type)"/> call.
	/// Use <see cref="RemoteControlClientOptions.ConnectionTransportOverride"/> to inject a transport.
	/// </param>
	public static void PreConfigureNextInstance(RemoteControlClientOptions options)
		=> _pendingInstanceOptions = options ?? throw new ArgumentNullException(nameof(options));

	/// <summary>
	/// Gets the minimum interval between re-connection attempts.
	/// </summary>
	/// <remarks>This applies only if a connection has been established once and has been lost by then.</remarks>
	public TimeSpan ConnectionRetryInterval { get; internal set; } = TimeSpan.FromSeconds(5);

	private readonly StatusSink _status;
	private static readonly TimeSpan _keepAliveInterval = KeepAliveMessage.Interval;
	private static RemoteControlClient? _instance;
	private readonly (string endpoint, int port)[]? _serverAddresses;
	private readonly Dictionary<string, IClientProcessor> _processors = new();
	private readonly List<IRemoteControlPreProcessor> _preprocessors = new();
	private readonly Lock _connectionGate = new();
	private Task<Connection?> _connection; // null if no server, transport only null if connection was established once but lost since then
	private Timer? _keepAliveTimer;
	private KeepAliveMessage _ping = new();

	private record Connection(RemoteControlClient Owner, Uri EndPoint, Stopwatch Since, IFrameTransport? Transport)
		: IAsyncDisposable
	{
		private static class States
		{
			public const int Ready = 0;
			public const int Active = 1;
			public const int Disposed = 255;
		}

		private readonly CancellationTokenSource _ct = new();
		private int _state = Transport is null ? States.Disposed : States.Ready;

		public bool IsConnected => Transport is { IsConnected: true };

		public void EnsureActive()
		{
			if (Interlocked.CompareExchange(ref _state, States.Active, States.Ready) is States.Ready)
			{
				// Scope the diagnostics sink to ProcessMessages' execution flow and restore the
				// caller's ambient value afterwards. EnsureActive runs on the caller (e.g. UI)
				// thread; assigning DevServerDiagnostics.Current unscoped would persist the sink
				// in that thread's ambient ExecutionContext and flow it into every context
				// captured thereafter (timers, continuations, dispatcher enqueues), pinning the
				// StatusSink → owner graph and any collectible AssemblyLoadContext it reaches.
				var previousSink = DevServerDiagnostics.Current;
				DevServerDiagnostics.Current = Owner._status;
				try
				{
					_ = Owner.ProcessMessages(Transport!, _ct.Token);
				}
				finally
				{
					DevServerDiagnostics.Current = previousSink;
				}
			}
		}

		/// <inheritdoc />
		public async ValueTask DisposeAsync()
		{
			_state = States.Disposed;
			await _ct.CancelAsync();
			_ct.Dispose();

			if (Transport is not null)
			{
				try
				{
					await Transport.CloseAsync();
				}
				catch { }

				Transport.Dispose();
			}
		}
	}

	private RemoteControlClient(Type appType,
		ServerEndpointAttribute[]? endpoints = null,
		string? additionalServerProcessorsDiscoveryPath = null,
		RemoteControlClientOptions? options = null)
	{
		var effectiveOptions = options ?? RemoteControlClientOptions.DefaultClient;

		AppType = appType;
		_additionalServerProcessorsDiscoveryPath = additionalServerProcessorsDiscoveryPath;
		_autoRegisterAppIdentity = effectiveOptions.AutoRegisterAppIdentity;
		_connectionTransportOverride = effectiveOptions.ConnectionTransportOverride;

		_status = new StatusSink(this, effectiveOptions.RegisterDiagnosticView);
		var error = default(ConnectionError?);

		// Environment variables are the first priority as they are used by runtime tests engine to test hot-reload.
		// They should be considered as the default values and in any case they must take precedence over the assembly-provided values.
		if (Environment.GetEnvironmentVariable("UNO_DEV_SERVER_HOST") is { Length: > 0 } host
			&& Environment.GetEnvironmentVariable("UNO_DEV_SERVER_PORT") is { Length: > 0 } portRaw
			&& int.TryParse(portRaw, out var port))
		{
			_serverAddresses = new[] { (host, port) };
		}

		// Get the addresses from the assembly attributes set by the code-gen in debug (i.e. from the IDE)
		if (_serverAddresses is null or { Length: 0 }
			&& appType.Assembly.GetCustomAttributes(typeof(ServerEndpointAttribute), false) is ServerEndpointAttribute[] { Length: > 0 } embeddedEndpoints)
		{
			IEnumerable<(string endpoint, int port)> GetAddresses()
			{
				foreach (var endpoint in embeddedEndpoints)
				{
					if (endpoint.Port is 0 && !Uri.TryCreate(endpoint.Endpoint, UriKind.Absolute, out _))
					{
						this.Log().LogInfo($"Failed to get dev-server port from the IDE for endpoint {endpoint.Endpoint}.");
					}
					else
					{
						yield return (endpoint.Endpoint, endpoint.Port);
					}
				}
			}

			_serverAddresses = GetAddresses().ToArray();
			if (_serverAddresses is { Length: 0 })
			{
				error = ConnectionError.EndpointWithoutPort;
				this.Log().LogError(
					"Some endpoint for uno's dev-server has been configured in your application, but all are invalid (port is missing?). "
					+ "This can usually be fixed with a **rebuild** of your application. "
					+ "If not, make sure you have the latest version of the uno's extensions installed in your IDE and restart your IDE.");
			}
			else
			{
				var serverPort = _serverAddresses.Select(addr => addr.port).Where(p => p > 0).FirstOrDefault();
				if (serverPort > 0)
				{
					_serverAddresses = BuildAddressListWithLoopback(_serverAddresses, GetDevServerHostCandidates(), serverPort);
				}
			}
		}

		if (_serverAddresses is null or { Length: 0 })
		{
			_serverAddresses = endpoints
				?.Select(ep => (ep.Endpoint, ep.Port))
				.ToArray();
		}

		if (effectiveOptions.EnableHotReloadProcessor)
		{
			// Enable hot-reload
			// Note: We register the HR processor even if we _serverAddresses is empty. This is to make sure to create the HR indicator.
			RegisterProcessor(new HotReload.ClientHotReloadProcessor(this));
			_status.RegisterRequiredServerProcessor("Uno.UI.RemoteControl.Host.HotReload.ServerHotReloadProcessor", VersionHelper.GetVersion(typeof(ClientHotReloadProcessor)));
		}

		if (_connectionTransportOverride is not null)
		{
			var connection = new Connection(this, new Uri("local://rc"), Stopwatch.StartNew(), _connectionTransportOverride);
			_connection = Task.FromResult<Connection?>(connection);

			connection.EnsureActive();

			return; // No need to start the connection, we already have it here
		}

		if (_serverAddresses is null or { Length: 0 })
		{
			if (error is null)
			{
				error = ConnectionError.NoEndpoint;
				this.Log().LogError(
					"Failed to get any valid dev-server endpoint from the IDE."
					+ "Make sure you have the latest version of the uno's extensions installed in your IDE and restart your IDE.");
			}

			_connection = Task.FromResult<Connection?>(null);
			_status.Report(ConnectionState.NoServer, error);
			return;
		}

		_connection = StartConnection();
	}

	public IEnumerable<object> Processors
		=> _processors.Values;

	internal IClientProcessor[] RegisteredProcessors
		=> _processors.Values.ToArray();

	internal Task WaitForConnection()
		=> WaitForConnection(CancellationToken.None);

	public Task WaitForConnection(CancellationToken ct)
		=> _connection;

	private void RegisterProcessor(IClientProcessor processor)
		=> _processors[processor.Scope] = processor;

	public void RegisterPreProcessor(IRemoteControlPreProcessor preprocessor)
		=> _preprocessors.Add(preprocessor);

	private async ValueTask<IFrameTransport?> GetActiveTransport()
	{
		var connectionTask = _connection;
		var connection = await connectionTask;
		if (connection is { IsConnected: false } && connection.Since.Elapsed >= ConnectionRetryInterval)
		{
			lock (_connectionGate)
			{
				if (connectionTask == _connection)
				{
					_status.Report(ConnectionState.Reconnecting);
				}

				// Checked again: a StatusChanged handler can send a message or dispose this client.
				if (connectionTask == _connection)
				{
					_connection = Reconnect(connection);
				}
			}

			connection = await _connection;
			connection?.EnsureActive();
		}

		_status.ReportActiveConnection(connection);

		// A closed transport throws on send, which would stop the keep-alive timer.
		return connection is { IsConnected: true } ? connection.Transport : null;
	}

	private async Task<Connection?> Reconnect(Connection previous)
	{
		// A failed attempt has no transport: only the first attempt after a loss is worth a warning.
		if (previous.Transport is not null && this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().LogWarning(
				$"The connection to the dev-server ({previous.EndPoint}) was lost. "
				+ "Hot Reload and the other dev-server features are not available."
				+ (_connectionTransportOverride is null ? " The client keeps trying to reconnect." : ""));
		}

		var connection = await Connect(previous.EndPoint, CancellationToken.None);
		if (connection.IsConnected && this.Log().IsEnabled(LogLevel.Information))
		{
			this.Log().LogInfo($"The connection to the dev-server ({connection.EndPoint}) was restored.");
		}

		return connection;
	}

	private async Task<Connection?> StartConnection()
	{
		try
		{
			if (_serverAddresses is null or { Length: 0 })
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning("No server addresses provided, skipping.");
				}

				_status.Report(ConnectionState.NoServer);
				return default;
			}

			var isHttps = false;
			if (OperatingSystem.IsBrowser())
			{
				isHttps = string.Equals(WebAssemblyImports.GetLocationProtocol(), "https:", StringComparison.OrdinalIgnoreCase);
			}

			_status.Report(ConnectionState.Connecting);

			const string lastEndpointKey = "__UNO__" + nameof(RemoteControlClient) + "__last_endpoint";
			string? preferred;
			try
			{
				preferred =
					ApplicationData.Current.LocalSettings.Values.TryGetValue(lastEndpointKey, out var lastValue) &&
					lastValue is string lastEp
						? _serverAddresses
							.FirstOrDefault(srv => IsPreferredEndpointMatch(lastEp, srv.endpoint))
							.endpoint
						: default;
			}
			catch
			{
				preferred = default;
			}

			var pending = _serverAddresses
				.Select(srv =>
				{
					if (TryParse(srv.endpoint, srv.port, isHttps, out var serverUri))
					{
						// Note: Priority candidates (loopback literals and Android AVD host alias) always get delay=0.
						//		 When a preferred endpoint is known (last successful), others wait 3 s to give it a head start.
						//		 When no preferred is known (first launch), non-priority addresses wait 500 ms so local
						//		 loopback candidates win the race before LAN addresses are attempted.
						var cts = new CancellationTokenSource();
						var delay = IsPriorityCandidate(srv.endpoint) || IsPreferredEndpointMatch(preferred, srv.endpoint)
							? 0
							: preferred is null ? 500 : 3000;
						var task = Connect(serverUri, delay, cts.Token);

						return (task, srv.endpoint, cts);
					}

					return default;
				})
				.Where(c => c.task is not null)
				.ToDictionary(c => c.task as Task);
			var timeout = Task.Delay(30000);

			// Wait for the first connection to succeed
			Connection? connection = default;
			while (connection is null && pending is { Count: > 0 })
			{
				var task = await Task.WhenAny([.. pending.Keys, timeout]);
				if (task == timeout)
				{
					if (this.Log().IsEnabled(LogLevel.Error))
					{
						this.Log().LogError("Failed to connect to the server (timeout).");
					}

					_status.Report(ConnectionState.ConnectionTimeout);
					AbortPending();

					return null;
				}

				var (_, endpoint, _) = pending[task];

				// Remove the completed task from the pending list, no matter its completion status
				pending.Remove(task);

				// If the connection is successful, break the loop
				if (task is Task<Connection?> { IsCompleted: true, Result: { Transport: not null } successfulConnection })
				{
					try
					{
						ApplicationData.Current.LocalSettings.Values[lastEndpointKey] = endpoint;
					}
					catch
					{
						// best effort here
					}

					connection = successfulConnection;
					break;
				}
			}

			// Abort all other pending connections
			AbortPending();

			_status.ReportActiveConnection(connection);

			if (connection is null)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError("Failed to connect to the server (all endpoints failed).");
				}

				return null;
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Connected to {connection!.EndPoint}");
				}

				// Ensure we're processing incoming messages for the connection
				connection.EnsureActive();

				return connection;
			}

			void AbortPending()
			{
				foreach (var connection in pending.Values)
				{
					connection.cts.Cancel(throwOnFirstException: false);
					if (connection is { task.Status: TaskStatus.RanToCompletion, task.Result.Transport: { } transport })
					{
						_ = transport.CloseAsync();
						transport.Dispose();
					}
				}
			}
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Failed to connect to the server ({ex})", ex);
				}
				else
				{
					this.Log().LogWarning($"The remote control client failed to initialize ({ex.Message}). This generally means that XAML Hot Reload will not be available for this session.");
				}
			}

			return null;
		}
	}

	private bool TryParse(string endpoint, int port, bool isHttps, [NotNullWhen(true)] out Uri? serverUri)
	{
		try
		{
			if (Uri.TryCreate(endpoint, UriKind.Absolute, out var fullUri))
			{
				var wsScheme = fullUri.Scheme switch
				{
					"http" => "ws",
					"https" => "wss",
					_ => throw new InvalidOperationException($"Unsupported remote host scheme ({fullUri})"),
				};

				serverUri = new Uri($"{wsScheme}://{fullUri.Authority}/rc");
			}
			else if (port == 443)
			{
				if (OperatingSystem.IsBrowser())
				{
					if (endpoint.EndsWith("gitpod.io", StringComparison.Ordinal))
					{
						var originParts = endpoint.Split('-');

						var currentHost = WebAssemblyImports.GetLocationHostname();
						var targetParts = currentHost.Split('-');

						endpoint = string.Concat(originParts[0].AsSpan(), "-", currentHost.AsSpan().Slice(targetParts[0].Length + 1));
					}
				}

				serverUri = new Uri($"wss://{endpoint}/rc");
			}
			else if (port is not 0)
			{
				var scheme = isHttps ? "wss" : "ws";
				serverUri = new Uri($"{scheme}://{endpoint}:{port}/rc");
			}
			else
			{
				serverUri = default;
				return false;
			}

			return true;
		}
		catch (Exception e)
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"Connecting to [{endpoint}:{port}] failed: {e.Message}");
			}

			serverUri = default;
			return false;
		}
	}

	private Task<Connection> Connect(Uri serverUri, CancellationToken ct)
		=> Connect(serverUri, 0, ct);

	private async Task<Connection> Connect(Uri serverUri, int delay, CancellationToken ct)
	{
		// Note: This method **MUST NOT** throw any exception as it being used for re-connection

		var watch = Stopwatch.StartNew();
		try
		{
			if (delay > 0)
			{
				// We don't use the CT to make sure to NOT throw an exception here
				await Task.Delay(delay, CancellationToken.None);
			}

			if (ct.IsCancellationRequested)
			{
				return new(this, serverUri, watch, null);
			}

			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"Connecting to [{serverUri}]");
			}

			var client = new ClientWebSocket();

			await client.ConnectAsync(serverUri, ct);

			var transport = new WebSocketFrameTransport(client);
			return new(this, serverUri, watch, transport);
		}
		catch (Exception e)
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				var innerMessage = e.InnerException is { } ie ? $" ({ie.Message})" : "";
				this.Log().Trace($"Connecting to [{serverUri}] failed: {e.Message}{innerMessage}");
			}

			return new(this, serverUri, watch, null);
		}
	}

	private async Task ProcessMessages(IFrameTransport transport, CancellationToken ct)
	{
		_ = InitializeServerProcessors();

		foreach (var processor in _processors)
		{
			try
			{
				await processor.Value.Initialize();
			}
			catch (Exception error)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError($"Failed to initialize processor '{processor}'.", error);
				}
			}
		}

		StartKeepAliveTimer();

		while (await transport.ReceiveAsync(ct) is { } frame)
		{
			try
			{
				// Central handling for some cross-cutting frames
				if (frame is { Scope: WellKnownScopes.HotReload, Name: HotReloadStatusMessage.Name })
				{
					if (frame.TryGetContent(out HotReloadStatusMessage? hrStatus))
					{
						// Report any server initialization error to the global client status sink.
						// If ServerError is empty/null, this will clear any previously reported fatal server error
						// and allow the UI to transition back to a normal state when the server recovers.
						_status.ReportHotReloadServerError(string.IsNullOrEmpty(hrStatus.ServerError) ? null : hrStatus.ServerError);
					}
				}
				if (frame.Scope == WellKnownScopes.DevServerChannel)
				{
					if (frame.Name == KeepAliveMessage.Name)
					{
						ProcessPong(frame);
					}
					else if (frame.Name == ProcessorsDiscoveryResponse.Name)
					{
						await ProcessServerProcessorsDiscovered(frame);
					}
				}
				else
				{
					if (_processors.TryGetValue(frame.Scope, out var processor))
					{
						if (this.Log().IsEnabled(LogLevel.Trace))
						{
							this.Log().Trace($"Received frame [{frame.Scope}/{frame.Name}]");
						}

						var skipProcessing = false;
						foreach (var preProcessor in _preprocessors)
						{
							try
							{
								if (await preProcessor.SkipProcessingFrame(frame))
								{
									skipProcessing = true;
									break;
								}
							}
							catch (Exception error)
							{
								if (this.Log().IsEnabled(LogLevel.Error))
								{
									this.Log().LogError($"Error while **PRE**processing frame [{frame.Scope}/{frame.Name}] be pre-processor {preProcessor}", error);
								}
							}
						}

						if (!skipProcessing)
						{
							try
							{
								await processor.ProcessFrame(frame);
							}
							catch (Exception e)
							{
								if (this.Log().IsEnabled(LogLevel.Error))
								{
									this.Log().LogError($"Error while processing frame [{frame.Scope}/{frame.Name}] by processor {processor}", e);
								}
							}
						}
					}
					else
					{
						if (this.Log().IsEnabled(LogLevel.Trace))
						{
							this.Log().Trace($"Unknown Frame scope {frame.Scope}");
						}
					}
				}

				try
				{
					FrameReceived?.Invoke(this, new ReceivedFrameEventArgs(frame));
				}
				catch (Exception error)
				{
					if (this.Log().IsEnabled(LogLevel.Error))
					{
						this.Log().LogError($"Error while notifying frame received {frame.Scope}/{frame.Name}", error);
					}
				}
			}
			catch (Exception error)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError($"Error while processing frame {frame.Scope}/{frame.Name}", error);
				}
			}
		}
	}

	private bool _appIdentitySent;

	public async Task SendAppIdentityAsync()
	{
		if (_appIdentitySent)
		{
			return;
		}

		try
		{
			var asm = AppType.Assembly;
			var mvid = ApplicationInfoHelper.GetMvid(asm);
			var platform = ApplicationInfoHelper.GetTargetPlatform(asm);
			var isDebug = Debugger.IsAttached;

			await SendMessage(new AppLaunchMessage { Mvid = mvid, Platform = platform, IsDebug = isDebug, Step = AppLaunchStep.Connected });

			_appIdentitySent = true;

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"AppIdentity sent to server (MVID={mvid}, Platform={platform}, Debug={isDebug}).");
			}
		}
		catch (Exception e)
		{
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"Failed to send AppIdentityMessage: {e.Message}");
			}
		}
	}

	private void ProcessPong(Frame frame)
	{
		if (frame.TryGetContent(out KeepAliveMessage? pong))
		{
			_status.ReportPong(pong);

			if (pong.AssemblyVersion != _ping.AssemblyVersion && this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Trace(
					$"Server pong frame (a.k.a. KeepAlive), but version differs from client (server: {pong.AssemblyVersion} | client: {_ping.AssemblyVersion})."
					+ $"This usually indicates that an old instance of the dev-server is being re-used or a partial deployment of the application."
					+ "Some feature like hot-reload are most likely to fail. To fix this, you might have to restart Visual Studio.");
			}
			else if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"Server pong frame (a.k.a. KeepAlive) with valid version ({pong.AssemblyVersion}).");
			}
		}
		else
		{
			_status.ReportPong(null);

			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Trace(
					"Server pong frame (a.k.a. KeepAlive), but failed to deserialize it's content. "
					+ $"This usually indicates a version mismatch between client and server (client: {_ping.AssemblyVersion})."
					+ "Some feature like hot-reload are most likely to fail. To fix this, you might have to restart Visual Studio.");
			}
		}
	}

	private async Task ProcessServerProcessorsDiscovered(Frame frame)
	{
		if (frame.TryGetContent(out ProcessorsDiscoveryResponse? response))
		{
			_status.ReportServerProcessors(response);

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Server loaded processors: \r\n{response.Processors.Select(p => $"\t- {p.Type} v {p.Version} (from {p.AssemblyPath})").JoinBy("\r\n")}.");
			}

			if (_autoRegisterAppIdentity)
			{
				await SendAppIdentityAsync();
			}
		}
	}

	private void StartKeepAliveTimer()
	{
		if (_keepAliveTimer is not null)
		{
			return;
		}

		Timer? timer = default;

		// Suppress ExecutionContext flow while creating the long-lived keep-alive timer. The
		// timer is held by the process-global TimerQueue for the connection's lifetime; if it
		// captured the current ambient context it would also capture (and pin) whatever is
		// ambient on this thread — including the DevServerDiagnostics sink — keeping the
		// StatusSink → owner graph and any collectible AssemblyLoadContext alive indefinitely.
		using (System.Threading.ExecutionContext.SuppressFlow())
		{
			timer = new Timer(async _ =>
			{
				try
				{
					if (this.Log().IsEnabled(LogLevel.Trace))
					{
						this.Log().Trace($"Sending Keepalive frame from client");
					}

					_ping = _ping.Next();
					_status.ReportPing(_ping);
					await SendMessage(_ping);
				}
				catch (Exception error)
				{
					if (this.Log().IsEnabled(LogLevel.Trace))
					{
						this.Log().Trace("Keepalive failed");
					}

					_status.ReportKeepAliveAborted(error);
					Interlocked.CompareExchange(ref _keepAliveTimer, null, timer);
					timer?.Dispose();
				}
			});
		}

		if (Interlocked.CompareExchange(ref _keepAliveTimer, timer, null) is null)
		{
			timer.Change(TimeSpan.Zero, _keepAliveInterval);
		}
	}

	private async Task InitializeServerProcessors()
	{
		var anyDiscoveryRequested = false;
		if (_additionalServerProcessorsDiscoveryPath is not null)
		{
			anyDiscoveryRequested = true;
			await SendMessage(new ProcessorsDiscovery(_additionalServerProcessorsDiscoveryPath));
		}

		if (AppType.Assembly.GetCustomAttributes(typeof(ServerProcessorsConfigurationAttribute), false) is ServerProcessorsConfigurationAttribute[] { Length: > 0 } configs)
		{
			var config = configs.First();

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"{nameof(ServerProcessorsConfigurationAttribute)} ProcessorsPath={config.ProcessorsPath}");
			}

			anyDiscoveryRequested = true;
			await SendMessage(new ProcessorsDiscovery(config.ProcessorsPath));
		}
		else
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Unable to find any [{nameof(ServerProcessorsConfigurationAttribute)}]");
			}
		}

		// If there is nothing to discover, send the AppIdentity message now.
		if (!anyDiscoveryRequested && _autoRegisterAppIdentity)
		{
			await SendAppIdentityAsync();
		}
	}

	public async Task SendMessage(IMessage message)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Sending message: {message} {message.Name}");
		}


		var transport = await GetActiveTransport();
		if (transport is null)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Message [{message.Scope}/{message.Name}] not sent: no connection to the dev-server.");
			}

			SendMessageFailed?.Invoke(this, new SendMessageFailedEventArgs(message));

			return;
		}

		await transport.SendAsync(
			HotReload.Messages.Frame.Create(
				1,
				message.Scope,
				message.Name,
				message
			),
			CancellationToken.None);
	}

	internal void NotifyOfEvent(string eventName, string eventDetails)
	{
		ClientEvent?.Invoke(this, new ClientEventEventArgs(eventName, eventDetails));
	}

	public async ValueTask DisposeAsync()
	{
		var connectionTask = _connection;
		_connection = Task.FromResult<Connection?>(null); // Prevent any re-connection

		if (await connectionTask is { } connection)
		{
			await connection.DisposeAsync();
		}

		foreach (var processor in _processors.Values)
		{
			try
			{
				if (processor is IDisposable disposable)
				{
					disposable.Dispose();
				}
				else if (processor is IAsyncDisposable asyncDisposable)
				{
					await asyncDisposable.DisposeAsync();
				}
			}
			catch (Exception error)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError($"Failed to dispose processor '{processor}'.", error);
				}
			}
		}

		_processors.Clear();

		// Stop the keep alive timer and status monitoring
		Interlocked.Exchange(ref _keepAliveTimer, null)?.Dispose();
		_status.Dispose();

		// Clear the AsyncLocal diagnostic sink for the current execution context.
		// StatusSink is captured in thread ExecutionContext via DevServerDiagnostics.Current
		// (set in Connection.EnsureActive). Without clearing, the StatusSink → owner → HotDesign
		// chain persists in any ExecutionContext that flowed from the connection thread.
		DevServerDiagnostics.ResetCurrent();

		// ResetCurrent only covers the CURRENT flow; sinks captured in other ExecutionContext
		// snapshots (timers, CTS registrations, pooled connections) are reachable solely through
		// the holder registry — detach any collectible ones so they cannot pin the unloading ALC.
		DevServerDiagnostics.ClearCollectibleSinks();

		// Remove from the active clients list
		lock (_clientsLock)
		{
			_clients.RemoveAll(wr => !wr.TryGetTarget(out var c) || ReferenceEquals(c, this));
		}

		// Remove the instance if it's the current one (should not happen in regular usage)
		if (ReferenceEquals(Instance, this))
		{
			Instance = null;
		}

		// Drop the shared RemoteControlJsonOptions' source-generated context. CreateClient registers this
		// client's per-ALC RemoteControlJsonContext.Default on the shared (default-ALC) RemoteControlJsonOptions;
		// leaving it set pins the secondary app's collectible ALC after unload. Recreated lazily on next use.
		Messaging.RemoteControlJsonOptions.Reset();

		// Drain any queued OnRemoteControlClientAvailable callbacks whose target lives in a collectible ALC.
		// A secondary app that only ever calls CreateAdditional (SetAsDefaultInstance=false) never drains the
		// shared waiting list, so its captured per-ALC closures would pin the collectible ALC after unload.
		RemoveCollectibleAlcWaitingCallbacks();
	}

	// The three helpers below are internal (rather than private) to allow unit testing via InternalsVisibleTo.

	/// <summary>Returns true if <paramref name="endpoint"/> is an IPv4 or IPv6 local loopback literal.</summary>
	internal static bool IsLoopbackAddress(string endpoint)
		=> endpoint.Equals("127.0.0.1", StringComparison.Ordinal)
			|| endpoint.Equals("[::1]", StringComparison.Ordinal);

	/// <summary>
	/// Returns true if <paramref name="endpoint"/> is a high-priority dev-server candidate that should be attempted
	/// before LAN addresses: loopback literals (<c>127.0.0.1</c>, <c>[::1]</c>) and the Android AVD host alias
	/// (<c>10.0.2.2</c>).
	/// </summary>
	internal static bool IsPriorityCandidate(string endpoint)
		=> IsLoopbackAddress(endpoint)
			|| endpoint.Equals("10.0.2.2", StringComparison.Ordinal); // Android AVD host-machine alias

	/// <summary>
	/// Returns true if <paramref name="candidate"/> should receive a zero-delay head-start because it matches
	/// <paramref name="preferred"/>. Loopback literals are treated as equivalent to each other.
	/// </summary>
	internal static bool IsPreferredEndpointMatch(string? preferred, string candidate)
		=> preferred is not null
			&& (preferred.Equals(candidate, StringComparison.OrdinalIgnoreCase)
				|| (IsLoopbackAddress(preferred) && IsLoopbackAddress(candidate)));

	/// <summary>
	/// Returns the ordered list of high-priority dev-server address candidates to prepend to the server address list
	/// for the current platform and runtime environment. IP literals are used (rather than "localhost") to avoid DNS
	/// resolution on the startup-critical path and to ensure both address families are tried independently via the
	/// existing parallel-race connection strategy.
	/// </summary>
	private static IReadOnlyList<string> GetDevServerHostCandidates()
		=> GetDevServerHostCandidates(
			isBrowser: OperatingSystem.IsBrowser(),
			isAppleMobile: OperatingSystem.IsIOS() || OperatingSystem.IsTvOS(),
			isAndroid: OperatingSystem.IsAndroid(),
			isAppleSimulator: IsAppleSimulator(),
			isAndroidEmulator: IsAndroidEmulator());

	/// <summary>
	/// Selects the high-priority host candidates from platform facts (a pure function, for testability).
	/// </summary>
	internal static IReadOnlyList<string> GetDevServerHostCandidates(bool isBrowser, bool isAppleMobile, bool isAndroid, bool isAppleSimulator, bool isAndroidEmulator)
	{
		if (isBrowser)
		{
			return ["127.0.0.1", "[::1]"];
		}

		if (isAppleMobile)
		{
			// Physical iOS/tvOS devices are not reachable via loopback from the dev-server host.
			return isAppleSimulator ? ["127.0.0.1", "[::1]"] : Array.Empty<string>();
		}

		if (isAndroid)
		{
			return isAndroidEmulator ? ["10.0.2.2", "127.0.0.1"] : Array.Empty<string>();
		}

		// Skia desktop (Windows, Linux, macOS).
		return ["127.0.0.1", "[::1]"];
	}

	/// <summary>
	/// Best-effort iOS/tvOS simulator detection via the environment variables Xcode's Simulator sets on its
	/// child process. No platform SDK types are referenced: this assembly compiles against plain net10.0/net11.0.
	/// </summary>
	private static bool IsAppleSimulator()
		=> Environment.GetEnvironmentVariable("SIMULATOR_DEVICE_NAME") is not null
			|| Environment.GetEnvironmentVariable("SIMULATOR_UDID") is not null;

	/// <summary>
	/// Best-effort Android emulator detection without any Android SDK types (same constraint as
	/// <see cref="IsAppleSimulator()"/>). Checks the AVD/Genymotion pipe devices, then falls back to QEMU build props.
	/// </summary>
	private static bool IsAndroidEmulator()
	{
		try
		{
			if (File.Exists("/dev/goldfish_pipe") || File.Exists("/dev/qemu_pipe"))
			{
				return true;
			}

			const string buildPropPath = "/system/build.prop";
			if (File.Exists(buildPropPath))
			{
				foreach (var line in File.ReadLines(buildPropPath))
				{
					if (line.StartsWith("ro.kernel.qemu=1", StringComparison.Ordinal)
						|| line.StartsWith("ro.hardware=goldfish", StringComparison.Ordinal)
						|| line.StartsWith("ro.hardware=ranchu", StringComparison.Ordinal))
					{
						return true;
					}
				}
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Unreadable is treated as "not an emulator" — this is a best-effort heuristic, not a hard requirement.
		}

		return false;
	}

	/// <summary>
	/// Returns a new address list with <paramref name="hostCandidates"/> for <paramref name="port"/> prepended,
	/// skipping any candidate already present in <paramref name="addresses"/> at that port.
	/// Returns the original <paramref name="addresses"/> instance unchanged when nothing is prepended.
	/// </summary>
	internal static (string endpoint, int port)[] BuildAddressListWithLoopback(
		(string endpoint, int port)[] addresses,
		IReadOnlyList<string> hostCandidates,
		int port)
	{
		if (hostCandidates.Count == 0)
		{
			return addresses;
		}

		var toAdd = hostCandidates
			.Where(c => !addresses.Any(a => a.endpoint.Equals(c, StringComparison.OrdinalIgnoreCase) && a.port == port))
			.ToList();

		if (toAdd.Count == 0)
		{
			return addresses;
		}

		return [.. toAdd.Select(c => (c, port)), .. addresses];
	}
}
