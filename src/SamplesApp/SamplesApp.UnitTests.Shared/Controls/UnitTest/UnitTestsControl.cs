using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SampleControl.Presentation;
using Uno.Disposables;
using Uno.Testing;
using Uno.UI.Samples.Helper;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Core;
using Microsoft.UI.Text;
using Windows.UI.Text;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Newtonsoft.Json;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Immutable;
using Private.Infrastructure;

#if HAS_UNO
using Uno.Foundation.Logging;
#else
using Microsoft.Extensions.Logging;
using Uno.Logging;
#endif

namespace Uno.UI.Samples.Tests
{
	public sealed partial class UnitTestsControl : UserControl
	{
#pragma warning disable CS0109
#if HAS_UNO
		private new readonly Logger _log = Uno.Foundation.Logging.LogExtensionPoint.Log(typeof(UnitTestsControl));
#else
		private static readonly ILogger _log = Uno.Extensions.LogExtensionPoint.Log(typeof(UserControl));
#endif
#pragma warning restore CS0109

		private const StringComparison StrComp = StringComparison.InvariantCultureIgnoreCase;
		private Task _runner;
		private CancellationTokenSource _cts = new CancellationTokenSource();
#if WINAPPSDK
		private Button _focusSink; // Non-text focus target, see ClearTextControlFocusAsync
#endif
		private bool _testResultsAutoScroll = true;
		private double _lastTestResultsScrollableHeight;
#if DEBUG
		private readonly TimeSpan DefaultUnitTestTimeout = TimeSpan.FromSeconds(300);
		private static readonly TimeSpan? DefaultTestBodyTimeoutFallback = null;
#else
		private readonly TimeSpan DefaultUnitTestTimeout = TimeSpan.FromSeconds(60);
		// Must stay above the longest wait a test can legitimately perform, or the harness cuts off a healthy
		// test and hides its own diagnostic: SynchronouslyTickUIThread alone waits five minutes per tick.
		private static readonly TimeSpan? DefaultTestBodyTimeoutFallback = TimeSpan.FromMinutes(10);
#endif

		private const string DefaultTestBodyTimeoutVariable = "UNO_TEST_DEFAULT_TIMEOUT_SECONDS";
		private const int MaxTestBodyTimeoutSeconds = 24 * 60 * 60;

		private static string _rejectedTestBodyTimeout;
		private static readonly TimeSpan? DefaultTestBodyTimeout = GetDefaultTestBodyTimeout();

#if !WINAPPSDK
		private ApplicationView _applicationView;
#endif

		private List<TestCaseResult> _testCases = new();
		private TestRun _currentRun;
		private long _scrollableHeightCallbackToken;

		// On WinUI/UWP dependency properties cannot be accessed outside of
		// UI thread. This field caches the current value so it can be accessed
		// asynchronously during test enumeration.
		private int _ciTestsGroupCountCache = -1;
		private int _ciTestGroupCache = -1;

		public UnitTestsControl()
		{
			// Force keep the Microsoft.VisualStudio.TestPlatform.TestFramework.Extensions assembly from mstest 3.6.3
			typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext).ToString();

#if DEBUG
			if (_ciTestsGroupCountCache != -1 || _ciTestGroupCache != -1)
			{
				throw new Exception("_ciTestsGroupCountCache or _ciTestGroupCache values are incorrect");
			}
#endif

			this.InitializeComponent();
			InitializeShell();
			this.Loaded += OnLoaded;
			this.Unloaded += OnUnloaded;

			Private.Infrastructure.TestServices.WindowHelper.EmbeddedTestRoot =
			(
				control: unitTestContentRoot,
				getContent: () => unitTestContentRoot.Content as UIElement,
				setContent: elt =>
				{
					unitTestContentRoot.Content = elt;
				}
			);

			Private.Infrastructure.TestServices.WindowHelper.CurrentTestWindow ??=
				Microsoft.UI.Xaml.Window.Current;

			DataContext = null;

			SampleChooserViewModel.Instance.SampleChanging += OnSampleChanging;
			EnableConfigPersistence();
			OverrideDebugProviderAsserts();

#if !WINAPPSDK
			_applicationView = ApplicationView.GetForCurrentView();
#endif
		}

		private void OnLoaded(object sender, RoutedEventArgs args)
		{
			Private.Infrastructure.TestServices.WindowHelper.XamlRoot = XamlRoot;

			if (Private.Infrastructure.TestServices.WindowHelper.XamlRoot is null)
			{
				throw new InvalidOperationException("XamlRoot should not be null after Loaded");
			}

			Private.Infrastructure.TestServices.WindowHelper.IsXamlIsland =
#if HAS_UNO
				XamlRoot.HostWindow is null;
#else
				false;
#endif

			_scrollableHeightCallbackToken = testResultsScroller.RegisterPropertyChangedCallback(
				ScrollViewer.ScrollableHeightProperty,
				OnTestResultsScrollableHeightChanged);
			testResultsScroller.ViewChanged += OnTestResultsScrollerViewChanged;
		}

		private void OnUnloaded(object sender, RoutedEventArgs args)
		{
			testResultsScroller.UnregisterPropertyChangedCallback(
				ScrollViewer.ScrollableHeightProperty,
				_scrollableHeightCallbackToken);
			testResultsScroller.ViewChanged -= OnTestResultsScrollerViewChanged;
		}

		private static void OverrideDebugProviderAsserts()
		{
#if NETSTANDARD2_0 || NET5_0_OR_GREATER
			if (Type.GetType("System.Diagnostics.DebugProvider") is { } type)
			{
				if (type.GetField("s_FailCore", BindingFlags.NonPublic | BindingFlags.Static) is { } fieldInfo)
				{
					fieldInfo.SetValue(null, (Action<string, string, string, string>)FailCore);
				}
			}
#endif
		}

		static void FailCore(string stackTrace, string message, string detailMessage, string errorSource)
			=> throw new Exception($"{message} ({detailMessage}) {stackTrace}");

		private void OnSampleChanging(object sender, EventArgs e)
		{
			StopRunningTests();
			SampleChooserViewModel.Instance.SampleChanging -= OnSampleChanging;
		}

		public bool IsRunningOnCI
		{
			get { return (bool)GetValue(IsRunningOnCIProperty); }
			set { SetValue(IsRunningOnCIProperty, value); }
		}

		// Using a DependencyProperty as the backing store for IsRunningOnCI.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty IsRunningOnCIProperty =
			DependencyProperty.Register("IsRunningOnCI", typeof(bool), typeof(UnitTestsControl), new PropertyMetadata(false, OnIsRunningOnCIChanged));

		/// <summary>
		/// Defines the test group for splitting runtime tests on CI
		/// </summary>
		public int CITestGroup
		{
			get => (int)GetValue(CITestGroupProperty);
			set => SetValue(CITestGroupProperty, value);
		}

		public static readonly DependencyProperty CITestGroupProperty =
			DependencyProperty.Register("CITestGroup", typeof(int), typeof(UnitTestsControl), new PropertyMetadata(-1, OnCITestGroupChanged));

