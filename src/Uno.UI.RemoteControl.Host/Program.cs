using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Uno.Extensions;
using Uno.UI.RemoteControl.Helpers;
using Uno.UI.RemoteControl.Host.Extensibility;
using Uno.UI.RemoteControl.Host.Configuration;
using Uno.UI.RemoteControl.Host.Helpers;
using Uno.UI.RemoteControl.ServerCore.Configuration;
using Uno.UI.RemoteControl.Host.IdeChannel;
using Uno.UI.RemoteControl.Host.Mcp;
using Uno.UI.RemoteControl.Server.AppLaunch;
using Uno.UI.RemoteControl.Server.Helpers;
using Uno.UI.RemoteControl.Server.Telemetry;
using Uno.UI.RemoteControl.Services;

namespace Uno.UI.RemoteControl.Host
{
	partial class Program
	{
		static async Task Main(string[] args)
		{
			// See PlatformToken: only a relaunched server child gets the token back; the licensing add-in reads the slot.
			if (!PlatformToken.TryCapture())
			{
				await Console.Error.WriteLineAsync(PlatformToken.NotATokenMessage);
				Environment.ExitCode = 1;
				return;
			}

			AppContext.SetData(PlatformToken.AppContextSlotName, PlatformToken.Value);

			var startTime = Stopwatch.GetTimestamp();

			ITelemetry? telemetry = null;

			using var ct = ConsoleHelper.CreateCancellationToken();
			AmbientRegistry? ambientRegistry = null;

			try
			{
				// Must run before anything else so the Resolving handler and
				// the eager-loaded shared-framework OOB instances are in place before
				// ASP.NET Core / Kestrel / add-in load triggers the first
				// cross-major-version AssemblyRef lookup.
				HostAssemblyResolution.Install();

				var switchMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
				{
					["-c"] = "command",
				};

				var globalConfiguration = new ConfigurationBuilder()
					.AddEnvironmentVariables("UNO_DEVSERVER_")
					.AddCommandLine(args, switchMappings)
					.Build();

				var httpPort = globalConfiguration.ParseOptionalInt("httpPort");
				var parentPID = globalConfiguration.ParseOptionalInt("ppid");
				var command = globalConfiguration.GetOptionalString("command");
				var workingDir = globalConfiguration.GetOptionalString("workingDir");
				var timeoutMs = globalConfiguration.ParseIntOrDefault("timeoutMs", 30000);

				var solution = globalConfiguration.GetOptionalString("solution");
				if (!string.IsNullOrWhiteSpace(solution) && !File.Exists(solution))
				{
					throw new ArgumentException($"The provided solution path '{solution}' does not exist");
				}

				// Read --addins: pre-resolved add-in DLL paths (semicolon-separated).
				// When present, MSBuild-based discovery is skipped entirely.
				var addins = globalConfiguration.GetAddinsValue("addins");

				var ideChannel = globalConfiguration.GetOptionalString("ideChannel");

				// Controller mode
				if (!string.IsNullOrWhiteSpace(command))
				{
					var verb = command.ToLowerInvariant();
					switch (verb)
					{
						case "start":
							await StartCommandAsync(httpPort, parentPID, solution, workingDir, timeoutMs, addins, ideChannel);
							return;
						case "stop":
							await StopCommandAsync();
							return;
						case "list":
							await ListCommandAsync();
							return;
						case "cleanup":
							await CleanupCommandAsync();
							return;
						default:
							await Console.Error.WriteLineAsync(
								$"Unknown command '{command}'. Supported: start, stop, list, cleanup");
							Environment.ExitCode = 1;
							return;
					}
				}

				if (httpPort == 0)
				{
					throw new ArgumentException("The httpPort parameter is required.");
				}

				const LogLevel logLevel = LogLevel.Debug;

				// During init, we dump the logs to the console, until the logger is set up
				Uno.Extensions.LogExtensionPoint.AmbientLoggerFactory =
					LoggerFactory.Create(builder => builder.SetMinimumLevel(logLevel).AddConsole());

				// STEP 1: Create the global service provider BEFORE WebApplication
				// This contains services that live for the entire duration of the server process
				var globalServices = new ServiceCollection();
				globalServices.AddSingleton<IConfiguration>(globalConfiguration);
				globalServices.AddSingleton<IRemoteControlConfiguration>(_ => new ConfigurationRemoteControlConfiguration(globalConfiguration));

				// Add logging services to the global container
				// This is necessary for services like IdeChannelServer that require ILogger<T>
				globalServices.AddLogging(logging => logging
					.AddConsole()
					.SetMinimumLevel(LogLevel.Debug));

				globalServices.AddGlobalTelemetry(); // Global telemetry services (Singleton)
				globalServices.AddOptions<IdeChannelServerOptions>()
					.Configure<IConfiguration>((opts, configuration) =>
					{
						opts.ChannelId = configuration.GetOptionalString("ideChannel");
					});
				globalServices.AddSingleton<IdeChannelServer>();
				globalServices.AddSingleton<IIdeChannel>(sp => sp.GetRequiredService<IdeChannelServer>());
				globalServices.AddSingleton<IIdeChannelManager>(sp => sp.GetRequiredService<IdeChannelServer>());
				globalServices.AddSingleton<AppLaunchIdeMessageHandler>();
				globalServices.AddSingleton(sp =>
					new AmbientRegistry(sp.GetRequiredService<ILoggerFactory>().CreateLogger<AmbientRegistry>()));

#pragma warning disable ASP0000 // Do not call ConfigureServices after calling UseKestrel.
				var globalServiceProvider = globalServices.BuildServiceProvider();
#pragma warning restore ASP0000

				telemetry = globalServiceProvider.GetRequiredService<ITelemetry>();

				// Force resolution of the IDEChannel to enable connection (Note: We should use a BackgroundService instead)
				// Note: The IDE channel is expected to inform IDE that we are up as soon as possible.
				//		 This is required for UDEI to **not** log invalid timeout message.
				globalServiceProvider.GetService<IIdeChannel>();

				// Subscribes to the IDE channel, so it must exist before the IDE can announce a launch.
				_ = globalServiceProvider.GetRequiredService<AppLaunchIdeMessageHandler>();

#pragma warning disable ASPDEPR004
				// STEP 2: Create the WebApplication builder with reference to the global service provider
				var builder = WebApplication.CreateBuilder(new WebApplicationOptions
				{
					Args = args,
					ContentRootPath = Directory.GetCurrentDirectory(),
				});

				// Configure Kestrel and URLs
				builder.WebHost
					.UseKestrel()
					.UseUrls($"http://*:{httpPort}/")
					.UseContentRoot(Directory.GetCurrentDirectory())
					.ConfigureLogging(logging =>
					{
						logging.ClearProviders();
						logging.AddConsole();
						logging.SetMinimumLevel(LogLevel.Debug);
						logging.AddFilter("Microsoft.", LogLevel.Information);
						logging.AddFilter("Microsoft.AspNetCore.Routing", LogLevel.Warning);
					})
					.ConfigureAppConfiguration((hostingContext, config) =>
					{
						config.AddConfiguration(globalConfiguration);
					})
					.ConfigureServices(services =>
					{
						services.AddRouting();
						services.Configure<RemoteControlOptions>(builder.Configuration);
						// Concurrent hot-reload workspace cap (see #24205): bind at startup.
						services.Configure<Uno.UI.RemoteControl.Server.HotReloadWorkspaceOptions>(builder.Configuration.GetSection("HotReload"));
					});

				builder.Services.AddSingleton<IIdeChannel>(_ =>
					globalServiceProvider.GetRequiredService<IIdeChannel>());
				builder.Services.AddSingleton<IIdeChannelManager>(_ =>
					globalServiceProvider.GetRequiredService<IIdeChannelManager>());
				builder.Services.AddSingleton<UnoDevEnvironmentService>();
				builder.Services.AddSingleton(_ =>
					globalServiceProvider.GetRequiredService<AmbientRegistry>());

				builder.Services.AddSingleton<IApplicationLaunchMonitor>(_ =>
					globalServiceProvider.GetRequiredService<IApplicationLaunchMonitor>());

				builder.Services.AddSingleton<IRemoteControlConfiguration>(_ =>
					globalServiceProvider.GetRequiredService<IRemoteControlConfiguration>());

				// Add the global service provider to the DI container
				builder.Services.AddKeyedSingleton<IServiceProvider>("global", globalServiceProvider);

				// Add connection-specific telemetry services (Scoped)
				builder.Services.AddConnectionTelemetry(solution);
				builder.Services.AddRemoteControlServerCore();

				// Apply Startup.ConfigureServices for compatibility with existing Startup class
				new Startup(builder.Configuration).ConfigureServices(builder.Services);

				if (addins is not null)
				{
					// Pre-resolved add-in paths from CLI (convention-based discovery).
					// Skip MSBuild-based discovery entirely.
					builder.ConfigureAddInsFromPaths(addins, telemetry);
				}
				else if (solution is not null)
				{
					// For backward compatibility, we allow to not have a solution file specified.
					builder.ConfigureAddIns(solution, telemetry);
				}
				else
				{
					typeof(Program).Log().Log(LogLevel.Warning,
						"No solution file specified, add-ins will not be loaded which means that you won't be able to use any of the uno-studio features. Usually this indicates that your version of uno's IDE extension is too old.");
					builder.Services.AddSingleton(AddInsStatus.Empty);
				}
#pragma warning restore ASPDEPR004

				// Register Host-level MCP health tool and resource.
				// AddMcpServer() uses TryAdd* internally, safe even if add-ins already called it.
				HostHealthTool.Configure(builder.Services);

#pragma warning disable ASPDEPR008
				// Ditto: https://github.com/aspnet/Announcements/issues/526
				var host = builder.Build();
#pragma warning restore ASPDEPR008

				// Apply Startup.Configure using Minimal APIs app instance
				new Startup(host.Configuration).Configure(host);

				// Once the app has started, we use the logger from the host
				LogExtensionPoint.AmbientLoggerFactory = host.Services.GetRequiredService<ILoggerFactory>();

				_ = host.Services.GetRequiredService<UnoDevEnvironmentService>()
					.StartAsync(ct.Token); // Background services are not supported by WebHostBuilder

				// Display DevServer version banner
				var ideChannelManager = host.Services.GetRequiredService<IIdeChannelManager>();
				DisplayVersionBanner(httpPort, ideChannelManager.ChannelId, ideChannelManager.IsConnected);

				// STEP 3: Use global telemetry for server-wide events
				// Track devserver startup using global telemetry service
				var startupProperties = new Dictionary<string, string>
				{
					["StartupHasSolution"] = (solution != null).ToString(),
				};

				telemetry?.TrackEvent("startup", startupProperties, null);

				_ = ParentProcessObserver.ObserveAsync(parentPID, ct.Cancel, telemetry, ct.Token);
				IdeChannelObserver.Observe(parentPID, ideChannel, ideChannelManager, ct.Cancel, telemetry, ct.Token);

				ambientRegistry = host.Services.GetRequiredService<AmbientRegistry>();
				ambientRegistry.Register(solution, parentPID, httpPort, ideChannelManager.ChannelId);

				await host.StartAsync(ct.Token);
				try
				{
					await host.WaitForShutdownAsync(ct.Token);
				}
				finally
				{
					if (telemetry is not null)
					{
						// Track devserver shutdown with timing measurements
						var uptime = TimeSpan.FromTicks(Stopwatch.GetElapsedTime(startTime).Ticks);
						var shutdownProperties = new Dictionary<string, string>
						{
							["ShutdownType"] = ct.IsCancellationRequested ? "Graceful" : "Crash",
						};
						var shutdownMeasurements = new Dictionary<string, double>
						{
							["UptimeSeconds"] = uptime.TotalSeconds,
						};

						telemetry.TrackEvent("shutdown", shutdownProperties, shutdownMeasurements);
						await telemetry.FlushAsync(CancellationToken.None);
					}
				}
			}
			catch (Exception ex)
			{
				if (telemetry is not null)
				{
					// Track devserver startup failure
					var uptime = TimeSpan.FromTicks(Stopwatch.GetElapsedTime(startTime).Ticks);
					var errorProperties = new Dictionary<string, string>
					{
						["StartupErrorMessage"] = ex.Message,
						["StartupErrorType"] = ex.GetType().Name,
						["StartupStackTrace"] = ex.StackTrace ?? "",
					};
					var errorMeasurements = new Dictionary<string, double> { ["UptimeSeconds"] = uptime.TotalSeconds, };

					telemetry.TrackEvent("startup-failure", errorProperties, errorMeasurements);
					await telemetry.FlushAsync(CancellationToken.None);
					throw;
				}
			}
			finally
			{
				ambientRegistry?.Unregister();
			}
		}

