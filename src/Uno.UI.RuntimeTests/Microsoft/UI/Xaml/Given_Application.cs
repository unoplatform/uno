using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
#if HAS_UNO
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Private.Infrastructure;
using Uno.Disposables;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	public class Given_Application
	{
		[TestMethod]
		public void When_Application_Is_Started_DispatcherShutdownMode_Defaults_To_OnLastWindowClose()
		{
#if __SKIA__
			if (Application.Current.Host is null)
			{
				Assert.Inconclusive("Skia Islands use explicit shutdown semantics and are covered by other tests.");
			}
#endif

			Assert.AreEqual(DispatcherShutdownMode.OnLastWindowClose, Application.Current.DispatcherShutdownMode);
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		[DataRow(DispatcherShutdownMode.OnLastWindowClose, false)]
		[DataRow(DispatcherShutdownMode.OnLastWindowClose, true)]
		[DataRow(DispatcherShutdownMode.OnExplicitShutdown, true)]
		public async Task When_Exit_Then_Windows_Close_And_App_Quits(DispatcherShutdownMode mode, bool keepOpen)
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var closed = new Window();
			var kept = new Window();
			var events = new List<string>();
			closed.AppWindow.Closing += (s, e) => events.Add("closed: AppWindow.Closing");
			closed.Closed += (s, e) => events.Add("closed: Window.Closed");
			kept.AppWindow.Closing += (s, e) => events.Add("kept: AppWindow.Closing");
			kept.Closed += (s, e) =>
			{
				e.Handled = keepOpen;
				events.Add("kept: Window.Closed");
			};

			using var exitScope = ScopeExit(app, [closed, kept], () => events.Add("quit"));
			try
			{
				await Activate(closed);
				await Activate(kept);
				app.DispatcherShutdownMode = mode;

				app.Exit();

				var expected = new List<string> { "closed: Window.Closed", "kept: Window.Closed" };
				if (!keepOpen || mode == DispatcherShutdownMode.OnExplicitShutdown)
				{
					expected.Add("quit");
				}

				CollectionAssert.AreEqual(expected, events, string.Join(" > ", events));
				Assert.IsFalse(ApplicationHelper.Windows.Contains(closed));
				Assert.AreEqual(keepOpen, ApplicationHelper.Windows.Contains(kept), "Only a handled Window.Closed keeps its window open.");
			}
			finally
			{
				app.DispatcherShutdownMode = initialMode;
				keepOpen = false;
				closed.Close();
				kept.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		public async Task When_Exit_And_Closed_Handler_Throws_Then_Reported_And_App_Quits()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var failing = new Window();
			var other = new Window();
			var error = new InvalidOperationException("Window.Closed handler failure");
			var fail = true;
			failing.Closed += (s, e) =>
			{
				if (fail)
				{
					throw error;
				}
			};
			var otherClosed = false;
			other.Closed += (s, e) => otherClosed = true;
			Exception reported = null;
			void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
			{
				if (e.Exception == error)
				{
					reported = e.Exception;
					e.Handled = true;
				}
			}

			var quits = 0;
			using var exitScope = ScopeExit(app, [failing, other], () => quits++);
			app.UnhandledException += OnUnhandledException;
			try
			{
				await Activate(failing);
				await Activate(other);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				app.Exit();

				Assert.AreSame(error, reported);
				Assert.IsTrue(otherClosed);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(other));
				Assert.AreEqual(1, quits, "The window whose Window.Closed handler threw kept the app running.");
			}
			finally
			{
				app.UnhandledException -= OnUnhandledException;
				app.DispatcherShutdownMode = initialMode;
				fail = false;
				failing.Close();
				other.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		public async Task When_Closed_Handler_Calls_Exit_During_Exit_Then_It_Has_No_Further_Effect()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var first = new Window();
			var second = new Window();
			var secondClosedDuringFirstHandler = false;
			var secondClosed = false;
			first.Closed += (s, e) =>
			{
				app.Exit();
				secondClosedDuringFirstHandler = secondClosed;
			};
			second.Closed += (s, e) => secondClosed = true;

			var quits = 0;
			using var exitScope = ScopeExit(app, [first, second], () => quits++);
			try
			{
				await Activate(first);
				await Activate(second);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				app.Exit();

				Assert.IsFalse(secondClosedDuringFirstHandler, "The nested Exit() closed the windows.");
				Assert.IsTrue(secondClosed);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(first));
				Assert.IsFalse(ApplicationHelper.Windows.Contains(second));
				Assert.AreEqual(1, quits, "The nested Exit() quit the app again.");
			}
			finally
			{
				app.DispatcherShutdownMode = initialMode;
				first.Close();
				second.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		public async Task When_Closed_Handler_Waits_For_Exit_From_Background_Thread_During_Exit_Then_It_Has_No_Further_Effect()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var window = new Window();
			var keepOpen = true;
			var closedCount = 0;
			var backgroundExitReturned = false;
			window.Closed += (s, e) =>
			{
				closedCount++;
				e.Handled = keepOpen;
				if (keepOpen)
				{
					backgroundExitReturned = Task.Run(app.Exit).Wait(BackgroundExitTimeout);
				}
			};

			var quits = 0;
			using var exitScope = ScopeExit(app, [window], () => quits++);
			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				app.Exit();
				await WaitForQueuedWork();

				Assert.IsTrue(backgroundExitReturned, "The background Exit() waited for the UI thread.");
				Assert.AreEqual(1, closedCount, "The background Exit() closed the windows again.");
				Assert.IsTrue(ApplicationHelper.Windows.Contains(window), "A handled Window.Closed keeps its window open.");
				Assert.AreEqual(0, quits, "The app quit, while a window stayed open.");
			}
			finally
			{
				keepOpen = false;
				window.Close();

				// Lets an Exit() still queued run while it is limited to the test window.
				await WaitForQueuedWork();
				app.DispatcherShutdownMode = initialMode;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		public async Task When_Exit_Called_Twice_From_Background_Thread_Then_Windows_Close_Once()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var window = new Window();
			var keepOpen = true;
			var closedCount = 0;
			window.Closed += (s, e) =>
			{
				closedCount++;
				e.Handled = keepOpen;
			};

			var quits = 0;
			using var exitScope = ScopeExit(app, [window], () => quits++);
			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				// The UI thread is blocked until both calls return, so neither has closed the windows yet.
				var returned = Task.Run(() =>
				{
					app.Exit();
					app.Exit();
				}).Wait(BackgroundExitTimeout);
				await WaitForQueuedWork();

				Assert.IsTrue(returned, "The background Exit() waited for the UI thread.");
				Assert.AreEqual(1, closedCount, "Each background Exit() closed the windows.");
				Assert.IsTrue(ApplicationHelper.Windows.Contains(window), "A handled Window.Closed keeps its window open.");
				Assert.AreEqual(0, quits, "The app quit, while a window stayed open.");
			}
			finally
			{
				keepOpen = false;
				window.Close();

				// Lets an Exit() still queued run while it is limited to the test window.
				await WaitForQueuedWork();
				app.DispatcherShutdownMode = initialMode;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		[DataRow(DispatcherShutdownMode.OnLastWindowClose, false)]
		[DataRow(DispatcherShutdownMode.OnLastWindowClose, true)]
		[DataRow(DispatcherShutdownMode.OnExplicitShutdown, true)]
		public async Task When_Closed_Handler_Calls_Exit_Then_App_Quits_Once_Its_Window_Is_Done_Closing(DispatcherShutdownMode mode, bool keepOpen)
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var events = new List<string>();
			var window = new Window();
			var callExit = true;
			window.Closed += (s, e) =>
			{
				if (callExit)
				{
					app.Exit();
					e.Handled = keepOpen;
					events.Add("window: Exit() returned");
				}
			};
			var other = new Window();
			other.Closed += (s, e) => events.Add("other: Window.Closed");

			using var exitScope = ScopeExit(app, [window, other], () => events.Add("quit"));
			try
			{
				await Activate(window);
				await Activate(other);
				app.DispatcherShutdownMode = mode;

				window.Close();

				var expected = new List<string> { "other: Window.Closed", "window: Exit() returned" };
				if (!keepOpen || mode == DispatcherShutdownMode.OnExplicitShutdown)
				{
					expected.Add("quit");
				}

				CollectionAssert.AreEqual(expected, events, string.Join(" > ", events));
				Assert.IsFalse(ApplicationHelper.Windows.Contains(other));
				Assert.AreEqual(keepOpen, ApplicationHelper.Windows.Contains(window), "Only a handled Window.Closed keeps its window open.");
			}
			finally
			{
				app.DispatcherShutdownMode = initialMode;
				callExit = false;
				window.Close();
				other.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		public async Task When_Closed_Handler_Calls_Exit_And_Throws_Then_App_Quits_After_The_Exception()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var window = new Window();
			var error = new InvalidOperationException("Window.Closed handler failure");
			var fail = true;
			window.Closed += (s, e) =>
			{
				if (fail)
				{
					app.Exit();
					throw error;
				}
			};

			var quits = 0;
			using var exitScope = ScopeExit(app, [window], () => quits++);
			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				Exception thrown = null;
				var quitsWhenThrown = -1;
				try
				{
					window.Close();
				}
				catch (Exception e)
				{
					thrown = e;
					quitsWhenThrown = quits;
				}

				await WaitForQueuedWork();

				Assert.AreSame(error, thrown);
				Assert.AreEqual(0, quitsWhenThrown, "The app quit while the Window.Closed exception propagated.");
				Assert.AreEqual(1, quits, "The window whose Window.Closed handler threw kept the app running.");
			}
			finally
			{
				app.DispatcherShutdownMode = initialMode;
				fail = false;
				window.Close();
				await WaitForQueuedWork();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.MacOS)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Exit_And_Open_Windows_Handle_Closed_Then_App_Keeps_Running(bool fromBackgroundThread)
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var openWindows = ApplicationHelper.Windows.ToArray();
			var keptOpen = new List<Window>();
			void KeepOpen(object sender, WindowEventArgs e)
			{
				e.Handled = true;
				keptOpen.Add((Window)sender);
			}

			var window = new Window();
			var windowClosed = false;
			window.Closed += (s, e) => windowClosed = true;

			// Exit() closes every window: handling Closed keeps the test windows open, and with them the app.
			foreach (var openWindow in openWindows)
			{
				openWindow.Closed += KeepOpen;
			}

			var quits = 0;
			using var exitScope = ScopeExit(app, windows: null, () => quits++);
			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				if (fromBackgroundThread)
				{
					await Task.Run(app.Exit);
				}
				else
				{
					app.Exit();
				}

				await TestServices.WindowHelper.WaitFor(() => windowClosed);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(window));
				CollectionAssert.AreEquivalent(openWindows, keptOpen);
				CollectionAssert.IsSubsetOf(openWindows, ApplicationHelper.Windows.ToArray());
				Assert.AreEqual(0, quits, "The app quit, while windows stayed open.");
			}
			finally
			{
				foreach (var openWindow in openWindows)
				{
					openWindow.Closed -= KeepOpen;
				}

				app.DispatcherShutdownMode = initialMode;
				window.Close();
			}
		}

		private static readonly TimeSpan BackgroundExitTimeout = TimeSpan.FromSeconds(10);

		// Runtime tests run inside the app: Exit() closes only the given windows (every window when null), and records
		// its quit instead of ending the test run.
		private static IDisposable ScopeExit(Application app, IList<Window> windows, Action quit)
		{
			app.ExitWindowsForTesting = windows;
			app.ExitQuitForTesting = quit;
			return Disposable.Create(() =>
			{
				app.ExitWindowsForTesting = null;
				app.ExitQuitForTesting = null;
			});
		}

		private static async Task Activate(Window window)
		{
			var activated = false;
			window.Activated += (s, e) => activated = true;
			window.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
		}

		private static Task WaitForQueuedWork()
		{
			// Same priority as the work already queued on the UI thread, so it runs after it.
			var done = new TaskCompletionSource();
			Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => done.TrySetResult());
			return done.Task;
		}
#endif
	}
}