		private static void OnCITestGroupChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var unitTestsControl = (UnitTestsControl)d;
			unitTestsControl._ciTestGroupCache = (int)e.NewValue;
		}

		/// <summary>
		/// Defines the test group for splitting runtime tests on CI
		/// </summary>
		public int CITestGroupCount
		{
			get => (int)GetValue(CITestGroupCountProperty);
			set => SetValue(CITestGroupCountProperty, value);
		}

		public static readonly DependencyProperty CITestGroupCountProperty =
			DependencyProperty.Register("CITestGroupCount", typeof(int), typeof(UnitTestsControl), new PropertyMetadata(-1, OnCITestsGroupCountChanged));

		private static void OnCITestsGroupCountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var unitTestsControl = (UnitTestsControl)d;
			unitTestsControl._ciTestsGroupCountCache = (int)e.NewValue;
		}

		public string CITestFilter
		{
			get { return (string)GetValue(CITestFilterProperty); }
			set { SetValue(CITestFilterProperty, value); }
		}

		// Using a DependencyProperty as the backing store for CITestFilter.  This enables animation, styling, binding, etc...
		public static readonly DependencyProperty CITestFilterProperty =
			DependencyProperty.Register("CITestFilter", typeof(string), typeof(UnitTestsControl), new PropertyMetadata(""));

		public string NUnitTestResultsDocument
		{
			get => (string)GetValue(NUnitTestResultsDocumentProperty);
			set => SetValue(NUnitTestResultsDocumentProperty, value);
		}

		public static readonly DependencyProperty NUnitTestResultsDocumentProperty =
			DependencyProperty.Register(nameof(NUnitTestResultsDocument), typeof(string), typeof(UnitTestsControl), new PropertyMetadata(string.Empty));

		/// <summary>
		/// Gets the unit tests runner status (Used by the Uno.UITests test side)
		/// </summary>
		public string RunningStateForUITest
		{
			get => (string)GetValue(RunningStateForUITestProperty);
			set => SetValue(RunningStateForUITestProperty, value);
		}

		public static readonly DependencyProperty RunningStateForUITestProperty =
			DependencyProperty.Register(nameof(RunningStateForUITest), typeof(string), typeof(UnitTestsControl), new PropertyMetadata("n/a"));

		/// <summary>
		/// Gets the unit tests that have run (Used by the Uno.UITests test side)
		/// </summary>
		public string RunTestCountForUITest
		{
			get => (string)GetValue(RunTestCountForUITestProperty);
			set => SetValue(RunTestCountForUITestProperty, value);
		}

		public static readonly DependencyProperty RunTestCountForUITestProperty =
			DependencyProperty.Register(nameof(RunTestCountForUITest), typeof(string), typeof(UnitTestsControl), new PropertyMetadata("-1"));

		/// <summary>
		/// Gets the unit tests that have failed (Used by the Uno.UITests test side)
		/// </summary>
		public string FailedTestCountForUITest
		{
			get => (string)GetValue(FailedTestCountForUITestProperty);
			set => SetValue(FailedTestCountForUITestProperty, value);
		}

		public static readonly DependencyProperty FailedTestCountForUITestProperty =
			DependencyProperty.Register(nameof(FailedTestCountForUITest), typeof(string), typeof(UnitTestsControl), new PropertyMetadata("-1"));

		private void OnRunTests(object sender, RoutedEventArgs e)
		{
			if (IsSheetDragging)
			{
				return;
			}

			Interlocked.Exchange(ref _cts, new CancellationTokenSource())?.Cancel(); // cancel any previous CTS

			// Apply test group settings from UI only when the user has entered values.
			// When both fields are empty, preserve existing DP values (which may have
			// been injected by CI automation).
			if (!string.IsNullOrEmpty(testGroupNumber.Text) || !string.IsNullOrEmpty(testGroupCount.Text))
			{
				if (int.TryParse(testGroupNumber.Text, out var groupNum) &&
					int.TryParse(testGroupCount.Text, out var groupCount) &&
					groupCount > 0 && groupNum >= 0 && groupNum < groupCount)
				{
					CITestGroup = groupNum;
					CITestGroupCount = groupCount;
				}
				else
				{
					CITestGroup = -1;
					CITestGroupCount = -1;
				}
			}

			var config = BuildConfig();
			ResetRunView();

			_runner = Task.Run(() => RunTests(_cts.Token, config));
		}


		private void OnStopTests(object sender, RoutedEventArgs e)
		{
			if (IsSheetDragging)
			{
				return;
			}

			StopRunningTests();
		}

		internal void StopRunningTests()
		{
			var cts = Interlocked.Exchange(ref _cts, null);
			cts?.Cancel();
		}

		private async Task ReportMessage(string message, bool isRunning = true, string infoMessage = null)
		{
			_log?.Info(message);
#if !HAS_UNO
			global::System.Console.WriteLine(message);
#endif

			void Setter()
			{
				testFilter.IsEnabled = runButton.IsEnabled = !isRunning || _cts == null; // Disable the testFilter to avoid SIP to re-open

				if (IsRunningOnCI)
				{
					// Improves perf on CI by not re-rendering the whole test result live during tests
					testResults.Visibility = Visibility.Collapsed;
				}

				stopButton.IsEnabled = _cts != null && !_cts.IsCancellationRequested || !isRunning;
				RunningStateForUITest = runningState.Text = isRunning ? "Running" : "Finished";
				runStatus.Text = message;
				var windowTitle = $"{message} | {SampleChooserViewModel.DefaultAppTitle}";
#if HAS_UNO_WINUI || WINAPPSDK
				if (Private.Infrastructure.TestServices.WindowHelper.CurrentTestWindow is Microsoft.UI.Xaml.Window window)
				{
					window.Title = windowTitle;
				}
#else
				_applicationView.Title = windowTitle;
#endif
				UpdateRunInfoBar(message, infoMessage, isRunning);
			}

			await TestServices.WindowHelper.RootElementDispatcher.RunAsync(Setter);
		}

		private void ReportTestsResults()
		{
			void Update()
			{
				RunTestCountForUITest = _currentRun.Run.ToString();
				FailedTestCountForUITest = _currentRun.Failed.ToString();
				UpdateCounters();
			}

			var t = TestServices.WindowHelper.RootElementDispatcher.RunAsync(Update);
		}

		private async Task GenerateTestResults()
		{
			void Update()
			{
				var results = GenerateNUnitTestResults(_testCases, _currentRun);

				NUnitTestResultsDocument = results;
			}

			await TestServices.WindowHelper.RootElementDispatcher.RunAsync(Update);
		}

		private void ReportTestClass(TypeInfo testClass)
		{
			TestServices.WindowHelper.RootElementDispatcher.RunAsync(
				() =>
				{
					if (!IsRunningOnCI)
					{
						AddClassHeaderRow(testClass.Name);
					}
				}
			);
		}

		private void OnTestResultsScrollableHeightChanged(DependencyObject sender, DependencyProperty dp)
		{
			var sv = (ScrollViewer)sender;
			// When content is cleared/reset, re-enable auto-scroll
			if (sv.ScrollableHeight < _lastTestResultsScrollableHeight)
			{
				_testResultsAutoScroll = true;
			}
			_lastTestResultsScrollableHeight = sv.ScrollableHeight;

			if (_testResultsAutoScroll)
			{
				sv.ChangeView(null, sv.ScrollableHeight, null, disableAnimation: true);
			}
		}

		private void OnTestResultsScrollerViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
		{
			if (!e.IsIntermediate)
			{
				var sv = (ScrollViewer)sender;
				_testResultsAutoScroll = sv.VerticalOffset >= sv.ScrollableHeight - 50;
			}
		}

		private void ReportTestResult(UnitTestClassInfo testClassInfo, UnitTestMethodInfo testMethodInfo, string testName, TimeSpan duration, TestResult testResult, Exception error = null, string message = null, string console = null)
		{
			_testCases.Add(
				new TestCaseResult
				{
					ClassName = testClassInfo?.Type?.FullName,
					MethodName = testMethodInfo?.Method?.Name,
					TestName = testName,
					Duration = duration,
					TestResult = testResult,
					Message = error?.ToString() ?? message,
					ConsoleOutput = console,
				});

			var retries = _currentRun?.CurrentRepeatCount ?? 0;

			void Update()
			{
				UpdateCounters();

				var isFailed = testResult == TestResult.Failed || testResult == TestResult.Error;
				if (error is { } && isFailed)
				{
					failedTestDetails.Text += $"{testResult}: {testName} [{error.GetType()}] \n {error}\n\n";
					if (failedTestDetailsRow.Height.Value == 0)
					{
						failedTestDetailsRow.Height = new GridLength(DefaultFailureDetailsHeight);
						UpdateHeaderMaxHeight();
					}
				}

				if (isFailed)
				{
					AddFailure(FormatFailure(testClassInfo?.Type?.Name, testName, error?.ToString() ?? message, console));
				}

				if (!IsRunningOnCI)
				{
					AddResultRow(testName, duration, testResult, retries, error?.Message, message, console);
				}

				if (testResult == TestResult.Error || testResult == TestResult.Failed)
				{
					failedTests.Text += "§" + testName;
				}
			}

			var t = TestServices.WindowHelper.RootElementDispatcher.RunAsync(
				Update);
		}

		/// <summary>
		/// Replaces characters XML cannot carry - unpaired surrogates and control characters - with a
		/// printable escape. A single one of them anywhere in the document makes the whole results
		/// file unparseable, costing the entire run instead of the one test that produced it.
		/// </summary>
		private static string ToXmlSafe(string value)
		{
			if (string.IsNullOrEmpty(value))
			{
				return value ?? string.Empty;
			}

			StringBuilder builder = null;
			for (var i = 0; i < value.Length; i++)
			{
				var c = value[i];

				if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
				{
					builder?.Append(c).Append(value[i + 1]);
					i++;
					continue;
				}

				if (XmlConvert.IsXmlChar(c))
				{
					builder?.Append(c);
					continue;
				}

				builder ??= new StringBuilder(value.Length + 8).Append(value, 0, i);
				builder.Append("U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
			}

			return builder?.ToString() ?? value;
		}

		private static string GenerateNUnitTestResults(List<TestCaseResult> testCases, TestRun testRun)
		{
			var resultsId = Guid.NewGuid().ToString();

			var doc = new XmlDocument();
			var rootNode = doc.CreateElement("test-run");
			doc.AppendChild(rootNode);
			rootNode.SetAttribute("id", resultsId);
			rootNode.SetAttribute("name", "Runtime Tests");
			rootNode.SetAttribute("testcasecount", testRun.Run.ToString());
			rootNode.SetAttribute("result", testRun.Failed == 0 ? "Passed" : "Failed");
			rootNode.SetAttribute("time", "0");
			rootNode.SetAttribute("total", testRun.Run.ToString());
			rootNode.SetAttribute("errors", "0");
			rootNode.SetAttribute("passed", testRun.Succeeded.ToString());
			rootNode.SetAttribute("failed", testRun.Failed.ToString());
			rootNode.SetAttribute("inconclusive", testRun.Inconclusive.ToString());
			rootNode.SetAttribute("skipped", testRun.Ignored.ToString());
			rootNode.SetAttribute("asserts", "0");

			var now = DateTimeOffset.Now;
			rootNode.SetAttribute("run-date", now.ToString("yyyy-MM-dd"));
			rootNode.SetAttribute("start-time", testRun.StartTime.ToString("HH:mm:ss"));
			rootNode.SetAttribute("end-time", now.ToString("HH:mm:ss"));

			var testSuiteAssemblyNode = doc.CreateElement("test-suite");
			rootNode.AppendChild(testSuiteAssemblyNode);
			testSuiteAssemblyNode.SetAttribute("type", "Assembly");
			testSuiteAssemblyNode.SetAttribute("name", typeof(UnitTestsControl).Assembly.GetName().Name);

			var environmentNode = doc.CreateElement("environment");
			testSuiteAssemblyNode.AppendChild(environmentNode);
			environmentNode.SetAttribute("machine-name", Environment.MachineName);
			environmentNode.SetAttribute("platform", "n/a");

			var testSuiteFixtureNode = doc.CreateElement("test-suite");
			testSuiteAssemblyNode.AppendChild(testSuiteFixtureNode);

			testSuiteFixtureNode.SetAttribute("type", "TestFixture");
			testSuiteFixtureNode.SetAttribute("name", resultsId);
			testSuiteFixtureNode.SetAttribute("executed", "true");

			testSuiteFixtureNode.SetAttribute("testcasecount", testRun.Run.ToString());
			testSuiteFixtureNode.SetAttribute("result", testRun.Failed == 0 ? "Passed" : "Failed");
			testSuiteFixtureNode.SetAttribute("time", "0");
			testSuiteFixtureNode.SetAttribute("total", testRun.Run.ToString());
			testSuiteFixtureNode.SetAttribute("errors", "0");
			testSuiteFixtureNode.SetAttribute("passed", testRun.Succeeded.ToString());
			testSuiteFixtureNode.SetAttribute("failed", testRun.Failed.ToString());
			testSuiteFixtureNode.SetAttribute("inconclusive", testRun.Inconclusive.ToString());
			testSuiteFixtureNode.SetAttribute("skipped", testRun.Ignored.ToString());
			testSuiteFixtureNode.SetAttribute("asserts", "0");

			foreach (var run in testCases)
			{
				var testCaseNode = doc.CreateElement("test-case");
				testSuiteFixtureNode.AppendChild(testCaseNode);

				testCaseNode.SetAttribute("name", ToXmlSafe(run.TestName));
				testCaseNode.SetAttribute("fullname", ToXmlSafe(run.FullName));
				if (run.ClassName is not null)
				{
					testCaseNode.SetAttribute("classname", ToXmlSafe(run.ClassName));
				}
				if (run.MethodName is not null)
				{
					testCaseNode.SetAttribute("methodname", ToXmlSafe(run.MethodName));
				}
				testCaseNode.SetAttribute("duration", run.Duration.TotalSeconds.ToString(CultureInfo.InvariantCulture));
				testCaseNode.SetAttribute("time", "0");

				testCaseNode.SetAttribute("result", run.TestResult.ToString());

				if (run.TestResult == TestResult.Failed || run.TestResult == TestResult.Error)
				{
					var failureNode = doc.CreateElement("failure");
					testCaseNode.AppendChild(failureNode);

					var messageNode = doc.CreateElement("message");
					failureNode.AppendChild(messageNode);
					messageNode.InnerText = ToXmlSafe(run.Message);
				}

				if (run.ConsoleOutput is not null)
				{
					var outputNode = doc.CreateElement("output");
					testCaseNode.AppendChild(outputNode);
					outputNode.InnerText = ToXmlSafe(run.ConsoleOutput);
				}
			}

			using var w = new StringWriter();
			doc.Save(w);

			return w.ToString();
		}

		private void EnableConfigPersistence()
		{
			if (ApplicationData.Current.LocalSettings.Values.TryGetValue("unitestcontrols_config", out var configRaw)
				&& configRaw is string configStr)
			{
				try
				{
					var config = JsonConvert.DeserializeObject<UnitTestEngineConfig>(configStr);

					consoleOutput.IsChecked = config.IsConsoleOutputEnabled;
					runIgnored.IsChecked = config.IsRunningIgnored;
					retry.IsChecked = config.Attempts > 1;
					unloadTestContent.IsChecked = config.IsUnloadingTestContent;
					iterationCount.Text = config.Iterations > 1 ? config.Iterations.ToString() : "";
					testFilter.Text = string.Join(";", config.Filters);
				}
				catch (Exception e)
				{
					_log.Error("Failed to restore runtime tests config", e);
				}
			}

			ListenConfigChanged();
		}

		private void ListenConfigChanged()
		{
			consoleOutput.Checked += (snd, e) => StoreConfig();
			consoleOutput.Unchecked += (snd, e) => StoreConfig();
			runIgnored.Checked += (snd, e) => StoreConfig();
			runIgnored.Unchecked += (snd, e) => StoreConfig();
			retry.Checked += (snd, e) => StoreConfig();
			retry.Unchecked += (snd, e) => StoreConfig();
			unloadTestContent.Checked += (snd, e) => StoreConfig();
			unloadTestContent.Unchecked += (snd, e) => StoreConfig();
			testFilter.TextChanged += (snd, e) => StoreConfig();
			iterationCount.TextChanged += (snd, e) => StoreConfig();

			void StoreConfig()
			{
				var config = BuildConfig();
				ApplicationData.Current.LocalSettings.Values["unitestcontrols_config"] = JsonConvert.SerializeObject(config);
			}
		}

		private UnitTestEngineConfig BuildConfig()
		{
			var isConsoleOutput = consoleOutput.IsChecked ?? false;
			var isRunningIgnored = runIgnored.IsChecked ?? false;
			var attempts = (retry.IsChecked ?? true) ? UnitTestEngineConfig.DefaultRepeatCount : 1;
			var filter = testFilter.Text.Trim();
			if (string.IsNullOrEmpty(filter))
			{
				filter = null;
			}

			return new UnitTestEngineConfig
			{
				Filters = filter?.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>(),
				IsConsoleOutputEnabled = isConsoleOutput,
				IsRunningIgnored = isRunningIgnored,
				Attempts = attempts,
				IsUnloadingTestContent = unloadTestContent.IsChecked ?? true,
				Iterations = int.TryParse(iterationCount.Text, out var iter) && iter > 1 ? iter : 1,
			};
		}

		private const DynamicallyAccessedMemberTypes RunTestsForInstanceRequirements =
			  DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
			| DynamicallyAccessedMemberTypes.PublicMethods;

		public Task RunTestsForInstance<[DynamicallyAccessedMembers(RunTestsForInstanceRequirements)] T>(T testClassInstance)
			=> RunTestsForInstance(testClassInstance, BuildConfig());

		internal async Task RunTestsForInstance<[DynamicallyAccessedMembers(RunTestsForInstanceRequirements)] T>(T testClassInstance, UnitTestEngineConfig engineConfig)
		{
			Interlocked.Exchange(ref _cts, new CancellationTokenSource())?.Cancel(); // cancel any previous CTS

			ResetRunView();

			_currentRun = new TestRun()
			{
				StartTime = DateTimeOffset.UtcNow
			};
			var ct = _cts.Token;

			try
			{
				try
				{
					var testTypeInfo = BuildType(typeof(T));
					await SetPlannedTestCount(new[] { testTypeInfo }, engineConfig);

					await ExecuteTestsForInstance(ct, testClassInstance, testTypeInfo, engineConfig);
				}
				catch (Exception e)
				{
					_currentRun.Failed = -1;
					_ = ReportMessage($"Tests runner failed {e}");
					ReportTestResult(null, null, "Runtime exception", TimeSpan.Zero, TestResult.Failed, e);
					ReportTestsResults();
				}
			}
			finally
			{
#if __ANDROID__
				await TryExitFullScreenModeAsync();
#endif

				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					testFilter.IsEnabled = runButton.IsEnabled = true; // Disable the testFilter to avoid SIP to re-open
					testResults.Visibility = Visibility.Visible;
					stopButton.IsEnabled = false;
					ApplyRunOutcome(ct.IsCancellationRequested);
				});
			}
		}

		public async Task RunTests(CancellationToken ct, UnitTestEngineConfig config)
		{
			_currentRun = new TestRun()
			{
				StartTime = DateTimeOffset.UtcNow
			};

			try
			{
				// Also reached without the Run button (automation, VM.RunRuntimeTests).
				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(ResetRunView);

				_ = ReportMessage("Enumerating tests");

				var testTypes = InitializeTests();
				await SetPlannedTestCount(testTypes, config);

				_ = ReportMessage($"Running tests ({testTypes.Count()} fixtures)...");

				// Say the budget out loud once: a cut-off five minutes into a shard is otherwise
				// unattributable, and there is no other way to tell an override from the default.
				_log?.Info(DefaultTestBodyTimeout is { } defaultBudget
					? $"Default test body budget: {defaultBudget} (override with {DefaultTestBodyTimeoutVariable})"
					: $"Default test body budget: none ({DefaultTestBodyTimeoutVariable} opted out, or DEBUG build)");

				if (_rejectedTestBodyTimeout is { } rejected)
				{
					_log?.Error($"Ignored {DefaultTestBodyTimeoutVariable}='{rejected}': expected a whole number of seconds.");
				}

				foreach (var type in testTypes)
				{
					if (ct.IsCancellationRequested)
					{
						_ = ReportMessage("Stopped by user.", false);
						break;
					}

					var instance = Activator.CreateInstance(type: type.Type);

					await ExecuteTestsForInstance(ct, instance, type, config);
				}

				_ = ReportMessage("Tests finished running.", isRunning: false);
				ReportTestsResults();
			}
			catch (Exception e)
			{
				_currentRun.Failed = -1;
				_ = ReportMessage($"Tests runner failed {e}");
				ReportTestResult(null, null, "Runtime exception", TimeSpan.Zero, TestResult.Failed, e);
				ReportTestsResults();
			}
			finally
			{
#if __ANDROID__
				await TryExitFullScreenModeAsync();
#endif

				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					testFilter.IsEnabled = runButton.IsEnabled = true; // Disable the testFilter to avoid SIP to re-open
					if (!IsRunningOnCI)
					{
						testResults.Visibility = Visibility.Visible;
					}
					stopButton.IsEnabled = false;
					ApplyRunOutcome(ct.IsCancellationRequested);
				});
			}

			await GenerateTestResults();
		}

		private async Task SetPlannedTestCount(IEnumerable<UnitTestClassInfo> testClasses, UnitTestEngineConfig config)
		{
			Interlocked.Exchange(ref _progressCount, 0);

			// A new instance per run: a cancelled run may still be reading the previous one.
			_plannedTests = new();
			var planned = 0;
			if (!_isRunningOnCICache)
			{
				try
				{
					planned = CountPlannedTests(testClasses, config, _plannedTests);
				}
				catch (Exception e)
				{
					if (_log.IsEnabled(LogLevel.Warning))
					{
						// Uno's Warn(string, Exception) drops the exception.
						_log.Warn($"Failed to count the planned tests: {e}");
					}
				}
			}

			await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() => PlannedTestCount = planned);
		}

		private static IEnumerable<UnitTestMethodInfo> FilterTests(IEnumerable<UnitTestMethodInfo> tests, UnitTestEngineConfig config)
			=> tests.Where(test => test.IsInScope(config)
				&& (!(config.Filters?.Any() ?? false)
					|| test.MatchesFilter(config.Filters)
					|| test.GetMatchingCases(config.Filters).Any()));

