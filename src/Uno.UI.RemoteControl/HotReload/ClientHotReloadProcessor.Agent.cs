
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI.Helpers;
using Uno.UI.RemoteControl.HotReload.Messages;
using Uno.UI.RemoteControl.HotReload.MetadataUpdater;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;

namespace Uno.UI.RemoteControl.HotReload
{
	partial class ClientHotReloadProcessor
	{
		private bool _linkerEnabled;
		private HotReloadAgent? _agent;
		private bool _supportsMetadataUpdates; // Indicates that we **expect** to get metadata updates for HR for the current environment (dev-server or VS)
		private bool _serverMetadataUpdatesEnabled; // Indicates that the dev-server has been configured to generate metadata updates on file changes
		private bool _runningInsideVSCodeExtension; // running with Uno VS Code extension allows Hot Reload to work while debugging
		private TaskCompletionSource<bool> _hotReloadWorkloadSpaceLoaded = new();

		private void ProcessWorkspaceLoadResult(HotReloadWorkspaceLoadResult hotReloadWorkspaceLoadResult)
		{
			// If we get a workspace loaded message, we can assume that we are running with the dev-server
			// This mean that HR won't work with the debugger attached.
			if (Debugger.IsAttached && !_runningInsideVSCodeExtension)
			{
				_status.ReportLocallyDisabledState("Cannot initialize with debugger attached");
			}

			CompleteWorkspaceLoad(hotReloadWorkspaceLoadResult.WorkspaceInitialized);
		}

		/// <summary>
		/// Starts a new workspace load result for a new connection, once the previous connection got its own.
		/// A result that is still pending is kept, so its waiters get the first result that arrives.
		/// </summary>
		private void BeginWorkspaceLoad()
		{
			var current = Volatile.Read(ref _hotReloadWorkloadSpaceLoaded);
			if (current.Task.IsCompleted
				&& Interlocked.CompareExchange(ref _hotReloadWorkloadSpaceLoaded, new(), current) == current
				&& this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug("New connection: waiting for a new workspace load result.");
			}
		}

