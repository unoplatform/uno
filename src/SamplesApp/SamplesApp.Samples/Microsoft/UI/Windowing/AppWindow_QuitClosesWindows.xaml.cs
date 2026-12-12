#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SamplesApp;
using Uno.UI.Samples.Controls;

#if HAS_UNO
using Uno.UI.Xaml.Controls;
#endif

namespace UITests.Microsoft_UI_Windowing;

[Sample(
	"Windowing",
	IsManualTest = true,
	IgnoreInSnapshotTests = true,
	Description =
		"macOS: quit the app with Cmd+Q, the application menu's Quit or the Dock's Quit. " +
		"Each window the user can see raises AppWindow.Closing, front to back, then Window.Closed; a cancelled Closing cancels the quit and leaves the remaining windows open. " +
		"Once they are closed the app exits, whatever the shutdown mode: OnExplicitShutdown only keeps it running after its last window is closed, and a later Quit still ends it. " +
		"Quit is refused while a file picker or a sheet is open. A logout, restart or shutdown ends the app without AppWindow.Closing or Window.Closed. " +
		"On Windows, macOS and Linux (X11 and Wayland), Application.Current.Exit() closes every window as WinUI does, raising Window.Closed but not AppWindow.Closing, then exits. " +
		"A handled Window.Closed keeps its window open: with OnLastWindowClose the app keeps running, with OnExplicitShutdown it exits anyway. " +
		"A Window.Closed handler that throws does not keep the app running. CoreApplication.Exiting is raised after the windows close, only when Exit() ends the app. " +
		"Run the app from a terminal: the events are also written to the console, which outlives the windows.")]
public sealed partial class AppWindow_QuitClosesWindows : Page
{
	private static AppWindow_QuitClosesWindows? _current;
	private static int _secondaryWindowCount;
#if HAS_UNO
	private static bool _isExitingLogged;
#endif

	private readonly DispatcherShutdownMode _initialShutdownMode = Application.Current.DispatcherShutdownMode;
	private Window? _mainWindow;
	private bool _mainWindowClosed;

	public AppWindow_QuitClosesWindows()
	{
		this.InitializeComponent();

		_current = this;
		Loaded += OnLoaded;
		Unloaded += OnUnloaded;

#if HAS_UNO
		// Raised after the windows close, so it outlives the page.
		if (!_isExitingLogged)
		{
			_isExitingLogged = true;
			Windows.ApplicationModel.Core.CoreApplication.Exiting += (_, _) => Log("CoreApplication.Exiting");
		}
#endif

		if (!SupportsMultipleWindows)
		{
			OpenSecondaryWindowButton.IsEnabled = false;
			OpenCancellingSecondaryWindowButton.IsEnabled = false;
			OpenHandlingSecondaryWindowButton.IsEnabled = false;
		}

		UpdateCurrentMode();
	}

	private static bool SupportsMultipleWindows =>
#if HAS_UNO
		NativeWindowFactory.SupportsMultipleWindows;
#else
		true;
#endif

	// Hooked while the page is shown, so leaving it leaves the main window as it was; Closed is raised before Unloaded.
	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		_current = this;
		if (_mainWindow is null && App.MainWindow is { } main)
		{
			_mainWindow = main;
			main.AppWindow.Closing += OnMainWindowClosing;
			main.Closed += OnMainWindowClosed;
		}
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		if (_current == this)
		{
			_current = null;
		}

		if (_mainWindow is { } main)
		{
			main.AppWindow.Closing -= OnMainWindowClosing;
			main.Closed -= OnMainWindowClosed;
			_mainWindow = null;
		}