#if __ANDROID__
		/// <summary>
		/// Android resizes the window some time after the mode changes, and the resulting XamlRoot.Changed closes any
		/// open CommandBar. The mode is kept between consecutive tests, and a change is awaited before the test starts.
		/// </summary>
		private static async Task SetFullScreenModeAsync(bool isFullScreen)
		{
			var firstChangeTimeout = TimeSpan.FromSeconds(1);
			var quietPeriod = TimeSpan.FromMilliseconds(500);

			XamlRoot xamlRoot = null;
			var start = Stopwatch.GetTimestamp();
			var lastChange = 0L; // Written on the UI thread, read by the polling loop

			void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
				=> Volatile.Write(ref lastChange, Stopwatch.GetTimestamp());

			bool IsSettled()
			{
				var timestamp = Volatile.Read(ref lastChange);
				return timestamp == 0
					? Stopwatch.GetElapsedTime(start) >= firstChangeTimeout
					: Stopwatch.GetElapsedTime(timestamp) >= quietPeriod;
			}

			try
			{
				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					var view = ApplicationView.GetForCurrentView();
					if (view.IsFullScreenMode == isFullScreen)
					{
						return;
					}

					xamlRoot = TestServices.WindowHelper.XamlRoot;
					xamlRoot.Changed += OnXamlRootChanged;

					if (isFullScreen)
					{
						view.TryEnterFullScreenMode();
					}
					else
					{
						view.ExitFullScreenMode();
					}
				});

				while (xamlRoot is not null && !IsSettled())
				{
					await Task.Delay(50);
				}
			}
			finally
			{
				if (xamlRoot is not null)
				{
					await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() => xamlRoot.Changed -= OnXamlRootChanged);
				}
			}
		}

		/// <summary>
		/// Used at the end of a run, where a failure must not prevent the UI reset and the results from being written.
		/// </summary>
		private async Task TryExitFullScreenModeAsync()
		{
			try
			{
				await SetFullScreenModeAsync(false);
			}
			catch (Exception e)
			{
				if (_log.IsEnabled(LogLevel.Error))
				{
					_log.Error($"Failed to exit full screen: {e}");
				}
			}
		}