		/// <summary>
		/// Records the workspace load result of the current connection. The first result wins.
		/// </summary>
		private void CompleteWorkspaceLoad(bool workspaceInitialized)
		{
			var current = Volatile.Read(ref _hotReloadWorkloadSpaceLoaded);
			if (current.TrySetResult(workspaceInitialized))
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Workspace load result: {workspaceInitialized}.");
				}
			}
			else if (current.Task.Result != workspaceInitialized)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn($"Ignored a workspace load result ({workspaceInitialized}) that contradicts the one already received on this connection ({current.Task.Result}).");
				}
			}
			else if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Ignored a repeated workspace load result ({workspaceInitialized}).");
			}
		}

		/// <summary>
		/// Waits for the server's hot reload workspace to be loaded.
		/// </summary>
		/// <param name="ct">Cancels the wait.</param>
		/// <returns>
		/// A task for the result of the current connection: <c>true</c> when the workspace loaded.
		/// After a reconnect, call this method again: a task returned earlier keeps its own result.
		/// </returns>
		public Task<bool> WaitForWorkspaceLoaded(CancellationToken ct)
		{
			var workspaceLoaded = Volatile.Read(ref _hotReloadWorkloadSpaceLoaded).Task;

			return ct.CanBeCanceled ? workspaceLoaded.WaitAsync(ct) : workspaceLoaded;
		}

		[MemberNotNull(nameof(_agent))]
		partial void InitializeMetadataUpdater()
		{
			_instance = this;

			// If this processor copy is owned by a collectible previewed-app context, arm a best-effort
			// teardown for when that context unloads so its process-wide AssemblyLoad subscriptions are
			// released (no-op for the default/host context).
			ArmCollectibleAlcTeardown();

			// Subscribe the drain dispatcher so that pause-handle releases that
			// drain pending types end up actually applying them through the
			// standard visual-tree update path.
			EnsureUIPauseDrainSubscribed();

			CheckMetadataUpdatesSupport();

			_linkerEnabled = string.Equals(Environment.GetEnvironmentVariable("UNO_BOOTSTRAP_LINKER_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);

			if (_linkerEnabled)
			{
				var message = "The application was compiled with the IL linker enabled, hot reload is disabled. " +
							"See WasmShellILLinkerEnabled for more details.";

				Console.WriteLine($"[ERROR] {message}");
			}

			_agent = new HotReloadAgent(s =>
			{
				if (this.Log().IsEnabled(LogLevel.Trace))
				{
					this.Log().Trace(s);
				}
			});
		}

		private void CheckMetadataUpdatesSupport()
		{
			var buildingInsideVisualStudio = GetMSBuildProperty("BuildingInsideVisualStudio").Equals("true", StringComparison.OrdinalIgnoreCase);
			// This is only set when Uno's mono debugger is used inside VS Code
			_runningInsideVSCodeExtension = Environment.GetEnvironmentVariable("__UNO_SUPPORT_DEBUG_HOT_RELOAD__") == "true";

			var isForcedMetadata = _forcedHotReloadMode is HotReloadMode.MetadataUpdates;

			// Determined at runtime, like the mobile checks below: the target framework is what distinguishes
			// these heads, and asking it here needs no MSBuild property capture.
			var isBrowser = OperatingSystem.IsBrowser();
			var isDesktop = !isBrowser && !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS() && !OperatingSystem.IsTvOS();

			var devServerEnabled = isForcedMetadata

				// CoreCLR Debugger under VS Win already handles metadata updates
				// CoreCLR Debugger under VS Code prevents metadata based hot reload
				|| (!Debugger.IsAttached && !buildingInsideVisualStudio && isDesktop)

				// Uno's Mono Debugger under VS Code handles metadata based hot reload
				|| _runningInsideVSCodeExtension

				// Mono Debugger under VS Win already handles metadata updates
				// Mono Debugger under Rider prevents metadata based hot reload
				|| (!Debugger.IsAttached && !buildingInsideVisualStudio && isBrowser)
				|| (!Debugger.IsAttached && !buildingInsideVisualStudio && OperatingSystem.IsAndroid())
				|| (!Debugger.IsAttached && !buildingInsideVisualStudio && OperatingSystem.IsIOS());

			var vsEnabled = isForcedMetadata
				|| (buildingInsideVisualStudio && isDesktop)
				|| (buildingInsideVisualStudio && isBrowser)
				|| (buildingInsideVisualStudio && Debugger.IsAttached && OperatingSystem.IsAndroid())
				|| (buildingInsideVisualStudio && Debugger.IsAttached && OperatingSystem.IsIOS());

			_supportsMetadataUpdates = devServerEnabled || vsEnabled;
			_serverMetadataUpdatesEnabled = devServerEnabled;

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug(
					$"Metadata updates supported: {_supportsMetadataUpdates} (dev server: {devServerEnabled}, VS: {vsEnabled}). " +
					$"Forced: {isForcedMetadata}, DebuggerAttached: {Debugger.IsAttached}, BuildingInsideVS: {buildingInsideVisualStudio}, " +
					$"RunningInsideVSCodeExtension: {_runningInsideVSCodeExtension}, Desktop: {isDesktop}, Browser: {isBrowser}, " +
					$"Android: {OperatingSystem.IsAndroid()}, iOS: {OperatingSystem.IsIOS()}, tvOS: {OperatingSystem.IsTvOS()}");
			}
		}

		private string[] GetMetadataUpdateCapabilities()
		{
			if (Type.GetType(HotReloadAgent.MetadataUpdaterType) is { } type)
			{
				if (type.GetMethod("GetCapabilities", BindingFlags.Static | BindingFlags.NonPublic) is { } getCapabilities)
				{
					if (getCapabilities.Invoke(null, Array.Empty<string>()) is string caps)
					{
						if (this.Log().IsEnabled(LogLevel.Trace))
						{
							this.Log().Trace($"Metadata Updates runtime capabilities: {caps}");
						}

						return caps.Split(' ');
					}
					else
					{
						if (this.Log().IsEnabled(LogLevel.Warning))
						{
							this.Log().Trace($"Runtime does not support Hot Reload (Invalid returned type for {HotReloadAgent.MetadataUpdaterType}.GetCapabilities())");
						}
					}
				}
				else
				{
					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().Trace($"Runtime does not support Hot Reload (Unable to find method {HotReloadAgent.MetadataUpdaterType}.GetCapabilities())");
					}
				}
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Trace($"Runtime does not support Hot Reload (Unable to find type {HotReloadAgent.MetadataUpdaterType})");
				}
			}
			return Array.Empty<string>();
		}

		private void ProcessAssemblyReload(AssemblyDeltaReload assemblyDeltaReload)
		{
			try
			{
				if (this.Log().IsEnabled(LogLevel.Information))
				{
					this.Log().Info($"[HotReload] ProcessAssemblyReload ENTER — files=[{string.Join(",", assemblyDeltaReload.FilePaths)}], ModuleId={assemblyDeltaReload.ModuleId}, IsValid={assemblyDeltaReload.IsValid()}, Debugger.IsAttached={Debugger.IsAttached}, VisualTree paused={Uno.HotReload.Client.UIUpdate.IsPaused(Uno.HotReload.Client.HotReloadUIPhases.VisualTree)}");
				}

				if (Debugger.IsAttached)
				{
					// the work is done elsewhere but we don't want to report an error
					if (!_runningInsideVSCodeExtension)
					{
						if (this.Log().IsEnabled(LogLevel.Error))
						{
							this.Log().Error("Hot Reload is not supported when the debugger is attached.");
						}
						_status.StartLocal([]).ReportDeferred("Hot Reload is not supported when the debugger is attached");
						return;
					}
				}

				var valid = assemblyDeltaReload.IsValid();
				if (!valid && _runningInsideVSCodeExtension)
				{
					// if we're running inside the VS Code extension, we can still apply the updated types even if the IL/Metadata/PDB deltas are not present (e.g. when launched with a debugger attached)
					valid = assemblyDeltaReload.UpdatedTypes is not null && assemblyDeltaReload.ModuleId is not null;
				}

				if (valid)
				{
					if (this.Log().IsEnabled(LogLevel.Trace))
					{
						this.Log().Trace($"Applying IL Delta after {string.Join(",", assemblyDeltaReload.FilePaths)}, Guid:{assemblyDeltaReload.ModuleId}");
					}

					var changedTypesStreams = new MemoryStream(Convert.FromBase64String(assemblyDeltaReload.UpdatedTypes!));
					var changedTypesReader = new BinaryReader(changedTypesStreams);

					// when executing in VSCode extension / mono runtime the MetadataDelta, ILDelta and PdbBytes are processed thru the debugger
					// however we still need to apply the updated types (e.g. for XAML HR to work properly)
					var delta = new UpdateDelta
					{
						MetadataDelta = _runningInsideVSCodeExtension ? Array.Empty<byte>() : Convert.FromBase64String(assemblyDeltaReload.MetadataDelta!),
						ILDelta = _runningInsideVSCodeExtension ? Array.Empty<byte>() : Convert.FromBase64String(assemblyDeltaReload.ILDelta!),
						PdbBytes = _runningInsideVSCodeExtension ? Array.Empty<byte>() : Convert.FromBase64String(assemblyDeltaReload.PdbDelta!),
						ModuleId = Guid.Parse(assemblyDeltaReload.ModuleId!),
						UpdatedTypes = ReadIntArray(changedTypesReader)
					};

					_status.ConfigureSourceForNextOperation(HotReloadSource.DevServer);
					if (!_runningInsideVSCodeExtension)
					{
						_agent?.ApplyDeltas([delta]);
					}
					_agent?.ApplyUpdatedTypes([delta]);

					if (this.Log().IsEnabled(LogLevel.Information))
					{
						this.Log().Info($"[HotReload] ProcessAssemblyReload — ApplyDeltas done for [{string.Join(",", assemblyDeltaReload.FilePaths)}], ModuleId={assemblyDeltaReload.ModuleId}, agent={(_agent is not null ? "set" : "NULL")}");
					}
				}
				else
				{
					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().Warn($"[HotReload] ProcessAssemblyReload — delta INVALID for [{string.Join(",", assemblyDeltaReload.FilePaths)}], ModuleId={assemblyDeltaReload.ModuleId}");
					}
				}
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error($"[HotReload] ProcessAssemblyReload EXCEPTION for [{string.Join(",", assemblyDeltaReload.FilePaths)}] ({assemblyDeltaReload.ModuleId})", e);
				}
			}
			finally
			{
				_status.ConfigureSourceForNextOperation(default); // runtime
			}
		}

		static int[] ReadIntArray(BinaryReader binaryReader)
		{
			var numValues = binaryReader.ReadInt32();
			if (numValues == 0)
			{
				return Array.Empty<int>();
			}

			var values = new int[numValues];

			for (var i = 0; i < numValues; i++)
			{
				values[i] = binaryReader.ReadInt32();
			}

			return values;
		}

	}
}