		// Leaving the sample restores the mode; closing its window must not, or OnExplicitShutdown would end the app.
		if (!_mainWindowClosed)
		{
			Application.Current.DispatcherShutdownMode = _initialShutdownMode;
		}
	}

	private void OnMainWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
	{
		args.Cancel = CancelMainClosingCheckBox.IsChecked == true;
		Log($"main window: AppWindow.Closing (Cancel = {args.Cancel})");

		if (ExitFromMainClosingCheckBox.IsChecked == true)
		{
			Log("main window: Application.Current.Exit() from AppWindow.Closing");
			Application.Current.Exit();
		}
	}

	private void OnMainWindowClosed(object sender, WindowEventArgs args)
	{
		args.Handled = HandleMainClosedCheckBox.IsChecked == true;
		_mainWindowClosed = !args.Handled;
		Log($"main window: Window.Closed (Handled = {args.Handled})");

		if (ExitFromMainClosedCheckBox.IsChecked == true)
		{
			Log("main window: Application.Current.Exit() from Window.Closed");
			Application.Current.Exit();
		}
	}

	private void OnSetOnLastWindowClose(object sender, RoutedEventArgs e)
	{
		Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
		UpdateCurrentMode();
	}

	private void OnSetOnExplicitShutdown(object sender, RoutedEventArgs e)
	{
		Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
		UpdateCurrentMode();
	}

	private void OnOpenSecondaryWindow(object sender, RoutedEventArgs e) => OpenSecondaryWindow(cancelClosing: false, handleClosed: false);

	private void OnOpenCancellingSecondaryWindow(object sender, RoutedEventArgs e) => OpenSecondaryWindow(cancelClosing: true, handleClosed: false);

	private void OnOpenHandlingSecondaryWindow(object sender, RoutedEventArgs e) => OpenSecondaryWindow(cancelClosing: false, handleClosed: true);

	private static void OpenSecondaryWindow(bool cancelClosing, bool handleClosed)
	{
		var name = $"secondary window {++_secondaryWindowCount}";
		var window = new Window { Title = name };
		var cancel = new CheckBox { Content = "Cancel AppWindow.Closing", IsChecked = cancelClosing };
		var handle = new CheckBox { Content = "Handle Window.Closed (keeps it open)", IsChecked = handleClosed };
		var fail = new CheckBox { Content = "Throw from Window.Closed" };
		window.Content = new StackPanel
		{
			Padding = new Thickness(16),
			Spacing = 8,
			Children = { new TextBlock { Text = name }, cancel, handle, fail },
		};
		window.AppWindow.Closing += (_, args) =>
		{
			args.Cancel = cancel.IsChecked == true;
			Log($"{name}: AppWindow.Closing (Cancel = {args.Cancel})");
		};
		window.Closed += (_, args) =>
		{
			args.Handled = handle.IsChecked == true;
			Log($"{name}: Window.Closed (Handled = {args.Handled})");
			if (fail.IsChecked == true)
			{
				throw new InvalidOperationException($"{name}: Window.Closed handler failure");
			}
		};
		window.Activate();
		Log($"{name}: opened");
	}

	private void OnExit(object sender, RoutedEventArgs e)
	{
		Log("Application.Current.Exit()");
		Application.Current.Exit();
	}

	// async void, as an event handler: everything it runs is inside the try.
	private async void OnExitFromBackgroundThread(object sender, RoutedEventArgs e)
	{
		try
		{
			Log("Application.Current.Exit() from a background thread");
			var app = Application.Current;
			await Task.Run(app.Exit);
			Log("Application.Current.Exit() returned on the background thread");
		}
		catch (Exception ex)
		{
			Log($"Application.Current.Exit() threw on the background thread: {ex.GetType().Name}: {ex.Message}");
		}
	}

	private void UpdateCurrentMode()
	{
		CurrentModeText.Text = Application.Current.DispatcherShutdownMode.ToString();
		Log($"shutdown mode: {Application.Current.DispatcherShutdownMode}");
	}

	private static void Log(string message)
	{
		var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
		Console.WriteLine($"[{nameof(AppWindow_QuitClosesWindows)}] {line}");
		if (_current is { } page)
		{
			page.LogTextBlock.Text = line + Environment.NewLine + page.LogTextBlock.Text;
		}
	}
}