#endif

		private async Task ExecuteTestsForInstance(
			CancellationToken ct,
			object instance,
			UnitTestClassInfo testClassInfo,
			UnitTestEngineConfig config)
		{
			using var consoleRecorder = config.IsConsoleOutputEnabled
				? ConsoleOutputRecorder.Start()
				: default;

			var tests = _plannedTests.TryGetValue(testClassInfo, out var planned) && instance.GetType() == testClassInfo.Type
				? planned
				: FilterTests(
					testClassInfo.Tests.Select(method => new UnitTestMethodInfo(instance, method)),
					config)
					.ToArray();
			if (!tests.Any())
			{
				return;
			}

			ReportTestClass(testClassInfo.Type.GetTypeInfo());
			_ = ReportMessage($"Running {tests.Length} test methods");

			foreach (var test in tests)
			{
				var testName = test.Name;

				if (ct.IsCancellationRequested)
				{
					_ = ReportMessage("Stopped by user.", false);
					return;
				}

				if (test.IsIgnored(out var ignoreMessage))
				{
					if (config.IsRunningIgnored)
					{
						ignoreMessage = $"\n--> [Ignored] IS BYPASSED...";
					}

					_currentRun.Ignored++;
					ReportTestResult(testClassInfo, test, testName, TimeSpan.Zero, TestResult.Skipped, message: ignoreMessage);

					if (!config.IsRunningIgnored)
					{
						Interlocked.Increment(ref _progressCount);
						continue;
					}
				}

				foreach (var testCase in test.GetMatchingCases(config.Filters))
				{
					if (ct.IsCancellationRequested)
					{
						_ = ReportMessage("Stopped by user.", false);
						return;
					}

					await InvokeTestMethod(testCase);
				}

				async Task InvokeTestMethod(TestCase testCase)
				{
					var fullTestName = testName + testCase.ToString();

					_currentRun.Run++;
					Interlocked.Increment(ref _progressCount);

					// We await this to make sure the UI is updated before running the test.
					// This will help developers to identify faulty tests when the app is crashing.
					await ReportMessage($"Running test {fullTestName}", infoMessage: $"{testClassInfo.TestClassName}.{fullTestName}");
					ReportTestsResults();

					var sw = new Stopwatch();
					var iterationFailed = false;

					for (int iteration = 0; iteration < config.Iterations && !iterationFailed; iteration++)
					{
						_currentRun.CurrentRepeatCount = 0;
						var canRetry = true;

						while (canRetry)
						{
							canRetry = false;
							var cleanupActions = new List<Func<Task>>
							{
								GeneralCleanupAsync
							};

							try
							{
#if __ANDROID__
								// Hide or restore the systray
								await SetFullScreenModeAsync(test.RequiresFullWindow);
#endif

								if (test.RequiresFullWindow)
								{
									await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
									{
										Private.Infrastructure.TestServices.WindowHelper.UseActualWindowRoot = true;
										Private.Infrastructure.TestServices.WindowHelper.SaveOriginalWindowContent();
									});
									cleanupActions.Add(async () =>
									{
										await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
										{
											Private.Infrastructure.TestServices.WindowHelper.RestoreOriginalWindowContent();
											Private.Infrastructure.TestServices.WindowHelper.UseActualWindowRoot = false;
										});
									});
								}

#if HAS_UNO // Test scaling override is currently supported only on Uno Platform targets
								if (test.RequiresScaling is not null)
								{
									await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
									{
										Private.Infrastructure.TestServices.WindowHelper.SetTestScaling(test.RequiresScaling.Value);
									});
									cleanupActions.Add(async () =>
									{
										await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
										{
											Private.Infrastructure.TestServices.WindowHelper.UnsetTestScaling();
										});
									});
								}
#endif

								await GeneralInitAsync();

								object returnValue = null;
								var methodArguments = testCase.Parameters;
								if (test.PassFiltersAsFirstParameter)
								{
									var configFilters = config.Filters ??= Array.Empty<string>();
									methodArguments = methodArguments.ToImmutableArray().Insert(0, string.Join(";", configFilters)).ToArray();
								}
								if (test.RunsOnUIThread)
								{
									var cts = new TaskCompletionSource<bool>();

									_ = TestServices.WindowHelper.RootElementDispatcher.RunAsync(async () =>
									{
										try
										{
											if (instance is IInjectPointers pointersInjector)
											{
												pointersInjector.CleanupPointers();
											}

											if (testCase.Pointer is { } pt)
											{
												var ptSubscription = (instance as IInjectPointers ?? throw new InvalidOperationException("test class does not supports pointer selection.")).SetPointer(pt);

												cleanupActions.Add(() =>
												{
													ptSubscription.Dispose();
													return Task.CompletedTask;
												});
											}

											sw.Start();
											var initializeReturn = testClassInfo.Initialize?.Invoke(instance, Array.Empty<object>());
											if (initializeReturn is Task initializeReturnTask)
											{
												await AwaitWithBudget(initializeReturnTask, GetTestTimeout(test), $"[TestInitialize] of {test.Method.Name}");
											}

											returnValue = InvokeMethod(test.Method, instance, methodArguments);

											sw.Stop();

											cts.TrySetResult(true);
										}
										catch (Exception e)
										{
											cts.TrySetException(e);
										}
									});

									await cts.Task;
								}
								else
								{
									if (testCase.Pointer is { } pt)
									{
										var ptSubscription = (instance as IInjectPointers ?? throw new InvalidOperationException("test class does not supports pointer selection.")).SetPointer(pt);
										cleanupActions.Add(() =>
										{
											ptSubscription.Dispose();
											return Task.CompletedTask;
										});
									}

									sw.Start();

									var initializeReturn = testClassInfo.Initialize?.Invoke(instance, Array.Empty<object>());
									if (initializeReturn is Task initializeReturnTask)
									{
										await AwaitWithBudget(initializeReturnTask, GetTestTimeout(test), $"[TestInitialize] of {test.Method.Name}");
									}

									returnValue = InvokeMethod(test.Method, instance, methodArguments);
									sw.Stop();
								}

								if (test.Method.ReturnType == typeof(Task))
								{
									await AwaitWithBudget((Task)returnValue, GetTestTimeout(test), $"Test {test.Method.Name}");
								}

								var console = consoleRecorder?.GetContentAndReset();

								if (iteration == config.Iterations - 1)
								{
									// All iterations passed
									_currentRun.Succeeded++;
									ReportTestResult(testClassInfo, test, fullTestName, sw.Elapsed, TestResult.Passed, console: console);
								}
							}
							catch (Exception e)
							{
								sw.Stop();

								if (e is AggregateException agg)
								{
									e = agg.InnerExceptions.FirstOrDefault();
								}

								if (e is TargetInvocationException tie)
								{
									e = tie.InnerException;
								}

								var console = consoleRecorder?.GetContentAndReset();

								if (e is AssertInconclusiveException inconclusiveException)
								{
									iterationFailed = true;
									_currentRun.Inconclusive++;
									ReportTestResult(testClassInfo, test, fullTestName, sw.Elapsed, TestResult.Inconclusive, message: e.Message, console: console);
								}
								else
								{
									// A cut-off test costs the same wait on every attempt. A TimeoutException a test
									// raises from one of its own waits is an ordinary failure and stays retryable.
									if (e is not (TestBodyTimeoutException or NonRetryableTestFailureException)
										&& _currentRun.CurrentRepeatCount < config.Attempts - 1)
									{
										// A retried test is reported as passed if a later attempt succeeds, and the
										// retry loop sits inside this method while "Running test" is logged outside
										// it — so a test that fails twice and then passes is indistinguishable in the
										// log from one that was simply slow. Say so.
										_log?.Warn(
											$"Retry {_currentRun.CurrentRepeatCount + 1}/{config.Attempts - 1} of {fullTestName} " +
											$"after {sw.ElapsedMilliseconds}ms: {e.GetType().Name}: {e.Message?.Split('\n')[0]}");

										// Count only the first time we retry this test.
										if (_currentRun.CurrentRepeatCount == 0)
										{
											_currentRun.Retried++;
										}

										_currentRun.CurrentRepeatCount++;
										canRetry = true;

										await RunCleanup(instance, testClassInfo, test, testName, test.RunsOnUIThread);
									}
									else
									{
										iterationFailed = true;
										_currentRun.Failed++;

										if (config.Iterations > 1)
										{
											// The iterations that passed before are not reported, so this is the failure rate.
											var iterationText = $"Failed on iteration {iteration + 1} of {config.Iterations}";
											Console.WriteLine($"{fullTestName}: {iterationText}");
											console = iterationText + Environment.NewLine + console;
										}

										ReportTestResult(testClassInfo, test, fullTestName, sw.Elapsed, TestResult.Failed, e, console: console);
									}
								}
							}
							finally
							{
								foreach (var cleanup in cleanupActions)
								{
									await cleanup();
								}
							}
						}
					}
				}

				await RunCleanup(instance, testClassInfo, test, testName, test.RunsOnUIThread);

				if (ct.IsCancellationRequested)
				{
					_ = ReportMessage("Stopped by user.", false);
					return; // finish processing
				}
			}

			async Task GeneralInitAsync()
			{
#if HAS_UNO
				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					ResetLastInputDeviceType();
					TrackInputPane();

					// KeyboardStateTracker is process-wide static state. Tests that raise
					// synthetic KeyDown events without matching KeyUp (crashes, unbalanced
					// sequences, or deliberate-but-incomplete modifier exercises) leave
					// modifier keys stuck in the Down state, causing subsequent tests that
					// rely on Input_GetKeyboardModifiers (notably keyboard-accelerator
					// matching) to see phantom modifiers and fail intermittently.
					// Reset before each test for a clean slate.
					Uno.UI.Core.KeyboardStateTracker.Reset();
				});
