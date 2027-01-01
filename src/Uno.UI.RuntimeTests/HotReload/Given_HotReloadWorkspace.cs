#if HAS_UNO
#nullable enable

using System;
using System.Diagnostics;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Microsoft.UI.Xaml;
using Uno.UI.RemoteControl;
using Microsoft.UI.Xaml.Tests.Common;
using Microsoft.UI.Composition;
using System.Threading;
using System.Xml;
using Windows.Storage.AccessCache;
using System.Linq;
using System.Collections.Immutable;
using Uno.UI.RuntimeTests.Helpers;
using Uno.Testing;

namespace Uno.UI.RuntimeTests.Tests.HotReload;

// Hot reload tests are only available on Skia desktop targets
[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
[NeedsDynamicCode]
public partial class Given_HotReloadWorkspace
{
	private static Process? _process;
	private static int _remoteControlPort;
	private static Process? _testAppProcess;

	/// <summary>
	/// Budget for a single run of the hot-reload app. A healthy run takes about ninety seconds; a session
	/// that breaks server-side leaves every remaining test in the app burning its own budget instead.
	/// </summary>
	internal static readonly TimeSpan TestAppTimeout = TimeSpan.FromMinutes(6);

	/// <summary>
	/// Budget for building the app. This runs from <c>[TestInitialize]</c>, so a hang here is only bounded
	/// by whatever the harness applies to initialize — never leave it unbounded.
	/// </summary>
	internal static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);

	/// <remarks>
	/// This test is running C# hot reload tests in a separate app, located 
	/// in the HRApp folder. These tests are run as "runtime tests" in the HRApp, and the
	/// results are returned as an NUnit XML result file.
	/// 
	/// The results are expanded as a single unit test result for the test below which runs
	/// in the original SamplesApp.
	/// 
	/// This secondary app is launched alongside a DevServer and can request hot reload
	/// for its own files.
	/// 
	/// On the CI oor local console, the debug logs from the DevServer and HRApp are provided using the 
	/// <see cref="Uno.UI.RuntimeTests.Tests.HotReload.Given_HotReloadWorkspace" /> type, 
	/// and can be set in debug in the SamplesApp's startup.
	/// 
	/// Note that attaching a debugger to the HRApp will disable the hot reload subsystem 
	/// in the Core CLR, making all HR runtime tests fail.
	/// 
	/// </remarks>
	// Hot reload tests are only available on Skia desktop targets
	[Filters]
	[TestMethod]
	// Raises the harness default for this test, which builds an app before it runs one. It must stay above
	// TestAppTimeout so the app is killed and reported before the harness abandons the test.
	[Timeout(8 * 60 * 1000)]
	public async Task When_HotReloadScenario(string filters)
	{
		// Remove this class and this method from the filters
		filters = string.Join(";", (filters?.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>()).ToImmutableArray().RemoveAll(IsOuterTestFilter));

		var resultFile = await RunWithinBudget(
			ct => RunTestApp(filters, ct),
			TestAppTimeout,
			$"The hot reload test app did not complete within {TestAppTimeout} and was killed. " +
			"This usually means a hot-reload never completed: look for an internal error in the " +
			"dev-server output above.");

		// Parse the nunit XML results file and extract all failed tests
		var tests = NUnitXmlParser.GetTests(resultFile);

		// An empty result set means the HRApp never ran anything, which would otherwise be reported
		// as success because there are no failures to collect.
		Assert.IsTrue(
			tests.Length > 0,
			$"The hot reload test app reported no test results at all (filters: '{filters}').");

		StringBuilder sb = new();

		foreach (var test in tests)
		{
			if (test.result != "Passed" && test.result != "Skipped")
			{
				sb.AppendLine($"Test {test.Name} failed with {test.errorMessage}");
			}
		}

		var resultMessage = sb.ToString();

		if (resultMessage.Length != 0)
		{
			Assert.Fail($"Tests failed:\n{resultMessage}");
		}
	}

	/// <summary>
	/// Runs <paramref name="run"/>, cancelling it once <paramref name="budget"/> elapses.
	/// </summary>
	/// <remarks>
	/// Running out of budget is reported as a <see cref="NonRetryableTestFailureException"/>: a retry would
	/// build and launch the app again only to wait out the same wedged session.
	/// </remarks>
	internal static async Task<T> RunWithinBudget<T>(Func<CancellationToken, Task<T>> run, TimeSpan budget, string timeoutMessage)
	{
		using var cts = new CancellationTokenSource(budget);

		try
		{
			return await run(cts.Token);
		}
		catch (OperationCanceledException e) when (cts.IsCancellationRequested)
		{
			throw new NonRetryableTestFailureException(timeoutMessage, e);
		}
	}

	/// <summary>
	/// Identifies a filter entry that names the outer test rather than one of the HRApp's own tests.
	/// </summary>
	/// <remarks>
	/// A CI retry rebuilds the filter from the published failed-tests list, which carries fully
	/// qualified names. Matching only the bare identifiers let the outer name through to the HRApp,
	/// which has no such test and consequently ran nothing.
	/// </remarks>
	private static bool IsOuterTestFilter(string filter)
		=> filter == nameof(Given_HotReloadWorkspace)
			|| filter == nameof(When_HotReloadScenario)
			|| filter.EndsWith("." + nameof(Given_HotReloadWorkspace), StringComparison.Ordinal)
			|| filter.EndsWith("." + nameof(When_HotReloadScenario), StringComparison.Ordinal);

	[TestInitialize]
	public async Task Initialize()
	{
#if !DEBUG
		if (Environment.GetEnvironmentVariable("UnoEnableHRuntimeTests") != "true")
		{
			Assert.Inconclusive($"HotReload workspace test are not enabled for this platform (UnoEnableHRuntimeTests env var is not defined)");
		}
#endif

		await InitializeServer();
		await BuildTestApp();
	}

	[TestCleanup]
	public void TestCleanupWrapper()
	{
		// StartProcess redirects both streams, so the Process owns OS pipe handles that only a Dispose
		// releases before the finalizer runs.
		var process = _testAppProcess;
		_testAppProcess = null;

		if (process is { HasExited: false })
		{
			typeof(Given_HotReloadWorkspace).Log().Warn(
				"The hot reload app was still running at cleanup and had to be killed — the run above did not complete on its own.");
		}

		ProcessHelpers.KillProcessTree(process);
		process?.Dispose();
	}

	public static async Task InitializeServer()
	{
		if (_remoteControlPort is 0)
		{
			_remoteControlPort = GetTcpPort();
		}

		EnsureServer(_remoteControlPort);
	}

	public static async Task<string> RunTestApp(string filters, CancellationToken ct)
	{
		var testOutput = Path.GetTempFileName();

		var hrAppPath = GetHotReloadAppPath();

		typeof(Given_HotReloadWorkspace).Log().Debug($"Starting test app (path{hrAppPath})");
		var p = ProcessHelpers.StartProcess(
			"dotnet",
			new() {
				"run",
				"--configuration",

				// Use the debug configuration so that remote control
				// gets properly enabled.
				"Debug",

				"--no-build",
				"--",
				"--uitest",
				testOutput,
				"--filters",
				filters
			},
			hrAppPath,
			"HRApp",

			// Required when running in CI, as VS sets it automatically in debug
			new() { ["DOTNET_MODIFIABLE_ASSEMBLIES"] = "debug" }
		);

		// Track the app before waiting on it: a run that never completes leaves this method waiting,
		// and the cleanup can only kill the app once it has been recorded here.
		_testAppProcess = p;

		await ProcessHelpers.WaitForExitAsync(p, "HRApp", ct);

		if (p.ExitCode != 0)
		{
			typeof(Given_HotReloadWorkspace).Log().Error($"Failed to start (path{hrAppPath})");

			throw new InvalidOperationException("Failed to run HR app");
		}

		return testOutput;
	}

	public static async Task BuildTestApp()
	{
		var builder = new StringBuilder();
		var process = ProcessHelpers.StartProcess(
			"dotnet",
			new() {
				"build",
				$"-p:UnoRemoteControlPort={_remoteControlPort}",
				$"-p:UnoRemoteControlHost=127.0.0.1",
				"--configuration",

				// Use the debug configuration so that remote control
				// gets properly enabled.
				"Debug"
			},
			GetHotReloadAppPath(),
			"HRAppBuild",
			output: builder
		);

		using var cts = new CancellationTokenSource(BuildTimeout);

		try
		{
			await ProcessHelpers.WaitForExitAsync(process, "HRAppBuild", cts.Token);

			if (process.ExitCode != 0)
			{
				throw new InvalidOperationException($"Failed to build app{Environment.NewLine}{builder}");
			}
		}
		catch (OperationCanceledException e) when (cts.IsCancellationRequested)
		{
			// Non-retryable whatever BuildTimeout is relative to the harness budget: a retry would only
			// wait out the same hung build.
			throw new NonRetryableTestFailureException(
				$"Building the hot reload app did not complete within {BuildTimeout}.{Environment.NewLine}{builder}", e);
		}
		finally
		{
			process.Dispose();
		}
	}

	private static string GetHotReloadAppPath()
	{
		var basePath = Path.GetDirectoryName(Application.Current.GetType().Assembly.Location)!;

		var searchPaths = new[] {
			Path.Combine(basePath, "..", "..", "..", "..", "..", "Uno.UI.RuntimeTests", "HotReload", "Frame", "HRApp"),
			Path.Combine(basePath, "..", "..", "src", "Uno.UI.RuntimeTests", "HotReload", "Frame", "HRApp"),
		};

		var hrAppPath = searchPaths
			.Where(Directory.Exists)
			.FirstOrDefault();

		if (hrAppPath is null)
		{
			throw new InvalidOperationException("Unable to find HRApp folder in " + string.Join(", ", searchPaths));
		}

		return hrAppPath;
	}

	private static string GetRCHostAppPath()
	{
		var basePath = Path.GetDirectoryName(Application.Current.GetType().Assembly.Location)!;

		var searchPaths = new[] {
			Path.Combine(basePath, "..", "..", "..", "..", "..", "Uno.UI.RemoteControl.Host", "bin"),
			Path.Combine(basePath, "..", "..", "src", "Uno.UI.RemoteControl.Host", "bin"),
		};

		var hrAppPath = searchPaths
			.Where(Directory.Exists)
			.FirstOrDefault();

		if (hrAppPath is null)
		{
			throw new InvalidOperationException("Unable to find RCHost folder in " + string.Join(", ", searchPaths));
		}

		return hrAppPath;
	}

	private static void EnsureServer(int port)
	{
		if (_process is null or { HasExited: true })
		{
			var version = GetDotnetMajorVersion();
			var runtimeVersionPath = $"net{version}.0";

			// Use the debug configuration so that remote control
			// gets properly enabled.
			var toolsPath = Path.Combine(GetRCHostAppPath(), "Debug");
			var hostBinPath = Path.Combine(toolsPath, runtimeVersionPath, "Uno.UI.RemoteControl.Host.dll");

			// GetDotnetMajorVersion() will return the .NET SDK version.
			// We may be building with TargetFramework being one version earlier.
			if (!File.Exists(hostBinPath))
			{
				version--;
				runtimeVersionPath = $"net{version}.0";
				hostBinPath = Path.Combine(toolsPath, runtimeVersionPath, "Uno.UI.RemoteControl.Host.dll");
			}

			if (!File.Exists(hostBinPath))
			{
				typeof(Given_HotReloadWorkspace).Log().Error($"RCHost {hostBinPath} does not exist");
				throw new InvalidOperationException($"Unable to find {hostBinPath}");
			}

			var arguments = $"\"{hostBinPath}\" --httpPort {port} --ppid {Process.GetCurrentProcess().Id} --metadata-updates true";

			Console.WriteLine($"Starting RCHost: {arguments}");

			var pi = new ProcessStartInfo("dotnet", arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				WorkingDirectory = Path.Combine(toolsPath),
			};

			// redirect the output
			pi.RedirectStandardOutput = true;
			pi.RedirectStandardError = true;

			_process = new System.Diagnostics.Process();

			// hookup the eventhandlers to capture the data that is received
			_process.OutputDataReceived += (sender, args) => typeof(Given_HotReloadWorkspace).Log().Debug($"[{DateTime.Now}] RCHost: " + args.Data ?? "");
			_process.ErrorDataReceived += (sender, args) => typeof(Given_HotReloadWorkspace).Log().Error($"[{DateTime.Now}] RCHost: " + args.Data ?? "");

			_process.StartInfo = pi;
			_process.Start();

			// start our event pumps
			_process.BeginOutputReadLine();
			_process.BeginErrorReadLine();
		}
	}

	private static int GetDotnetMajorVersion()
	{
		if (Application.Current.GetType().Assembly.Location is { Length: 0 })
		{
			throw new InvalidOperationException("The Application location must have a physical path location");
		}

		var result = ProcessHelpers.RunProcess("dotnet", "--version", Path.GetDirectoryName(Application.Current.GetType().Assembly.Location));

		if (result.exitCode != 0)
		{
			throw new InvalidOperationException($"Unable to detect current dotnet version (\"dotnet --version\" exited with code {result.exitCode})");
		}

		if (result.output.Contains("."))
		{
			if (int.TryParse(result.output.Substring(0, result.output.IndexOf('.')), out int majorVersion))
			{
				return majorVersion;
			}
		}

		throw new InvalidOperationException($"Unable to detect current dotnet version (\"dotnet --version\" returned \"{result.output}\")");
	}

	private static int GetTcpPort()
	{
		var l = new TcpListener(IPAddress.Loopback, 0);
		l.Start();
		var port = ((IPEndPoint)l.LocalEndpoint).Port;
		l.Stop();
		return port;
	}
}
#endif
