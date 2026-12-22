#nullable enable

using System;
using System.Collections.Immutable;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Core;
using Uno.UI.RuntimeTests.Extensions;
using Private.Infrastructure;
using Uno.UI.Samples.UITests.Helpers;

#if !HAS_UNO
using Uno.Logging;
#endif

#if HAS_UNO_WINUI
using Microsoft.UI.Dispatching;

#else
using Windows.System;
#endif

#if __SKIA__
using System.CommandLine;
#endif

namespace SamplesApp;

partial class App
{
	private static ImmutableHashSet<int> _doneTests = ImmutableHashSet<int>.Empty;
	private static int _testIdCounter = 0;

#if __WASM__
	[System.Runtime.InteropServices.JavaScript.JSExport]
#endif
	public static string GetAllTests() => SampleControl.Presentation.SampleChooserViewModel.Instance.GetAllSamplesNames();

#if __WASM__
	[System.Runtime.InteropServices.JavaScript.JSExport]
#endif
	public static bool IsTestDone(string testId) => int.TryParse(testId, out var id) ? _doneTests.Contains(id) : false;

	public static async Task<bool> HandleRuntimeTests(string args)
	{
		Console.WriteLine($"Automated runtime tests args: {args}");

		var argsPairs = ParseArgs(args);

		var runtimeTestResultFilePath = argsPairs.GetValueOrDefault(
			"--runtime-tests",
			// Used to autostart the runtime tests for iOS/Android Runtime tests
			Environment.GetEnvironmentVariable("UITEST_RUNTIME_AUTOSTART_RESULT_FILE") ?? "");

		if (argsPairs.TryGetValue("--runtime-tests-group", out var runtimeTestGroup))
		{
			Environment.SetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP", runtimeTestGroup);
		}

		if (argsPairs.TryGetValue("--runtime-tests-group-count", out var runtimeTestGroupCount))
		{
			Environment.SetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP_COUNT", runtimeTestGroupCount);
		}

		if (argsPairs.TryGetValue("--runtime-test-filter", out var runtimeTestFilter))
		{
			Environment.SetEnvironmentVariable("UITEST_RUNTIME_TESTS_FILTER", runtimeTestFilter);
		}

		if (argsPairs.TryGetValue("--runtime-tests-iterations", out var runtimeTestIterations))
		{
			Environment.SetEnvironmentVariable("UITEST_RUNTIME_TESTS_ITERATIONS", runtimeTestIterations);
		}

		if (argsPairs.TryGetValue("--runtime-tests-attempts", out var runtimeTestAttempts))
		{
			Environment.SetEnvironmentVariable("UITEST_RUNTIME_TESTS_ATTEMPTS", runtimeTestAttempts);
		}

		Console.WriteLine(
			$"Automated runtime tests output file: {runtimeTestResultFilePath} (" +
			$"UITEST_RUNTIME_TEST_GROUP: {Environment.GetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP")}, " +
			$"UITEST_RUNTIME_TEST_GROUP_COUNT: {Environment.GetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP_COUNT")}, " +
			$"UITEST_RUNTIME_TESTS_FILTER: {Environment.GetEnvironmentVariable("UITEST_RUNTIME_TESTS_FILTER")}, " +
			$"UITEST_RUNTIME_TESTS_ITERATIONS: {Environment.GetEnvironmentVariable("UITEST_RUNTIME_TESTS_ITERATIONS")}, " +
			$"UITEST_RUNTIME_TESTS_ATTEMPTS: {Environment.GetEnvironmentVariable("UITEST_RUNTIME_TESTS_ATTEMPTS")}" +
			$")");

		if (!string.IsNullOrEmpty(runtimeTestResultFilePath))
		{
			Console.WriteLine($"Writing canary file {runtimeTestResultFilePath}.canary");
			await SkiaSamplesAppHelper.SaveFile(runtimeTestResultFilePath + ".canary", DateTime.Now.ToString());

			// let the app finish its startup
			await Task.Delay(TimeSpan.FromSeconds(5));

			// The theme lives on the shell's root, which a slow machine may not have loaded yet.
			for (var i = 0; i < 600 && SampleControl.Presentation.SampleChooserViewModel.Instance.Owner?.XamlRoot is null; i++)
			{
				await Task.Delay(100);
			}

			// Runtime tests should run in light theme by default
			SampleControl.Presentation.SampleChooserViewModel.Instance.IsAppThemeLight = true;
#if WINAPPSDK
			// TEMPORARY (#27020 CI A/B): UITEST_KEEP_SHELL_SEARCH=1 skips the fix, revert before merging.
			if (Environment.GetEnvironmentVariable("UITEST_KEEP_SHELL_SEARCH") != "1")
			{
				SampleControl.Presentation.SampleChooserViewModel.Instance.Owner?.DisableSearchForRuntimeTests();
			}
			Console.WriteLine($"Shell search disabled: {Environment.GetEnvironmentVariable("UITEST_KEEP_SHELL_SEARCH") != "1"}");
#endif

			await SampleControl.Presentation.SampleChooserViewModel.Instance.RunRuntimeTests(
				CancellationToken.None,
				runtimeTestResultFilePath,
				exitCode => System.Environment.Exit(exitCode));

			return true;
		}

		return false;
	}

	/// <summary>The key/value pairs of the <c>sample=</c> launch argument, so a sample can take its own options.</summary>
	internal static IReadOnlyDictionary<string, string>? LaunchQuery { get; private set; }

	/// <summary>
	/// Flags runs driven by automation (runtime tests, screenshots, perf hooks) before the
	/// shell is created, so it skips persisted settings, recents and Home.
	/// </summary>
	private static void DetectAutomationLaunch(string args)
	{
		var unescaped = Uri.UnescapeDataString(args);

		var isAutomation =
			unescaped.Contains("--runtime-tests", StringComparison.Ordinal)
			|| unescaped.Contains("--auto-screenshots", StringComparison.Ordinal)
			|| !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UITEST_RUNTIME_AUTOSTART_RESULT_FILE"))
			|| !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP"))
			|| !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UITEST_RUNTIME_TEST_GROUP_COUNT"))
			|| Environment.GetEnvironmentVariables().Keys.OfType<string>().Any(k => k.StartsWith("UNO_PERF_", StringComparison.Ordinal));

		if (isAutomation)
		{
			Console.WriteLine("Automation launch detected: persisted shell settings, recents and Home are skipped.");
		}

		SampleControl.Presentation.SampleChooserViewModel.IsAutomationLaunch = isAutomation;
	}

	/// <summary>
	/// Applies an optional <c>theme=Light|Dark|System</c> launch argument without persisting it,
	/// and returns the arguments without it.
	/// </summary>
	private static string ApplyLaunchTheme(string args)
	{
		args = RemoveLaunchTheme(args, out var value);
		if (value is null)
		{
			return args;
		}

		Microsoft.UI.Xaml.ElementTheme? theme = value.ToLowerInvariant() switch
		{
			"light" => Microsoft.UI.Xaml.ElementTheme.Light,
			"dark" => Microsoft.UI.Xaml.ElementTheme.Dark,
			"system" or "default" => Microsoft.UI.Xaml.ElementTheme.Default,
			_ => null,
		};

		if (theme is { } requested && SampleControl.Presentation.SampleChooserViewModel.Instance is { } vm)
		{
			Console.WriteLine($"Applying launch theme {requested}");
			vm.ApplyTransientTheme(requested);
		}
		else
		{
			Console.WriteLine($"Ignored launch theme '{value}' (use Light, Dark or System).");
		}

		return args;
	}

	/// <summary>Removes a <c>theme=</c> argument; <paramref name="value"/> is null when there is none.</summary>
	internal static string RemoveLaunchTheme(string args, out string? value)
	{
		var match = ThemeArgRegex().Match(args);
		if (!match.Success)
		{
			value = null;
			return args;
		}

		value = match.Groups["value"].Value;

		// A leftover separator alone would open the "Launch arguments" dialog.
		return args.Remove(match.Index, match.Length).Trim().TrimEnd('&').TrimEnd();
	}

	[System.Text.RegularExpressions.GeneratedRegex(@"(?<=^|[&?\s])theme=(?<value>[A-Za-z]+)&?", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
	private static partial System.Text.RegularExpressions.Regex ThemeArgRegex();

	private static Dictionary<string, string> ParseArgs(string args)
		=> args.Split('&').ToDictionary(
			p => p.Split('=', 2).First(),
			p => p.Split('=', 2).Length > 1 ? p.Split('=', 2)[1] : ""
		);

#if __WASM__
	[System.Runtime.InteropServices.JavaScript.JSExport]
#endif
	public static string RunTest(string metadataName)
	{
		if (_mainWindow is null)
		{
			throw new InvalidOperationException("Cannot run tests until main window is initialized.");
		}

		try
		{
			Console.WriteLine($"Initiate Running Test {metadataName}");

			var testId = Interlocked.Increment(ref _testIdCounter);

			_ = UnitTestDispatcherCompat.From(_mainWindow).RunAsync(
				UnitTestDispatcherCompat.Priority.Normal,
				async () =>
				{
					try
					{
#if __IOS__ || __ANDROID__
						var statusBar = Windows.UI.ViewManagement.StatusBar.GetForCurrentView();
						if (statusBar != null)
						{
							_ = UnitTestDispatcherCompat.From(_mainWindow).RunAsync(
								UnitTestDispatcherCompat.Priority.Normal,
								async () => await statusBar.HideAsync()
							);
						}
#endif

#if __ANDROID__
						Windows.ApplicationModel.Core.CoreApplication.GetCurrentView().TitleBar.ExtendViewIntoTitleBar = false;
#endif

#if HAS_UNO
						// Disable the TextBox caret for new instances
						Uno.UI.FeatureConfiguration.TextBox.HideCaret = true;
#endif

						SampleControl.Presentation.SampleChooserViewModel.Instance.EnterUITestAutomation();

						var t = SampleControl.Presentation.SampleChooserViewModel.Instance.SetSelectedSample(CancellationToken.None, metadataName);
						var timeout = Task.Delay(30000);

						await Task.WhenAny(t, timeout);

						if (!(t.IsCompleted && !t.IsFaulted))
						{
							throw new TimeoutException();
						}

						ImmutableInterlocked.Update(ref _doneTests, lst => lst.Add(testId));
					}
					catch (Exception e)
					{
						Console.WriteLine($"Failed to run test {metadataName}, {e}");
					}
					finally
					{
#if HAS_UNO
						// Restore the caret for new instances
						Uno.UI.FeatureConfiguration.TextBox.HideCaret = false;
#endif
					}
				}
			);

			return testId.ToString();
		}
		catch (Exception e)
		{
			Console.WriteLine($"Failed Running Test {metadataName}, {e}");
			return "";
		}
	}

	private bool HandleAutoScreenshots(string args)
	{
#if __SKIA__
		if (string.IsNullOrEmpty(args))
		{
			return false;
		}

		// System.CommandLine's parse-error path calls Console.ResetColor(), which throws PlatformNotSupportedException
		// on WASM. Only invoke it for an actual --auto-screenshots command so other launch args (e.g. "sample=...")
		// fall through to TryNavigateToLaunchSample instead of crashing launch-argument handling.
		if (!args.Contains("--auto-screenshots", StringComparison.Ordinal))
		{
			return false;
		}

		var autoScreenshotsOption = new Option<string>("--auto-screenshots");
		var totalGroupsOption = new Option<int>("--total-groups", getDefaultValue: () => 1);
		var currentGroupIndexOption = new Option<int>("--current-group-index", getDefaultValue: () => 0);

		// SamplesApp can be opened with --runtime-tests option, which is currently manually handled in HandleLaunchArguments.
		var runtimeTestsOption = new Option<string>("--runtime-tests");
		var rootCommand = new RootCommand
		{
			autoScreenshotsOption,
			totalGroupsOption,
			currentGroupIndexOption,
			runtimeTestsOption,
		};

		bool commandReturn = false;

		rootCommand.SetHandler<string, int, int>((screenshotsPath, totalGroups, currentGroupIndex) =>
		{
			if (totalGroups < 1)
			{
				throw new ArgumentException("Total groups must be >= 1");
			}

			if (currentGroupIndex < 0 || currentGroupIndex >= totalGroups)
			{
				throw new ArgumentException("Group index is out of range.");
			}

			if (!string.IsNullOrEmpty(screenshotsPath))
			{
				Console.WriteLine($"Screenshots path: {screenshotsPath}");
				Console.WriteLine($"Total groups: {totalGroups}");
				Console.WriteLine($"Current group index: {currentGroupIndex}");

				if (MainWindow is null)
				{
					throw new InvalidOperationException("Main window must be initialized before running screenshot tests");
				}

				var n = UnitTestDispatcherCompat.From(MainWindow).RunIdleAsync(
					_ =>
					{
						var n = UnitTestDispatcherCompat.From(MainWindow).RunAsync(
							UnitTestDispatcherCompat.Priority.Normal,
							async () =>
							{
								await SampleControl.Presentation.SampleChooserViewModel.Instance.RecordAllTests(CancellationToken.None, screenshotsPath, totalGroups, currentGroupIndex, () => System.Environment.Exit(0));
							}
						);

					});

				commandReturn = true;
			}
		}, autoScreenshotsOption, totalGroupsOption, currentGroupIndexOption);

		rootCommand.Invoke(args);
		return commandReturn;
#else
		return false;
#endif
	}

	private bool TryNavigateToLaunchSample(string args)
	{
		try
		{
			// TrimStart('?') accepts the same value the in-app "copy link" button produces
			// (SampleChooserContent.QueryString), which is prefixed for use as a URL query string.
			var query = ParseArgs(Uri.UnescapeDataString(args).TrimStart('?'));
			LaunchQuery = query;

			if (!query.TryGetValue("sample", out var identifier))
			{
				return false;
			}

			// Further space-separated launch args (e.g. --FeatureConfiguration overrides) are not part
			// of the sample identifier.
			identifier = identifier.Split(' ', 2)[0];

			if (SampleControl.Presentation.SampleChooserViewModel.Instance is { IsSampleIndexLoaded: true } vm)
			{
				// A definitive no-match falls through to the regular launch-argument handling.
				return vm.TrySelectSample(CancellationToken.None, identifier);
			}

			// Sample discovery is async and races the launch: wait until the chooser knows its samples.
			_ = NavigateWithRetriesAsync(identifier);
			return true;
		}
		catch (Exception ex)
		{
			_log?.Error($"Could not navigate to initial sample - {ex}");
		}
		return false;
	}

	private static async Task NavigateWithRetriesAsync(string identifier)
	{
		try
		{
			for (var i = 0; i < 40; i++)
			{
				if (SampleControl.Presentation.SampleChooserViewModel.Instance is { IsSampleIndexLoaded: true } vm)
				{
					if (!vm.TrySelectSample(CancellationToken.None, identifier))
					{
						Console.WriteLine(vm.DumpSampleIndexForDiagnostics(identifier.Split('/')[0]));
					}

					return;
				}

				await Task.Delay(250);
			}

			Console.WriteLine($"Launch sample '{identifier}' was not resolved: the sample index did not load in time.");
		}
		catch (Exception ex)
		{
			Console.WriteLine($"Launch sample navigation failed: {ex}");
		}
	}

#if __IOS__
	[Foundation.Export("runTest:")] // notice the colon at the end of the method name
	public Foundation.NSString RunTestBackdoor(Foundation.NSString value) => new Foundation.NSString(RunTest(value));

	[Foundation.Export("isTestDone:")] // notice the colon at the end of the method name
	public Foundation.NSString IsTestDoneBackdoor(Foundation.NSString value) => new Foundation.NSString(IsTestDone(value).ToString());

	[Foundation.Export("getDisplayScreenScaling:")] // notice the colon at the end of the method name
	public Foundation.NSString GetDisplayScreenScalingBackdoor(Foundation.NSString value) => new Foundation.NSString(GetDisplayScreenScaling(value).ToString());
#endif
}