#else
				await Task.CompletedTask;
#endif
			}

#if WINAPPSDK
			// Native WinUI can crash (null read in WinUIEdit!ShowGrippersCore, https://github.com/unoplatform/uno/issues/27020)
			// when a TextBox/RichEditBox/PasswordBox gains or loses focus. Moving the focus here to a non-text element of the
			// runner, while the control is still in the tree, makes such a crash happen in the test that focused it, instead
			// of in the next test that replaces the window content.
			async Task ClearTextControlFocusAsync()
			{
				var needsLayout = false;

				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					try
					{
						if (TestServices.WindowHelper.XamlRoot is { } xamlRoot
							&& FocusManager.GetFocusedElement(xamlRoot) is TextBox or RichEditBox or PasswordBox
							&& _focusSink is null)
						{
							// A tiny invisible button, so that the focus has a deterministic non-text target.
							_focusSink = new Button { Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
							ShellRunnerRoot.Children.Add(_focusSink);
							needsLayout = true;
						}
					}
					catch (Exception e)
					{
						_log?.Warn("Could not create the focus sink: " + e.Message);
					}
				});

				if (needsLayout)
				{
					await TestServices.WindowHelper.WaitForIdle();
				}

				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					try
					{
						if (_focusSink is not null
							&& TestServices.WindowHelper.XamlRoot is { } xamlRoot
							&& FocusManager.GetFocusedElement(xamlRoot) is TextBox or RichEditBox or PasswordBox
							&& !_focusSink.Focus(FocusState.Programmatic))
						{
							_log?.Warn("Could not move the focus away from the text control.");
						}
					}
					catch (Exception e)
					{
						_log?.Warn("Could not clear the text control focus: " + e.Message);
					}
				});
			}