		/// <summary>
		/// Displays a banner with the DevServer version information when it starts up.
		/// </summary>
		private static void DisplayVersionBanner(int httpPort, string? ideChannelId, bool ideChannelConnected)
		{
			try
			{
				var assembly = typeof(Program).Assembly;
				var version = VersionHelper.GetVersion(assembly);
				var assemblyName = assembly.GetName().Name ?? "Uno.UI.RemoteControl.Host";
				var location = assembly.Location;

				var targetFrameworkAttr = assembly.GetCustomAttribute<TargetFrameworkAttribute>();
				var runtimeText = targetFrameworkAttr is not null
					? $"dotnet v{Environment.Version} (Assembly target: {targetFrameworkAttr.FrameworkDisplayName})"
					: $"dotnet v{Environment.Version}";
#if DEBUG
				var lastWriteTime = File.GetLastWriteTime(location);
#endif

				var entries = new List<Host.Helpers.BannerHelper.BannerEntry>()
				{
#if DEBUG
					("Build", "DEBUG"),
					("Build Date/Time", $"{lastWriteTime:yyyy-MM-dd/HH:mm:ss} ({DateTime.Now - lastWriteTime:g} ago)"),
#endif
					("Version", version),
					("Runtime", runtimeText),
					("Assembly", assemblyName),
					("Location", Path.GetDirectoryName(location) ?? location, Helpers.BannerHelper.ClipMode.Start),
					("HTTP Port", httpPort.ToString(DateTimeFormatInfo.InvariantInfo)),
					("IDE Channel", FormatIdeChannelStatus(ideChannelId, ideChannelConnected)),
				};

				Helpers.BannerHelper.Write("Uno Platform DevServer", entries);
			}
			catch (Exception ex)
			{
				// Log the error for debugging purposes
				Console.WriteLine($"Warning: Could not extract version information: {ex.Message}");
			}
		}

		internal static string FormatIdeChannelStatus(string? ideChannelId, bool ideChannelConnected)
		{
			if (string.IsNullOrWhiteSpace(ideChannelId))
			{
				return "Not configured";
			}

			var pipePath = $@"\\.\pipe\{ideChannelId}";
			return ideChannelConnected
				? $"Connected: {pipePath}"
				: $"Configured: {pipePath}";
		}
	}
}