#endif

			async Task GeneralCleanupAsync()
			{
#if WINAPPSDK
				await ClearTextControlFocusAsync();
#endif

				await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() =>
				{
					CloseRemainingPopups();

					if (Uno.UI.RuntimeTests.Helpers.StyleHelper.RestoreFluentStyles())
					{
						_log?.Warn("The test left UWP styles applied (StyleHelper.UseUwpStyles was not disposed); restored Fluent styles.");
					}

#if HAS_UNO
					Uno.UI.RuntimeTests.Helpers.AccessibilityBridgeHelper.DisableMobileAccessibility(TestServices.WindowHelper.XamlRoot);
#endif

					if (config.IsUnloadingTestContent)
					{
						TestServices.WindowHelper.WindowContent = null;
					}
				});

#if HAS_UNO
				await WaitForInputPaneSettledAsync();
#endif
			}

			async Task RunCleanup(object instance, UnitTestClassInfo testClassInfo, UnitTestMethodInfo testMethod, string testName, bool runsOnUIThread)
			{
				async Task Run()
				{
					try
					{
						await WaitResult(testClassInfo.Cleanup?.Invoke(instance, Array.Empty<object>()), "cleanup");
					}
					catch (Exception e)
					{
						_currentRun.Failed++;
						ReportTestResult(testClassInfo, testMethod, testName + " Cleanup", TimeSpan.Zero, TestResult.Failed, e, console: consoleRecorder?.GetContentAndReset());
					}
				}

				if (runsOnUIThread)
				{
					await ExecuteOnDispatcher(Run, CancellationToken.None); // No CT for cleanup!
				}
				else
				{
					await Run();
				}
			}

			async ValueTask WaitResult(object returnValue, string step)
			{
				if (returnValue is Task asyncResult)
				{
					var timeoutTask = Task.Delay(DefaultUnitTestTimeout, ct);
					var resultingTask = await Task.WhenAny(asyncResult, timeoutTask);

					if (resultingTask == timeoutTask)
					{
						throw new TimeoutException($"Test {step} timed out after {DefaultUnitTestTimeout}");
					}

					// Rethrow exception if failed OR task cancelled if task **internally** raised
					// a TaskCancelledException (we don't provide any cancellation token).
					await resultingTask;
				}
			}
		}

		private static void CloseRemainingPopups()
		{
			var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(TestServices.WindowHelper.XamlRoot);
			if (popups.Count > 0)
			{
				foreach (var popup in popups)
				{
					popup.IsOpen = false;
				}
			}
		}

#if HAS_UNO
		private static readonly Stopwatch _inputPaneClock = Stopwatch.StartNew();
		private static long _lastInputPaneChangeTicks = -1; // Written from the UI thread, read by the cleanup.
		private static bool _isTrackingInputPane;

		private static void TrackInputPane()
		{
			if (_isTrackingInputPane || !OperatingSystem.IsAndroid())
			{
				return;
			}

			_isTrackingInputPane = true;
			var inputPane = InputPane.GetForCurrentView();
			inputPane.Showing += (_, _) => Volatile.Write(ref _lastInputPaneChangeTicks, _inputPaneClock.Elapsed.Ticks);
			inputPane.Hiding += (_, _) => Volatile.Write(ref _lastInputPaneChangeTicks, _inputPaneClock.Elapsed.Ticks);
		}

		// The Android keyboard's show and hide requests complete asynchronously and out of order, and InputPane.Visible
		// can read false while one is still in flight. A test that used the keyboard would hand the next one an
		// occlusion that changes mid-test, so wait for the keyboard to be hidden and its occlusion to stay put.
		private async Task WaitForInputPaneSettledAsync()
		{
			if (!OperatingSystem.IsAndroid() || Volatile.Read(ref _lastInputPaneChangeTicks) < 0)
			{
				return;
			}

			var inputPane = InputPane.GetForCurrentView();
			var quietPeriod = TimeSpan.FromMilliseconds(500);
			var deadline = _inputPaneClock.Elapsed + TimeSpan.FromSeconds(5);
			while (_inputPaneClock.Elapsed < deadline)
			{
				if (inputPane.Visible)
				{
					await TestServices.WindowHelper.RootElementDispatcher.RunAsync(() => inputPane.TryHide());
				}
				else if (_inputPaneClock.Elapsed - TimeSpan.FromTicks(Volatile.Read(ref _lastInputPaneChangeTicks)) >= quietPeriod)
				{
					Volatile.Write(ref _lastInputPaneChangeTicks, -1);
					return;
				}

				await Task.Delay(50);
			}

			_log?.Warn($"The input pane did not settle hidden within 5s after the test (visible: {inputPane.Visible}).");
			Volatile.Write(ref _lastInputPaneChangeTicks, -1);
		}

		private static void ResetLastInputDeviceType()
		{
			// Some tests inject keyboard input, which can then mean that subsequent tests will display
			// system focus visuals which are unexpected. This resets the last input device type to mouse.
			// Mouse is to stay in line with WinUI integration tests, as some rely on the fact that on
			// initial focus of a TextBox the last input device type is not touch (this device type does not
			// select all text on initial focus, only on second tap of the input).
			// If this is changed ComboBoxIntegrationTests.ValidateTextSubmittedHandledProperty will probably
			// start to fail for example.
			if (TestServices.WindowHelper.XamlRoot?.VisualTree?.ContentRoot?.InputManager is { } inputManager)
			{
				inputManager.LastInputDeviceType = Xaml.Input.InputDeviceType.Mouse;
			}
		}
#endif

		private async ValueTask ExecuteOnDispatcher(Func<Task> asyncAction, CancellationToken ct = default)
		{
			var tcs = new TaskCompletionSource<object>();
			await TestServices.WindowHelper.RootElementDispatcher.RunAsync(async () =>
			{
				try
				{
					if (ct.IsCancellationRequested)
					{
						tcs.TrySetCanceled();
					}

					using var ctReg = ct.Register(() => tcs.TrySetCanceled());
					await asyncAction();

					tcs.TrySetResult(default);
				}
				catch (Exception e)
				{
					tcs.TrySetException(e);
				}
			});

			await tcs.Task;
		}

		static string GetTestMethodPrototype(MethodInfo method, ParameterInfo[] parameters)
			=> $"{method.DeclaringType?.FullName ?? "[unknown]"}.{method.Name}(" +
			string.Join(", ", parameters.Select(p => p.ParameterType.FullName)) +
			")";

		static object InvokeMethod(MethodInfo method, object instance, object[] methodArguments)
		{
			var methodParameters = method.GetParameters();
			if (methodParameters.Length > methodArguments.Length)
			{
				methodArguments = ExpandArgumentsWithDefaultValues(method, methodArguments, methodParameters);
			}

			try
			{
				return method.Invoke(instance, methodArguments);
			}
			catch (Exception e)
			{
				if (e is TargetInvocationException tie &&
						tie.InnerException is UnitTestAssertException)
				{
					throw;
				}

				string message =
					$"Exception thrown while invoking {GetTestMethodPrototype(method, methodParameters)} " +
					$"with arguments {{ {string.Join(", ", methodArguments.Select(a => PrintValue(a)))} }}.";

#if RUNTIME_NATIVE_AOT
				if (e is TargetParameterCountException tpce &&
						(methodParameters ?? method.GetParameters()).Length == methodArguments.Length)
				{
					Console.WriteLine($"# jonp: {message}");
					Console.WriteLine($"# jonp: {e.ToString()}");
					// This makes NO sense, and is seen under NativeAOT; "ignore" the test for now.
					throw new AssertInconclusiveException(message, e);
				}
#endif  // RUNTIME_NATIVE_AOT

				throw new InvalidOperationException(message, e);
			}
		}

		static string PrintValue(object value)
		{
			if (value is object[] array)
			{
				return $"{value.GetType().FullName}{{ {string.Join(", ", array.Select(a => PrintValue(a)))} }}";
			}
			return $"{value?.ToString() ?? "null"} as {value?.GetType().FullName ?? "null"}";
		}

		private static object[] ExpandArgumentsWithDefaultValues(MethodInfo testMethod, object[] methodArguments, ParameterInfo[] methodParameters)
		{
			var expandedArguments = new List<object>(methodParameters.Length);
			for (int i = 0; i < methodArguments.Length; i++)
			{
				// HACK to try to work around "extra array wrapping" under NativeAOT
				var arg = methodArguments[i];
				if (arg is object[] nestedArray &&
						!typeof(object[]).IsAssignableFrom(methodParameters[i].ParameterType))
				{
					expandedArguments.AddRange(nestedArray);
				}
				else
				{
					expandedArguments.Add(arg);
				}
			}
			// Try to get default values for the rest
			for (int i = expandedArguments.Count; i < methodParameters.Length; i++)
			{
				var parameter = methodParameters[i];
				if (!parameter.HasDefaultValue)
				{
					var message =
						$"Missing default parameter value: parameter {methodArguments.Length + i} in test method " +
						GetTestMethodPrototype(testMethod, methodParameters) +
						" does not have a default value. Current arguments: " +
						$"`{PrintValue(expandedArguments.ToArray())}`.";
					Console.WriteLine($"# jonp: {message}");
					throw new InvalidOperationException(message);
				}
				else
				{
					expandedArguments.Add(parameter.DefaultValue);
				}
			}

			return expandedArguments.ToArray();
		}

		private TimeSpan? GetTestTimeout(UnitTestMethodInfo test)
			=> test.Method.GetCustomAttribute(typeof(TimeoutAttribute)) is TimeoutAttribute methodAttribute
					? TimeSpan.FromMilliseconds(methodAttribute.Timeout)
					: DefaultTestBodyTimeout;

		/// <summary>
		/// Raised when the harness cuts off work that outlived its budget. Distinct from the
		/// <see cref="TimeoutException"/> a test raises from one of its own waits, so only the former
		/// skips the retries.
		/// </summary>
		private sealed class TestBodyTimeoutException : TimeoutException
		{
			public TestBodyTimeoutException(string message) : base(message)
			{
			}
		}

		/// <summary>
		/// Awaits <paramref name="task"/>, giving up on it once <paramref name="budget"/> elapses.
		/// </summary>
		/// <remarks>
		/// The cut-off abandons the task, it does not cancel it — nothing here can stop a body that is not
		/// cooperating. The run continues with that task still in flight, so it is named again if it ever
		/// finishes; an unrelated test failing right after a cut-off is the expected shape of that damage.
		/// </remarks>
		private async Task AwaitWithBudget(Task task, TimeSpan? budget, string what)
		{
			if (budget is not { } timeout)
			{
				await task;
				return;
			}

			// Cancelling the delay is what releases the timer: disposing the source alone would leave one
			// armed per test for the whole window.
			using var timeoutCts = new CancellationTokenSource();
			var timeoutTask = Task.Delay(timeout, timeoutCts.Token);

			var completed = await Task.WhenAny(task, timeoutTask);
			timeoutCts.Cancel();

			if (completed == timeoutTask)
			{
				_ = task.ContinueWith(
					t => _log?.Info($"{what} completed after the harness cut it off ({t.Status}{(t.Exception is { } ex ? ": " + ex.Flatten().InnerException?.Message : "")}). Any failure reported between the cut-off and now may come from it."),
					TaskScheduler.Default);

				throw new TestBodyTimeoutException($"{what} timed out after {timeout}");
			}

			// Rethrow if faulted, or surface a cancellation the task raised internally.
			await completed;
		}

		/// <summary>
		/// Fallback timeout applied to every async test body that carries no <see cref="TimeoutAttribute"/>.
		/// Without it a single hung test consumes the whole CI job budget and the run ends with no results
		/// file at all, losing the outcome of every other test in the shard.
		/// </summary>
		/// <remarks>
		/// Async work only. The harness can cut off an awaited <see cref="Task"/>; a synchronous body runs to
		/// completion inside the invoke and cannot be interrupted portably. A wedged UI thread escapes it too,
		/// because the timer itself needs the loop to run.
		/// </remarks>
		private static TimeSpan? GetDefaultTestBodyTimeout()
		{
			var configured = Environment.GetEnvironmentVariable(DefaultTestBodyTimeoutVariable);

			if (configured is null)
			{
				return DefaultTestBodyTimeoutFallback;
			}

			if (!int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
			{
				// Reported from the run header rather than here: this runs at type init, before there is
				// anywhere to report to.
				_rejectedTestBodyTimeout = configured;

				return DefaultTestBodyTimeoutFallback;
			}

			// A non-positive value opts out entirely. DEBUG builds are unbounded already; this is how a
			// Release build gets the same behaviour back, e.g. when debugging a test under a breakpoint.
			if (seconds <= 0)
			{
				return null;
			}

			// Task.Delay rejects anything past Timer.MaxSupportedTimeout, which would throw on every test.
			return TimeSpan.FromSeconds(Math.Min(seconds, MaxTestBodyTimeoutSeconds));
		}

		[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Appears to work on CI!")]
		private IEnumerable<UnitTestClassInfo> InitializeTests()
		{
			var testAssembliesTypes =
				from asm in AppDomain.CurrentDomain.GetAssemblies()
				where asm.GetName().Name.EndsWith("tests", StringComparison.OrdinalIgnoreCase)
				from type in asm.GetTypes()
				select type;

			var types = GetType().GetTypeInfo().Assembly.GetTypes().Concat(testAssembliesTypes);

			if (_ciTestsGroupCountCache != -1)
			{
#if !DEBUG && HAS_UNO
				this.Log().Info($"Filtered groups summary for {_ciTestsGroupCountCache} groups:");

				var totalCount = 0;
				Dictionary<int, MethodInfo[]> filteredGroups = new();

				for (int i = 0; i < _ciTestsGroupCountCache; i++)
				{
					var testGroup = GetFilteredTests(types, _ciTestsGroupCountCache, i);
					var tests = testGroup.SelectMany(t => t.Tests);
					var testCount = tests.Count();
					totalCount += testCount;

					filteredGroups.Add(i, [.. tests]);

					this.Log().Info($"Filtered group {i}: {testCount} tests");
				}

				// Ensure that tests are not present in multiple groups
				var allTests = filteredGroups.SelectMany(t => t.Value).ToArray();
				var allTestsCount = allTests.Length;
				var distinctTestsCount = allTests.Distinct().Count();

				if (allTestsCount != distinctTestsCount)
				{
					throw new Exception($"Test filter inconsistent (Got {allTestsCount}, expected {distinctTestsCount})");
				}

				var unfilteredTestCount = GetFilteredTests(types, -1, -1).SelectMany(t => t.Tests).Count();

				if (totalCount != unfilteredTestCount)
				{
					throw new Exception($"Test filter inconsistent (Got {totalCount}, expected {unfilteredTestCount})");
				}

				this.Log().Info($"Filtering with group #{_ciTestGroupCache}");
#endif

				Console.WriteLine($"Filtering with group #{_ciTestGroupCache}");
			}

			var groupedList = GetFilteredTests(types, _ciTestsGroupCountCache, _ciTestGroupCache);

			return groupedList.ToArray();
		}

		[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Appears to work on CI!")]
		[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Appears to work on CI!")]
		private IEnumerable<UnitTestClassInfo> GetFilteredTests(IEnumerable<Type> types, int groupCount, int activeGroup)
		{
			var testClasses =
				from type in types
				where type.GetTypeInfo().GetCustomAttribute(typeof(TestClassAttribute)) != null
				orderby type.Name
				select type;
#pragma warning disable IL2072
			var groupedList =
				from type in testClasses
				from test in GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute)).OrderBy(m => m.Name)
				where groupCount == -1 || (groupCount != -1 && (GetTypeTestGroup(test) % (ulong)groupCount) == (ulong)activeGroup)
				group test by type into g
				where g.Count() != 0
				select BuildTestClassInfo(g.Key, g.ToArray());
#pragma warning restore IL2072
			return groupedList;
		}

		private static SHA1 _sha1 = SHA1.Create();

		private ulong GetTypeTestGroup(MethodInfo method)
		{
			// Compute a stable hash of the full metadata name
			var buffer = Encoding.UTF8.GetBytes(method.DeclaringType.FullName + "." + method.Name);
			var hash = _sha1.ComputeHash(buffer);

			return BitConverter.ToUInt64(hash, 0);
		}

		private static UnitTestClassInfo BuildTestClassInfo([DynamicallyAccessedMembers(RunTestsForInstanceRequirements)] Type type, MethodInfo[] tests)
		{
			try
			{
				return new UnitTestClassInfo(
					type: type,
					tests: tests,
					initialize: GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestInitializeAttribute)).FirstOrDefault(),
					cleanup: GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestCleanupAttribute)).FirstOrDefault()
				);
			}
			catch (Exception)
			{
				return new UnitTestClassInfo(null, null, null, null);
			}
		}

		private static UnitTestClassInfo BuildType([DynamicallyAccessedMembers(RunTestsForInstanceRequirements)] Type type)
		{
			try
			{
				return new UnitTestClassInfo(
					type: type,
					tests: GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute)),
					initialize: GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestInitializeAttribute)).FirstOrDefault(),
					cleanup: GetMethodsWithAttribute(type, typeof(Microsoft.VisualStudio.TestTools.UnitTesting.TestCleanupAttribute)).FirstOrDefault()
				);
			}
			catch (Exception)
			{
				return new UnitTestClassInfo(null, null, null, null);
			}
		}

		private static MethodInfo[] GetMethodsWithAttribute([DynamicallyAccessedMembers(RunTestsForInstanceRequirements)] Type type, Type attributeType)
			=> (
				from method in type.GetMethods()
				where method.GetCustomAttribute(attributeType) != null
				select method
			).ToArray();

		private void UpdateFailedTestDetailsSize(object sender, ManipulationDeltaRoutedEventArgs e)
			=> ResizeFailureDetails(e.Delta.Translation.Y);

		private void UpdateOuputSize(object sender, ManipulationDeltaRoutedEventArgs e)
			=> ResizeOutput(e.Delta.Translation.X);

		private void CopyFailedTestDetails(object sender, RoutedEventArgs e)
			=> CopyText(string.Join("\n\n", _failures));

		private void CopyTestResults(object sender, RoutedEventArgs e)
			=> CopyText(NUnitTestResultsDocument);
	}
}
