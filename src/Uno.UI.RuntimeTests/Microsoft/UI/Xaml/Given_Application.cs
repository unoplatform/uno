using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
#if HAS_UNO
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Private.Infrastructure;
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
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		[DataRow(DispatcherShutdownMode.OnLastWindowClose)]
		[DataRow(DispatcherShutdownMode.OnExplicitShutdown)]
		public async Task When_Exit_Then_Windows_Close(DispatcherShutdownMode mode)
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var closed = new Window();
			var kept = new Window();
			var keepOpen = true;
			var events = new List<string>();
			closed.AppWindow.Closing += (s, e) => events.Add("closed: AppWindow.Closing");
			closed.Closed += (s, e) => events.Add("closed: Window.Closed");
			kept.AppWindow.Closing += (s, e) => events.Add("kept: AppWindow.Closing");
			kept.Closed += (s, e) =>
			{
				e.Handled = keepOpen;
				events.Add("kept: Window.Closed");
			};

			try
			{
				await Activate(closed);
				await Activate(kept);
				app.DispatcherShutdownMode = mode;

				var quits = app.CloseWindowsForExit([closed, kept]);

				CollectionAssert.AreEqual(new[] { "closed: Window.Closed", "kept: Window.Closed" }, events);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(closed));
				Assert.IsTrue(ApplicationHelper.Windows.Contains(kept), "A handled Window.Closed keeps its window open.");

				// The test window is still open, so only OnExplicitShutdown quits.
				Assert.AreEqual(mode == DispatcherShutdownMode.OnExplicitShutdown, quits);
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
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		public async Task When_Exit_And_Closed_Handler_Throws_Then_Reported_And_Other_Windows_Close()
		{
			var app = Application.Current;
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

			app.UnhandledException += OnUnhandledException;
			try
			{
				await Activate(failing);
				await Activate(other);

				app.CloseWindowsForExit([failing, other]);

				Assert.AreSame(error, reported);
				Assert.IsTrue(otherClosed);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(other));
			}
			finally
			{
				app.UnhandledException -= OnUnhandledException;
				fail = false;
				failing.Close();
				other.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		public async Task When_Closed_Handler_Calls_Exit_During_Exit_Then_It_Has_No_Further_Effect()
		{
			var app = Application.Current;
			var first = new Window();
			var second = new Window();
			var secondClosedDuringFirstHandler = false;
			var secondClosed = false;
			first.Closed += (s, e) =>
			{
				// Closing every window here, the test window included, would end the test run.
				app.Exit();
				secondClosedDuringFirstHandler = secondClosed;
			};
			second.Closed += (s, e) => secondClosed = true;

			try
			{
				await Activate(first);
				await Activate(second);

				var quits = app.CloseWindowsForExit([first, second]);

				Assert.IsFalse(secondClosedDuringFirstHandler, "The nested Exit() closed the windows.");
				Assert.IsTrue(secondClosed);
				Assert.IsFalse(ApplicationHelper.Windows.Contains(first));
				Assert.IsFalse(ApplicationHelper.Windows.Contains(second));
				Assert.AreEqual(app.DispatcherShutdownMode == DispatcherShutdownMode.OnExplicitShutdown, quits);
			}
			finally
			{
				first.Close();
				second.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		public async Task When_Closed_Handler_Waits_For_Exit_From_Background_Thread_During_Exit_Then_It_Has_No_Further_Effect()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var openWindows = ApplicationHelper.Windows.ToArray();
			var reclosed = 0;
			void KeepOpen(object sender, WindowEventArgs e)
			{
				// An Exit() running after the test's own would close every window.
				e.Handled = true;
				reclosed++;
			}

			var window = new Window();
			var keepOpen = true;
			var closedCount = 0;
			window.Closed += (s, e) =>
			{
				closedCount++;
				e.Handled = keepOpen;
				if (keepOpen)
				{
					Task.Run(app.Exit).Wait();
				}
			};

			foreach (var openWindow in openWindows)
			{
				openWindow.Closed += KeepOpen;
			}

			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				app.CloseWindowsForExit([window]);
				await WaitForQueuedWork();

				Assert.AreEqual(1, closedCount, "The background Exit() closed the windows again.");
				Assert.AreEqual(0, reclosed);
				Assert.IsTrue(ApplicationHelper.Windows.Contains(window), "A handled Window.Closed keeps its window open.");
			}
			finally
			{
				keepOpen = false;
				window.Close();

				// Lets an Exit() still queued run while the test windows stay open.
				await WaitForQueuedWork();
				foreach (var openWindow in openWindows)
				{
					openWindow.Closed -= KeepOpen;
				}

				app.DispatcherShutdownMode = initialMode;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		public async Task When_Exit_Called_Twice_From_Background_Thread_Then_Windows_Close_Once()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var openWindows = ApplicationHelper.Windows.ToArray();
			var testWindowsClosed = 0;
			void KeepOpen(object sender, WindowEventArgs e)
			{
				// Exit() closes every window: handling Closed keeps the test windows open, and with them the app.
				e.Handled = true;
				testWindowsClosed++;
			}

			var window = new Window();
			var keepOpen = true;
			var closedCount = 0;
			window.Closed += (s, e) =>
			{
				closedCount++;
				e.Handled = keepOpen;
			};

			foreach (var openWindow in openWindows)
			{
				openWindow.Closed += KeepOpen;
			}

			try
			{
				await Activate(window);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				// The UI thread is blocked until both calls return, so neither has closed the windows yet.
				Task.Run(() =>
				{
					app.Exit();
					app.Exit();
				}).Wait();
				await WaitForQueuedWork();

				Assert.AreEqual(1, closedCount, "Each background Exit() closed the windows.");
				Assert.AreEqual(openWindows.Length, testWindowsClosed);
				Assert.IsTrue(ApplicationHelper.Windows.Contains(window), "A handled Window.Closed keeps its window open.");
			}
			finally
			{
				keepOpen = false;
				window.Close();

				// Lets an Exit() still queued run while the test windows stay open.
				await WaitForQueuedWork();
				foreach (var openWindow in openWindows)
				{
					openWindow.Closed -= KeepOpen;
				}

				app.DispatcherShutdownMode = initialMode;
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
		public async Task When_Closed_Handler_Calls_Exit_And_Keeps_Its_Window_Open_Then_App_Keeps_Running()
		{
			var app = Application.Current;
			var initialMode = app.DispatcherShutdownMode;
			var openWindows = ApplicationHelper.Windows.ToArray();
			var window = new Window();
			var keepOpen = true;
			window.Closed += (s, e) =>
			{
				if (keepOpen)
				{
					app.Exit();
					e.Handled = true;
				}
			};
			var other = new Window();
			var otherClosed = false;
			other.Closed += (s, e) => otherClosed = true;

			var exiting = 0;
			void OnExiting(object sender, object e) => exiting++;

			// Each test window closes from the previous one's Closed handler, which then keeps it open: while the
			// window's handler calls Exit(), they are all closing, so that window alone decides whether the app quits.
			void CloseFrom(int index)
			{
				if (index == openWindows.Length)
				{
					window.Close();
					return;
				}

				var openWindow = openWindows[index];
				void KeepOpen(object sender, WindowEventArgs e)
				{
					openWindow.Closed -= KeepOpen;
					e.Handled = true;
					CloseFrom(index + 1);
				}

				openWindow.Closed += KeepOpen;
				openWindow.Close();
			}

			global::Windows.ApplicationModel.Core.CoreApplication.Exiting += OnExiting;
			try
			{
				await Activate(window);
				await Activate(other);
				app.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

				CloseFrom(0);

				Assert.IsTrue(otherClosed, "Exit() did not close the other windows.");
				Assert.IsFalse(ApplicationHelper.Windows.Contains(other));
				Assert.IsTrue(ApplicationHelper.Windows.Contains(window), "A handled Window.Closed keeps its window open.");
				CollectionAssert.IsSubsetOf(openWindows, ApplicationHelper.Windows.ToArray());
				Assert.AreEqual(0, exiting, "CoreApplication.Exiting was raised, while windows stayed open.");
			}
			finally
			{
				global::Windows.ApplicationModel.Core.CoreApplication.Exiting -= OnExiting;
				app.DispatcherShutdownMode = initialMode;
				keepOpen = false;
				window.Close();
				other.Close();
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26078")]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaWayland | RuntimeTestPlatforms.SkiaMacOS)]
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

			var exiting = 0;
			void OnExiting(object sender, object e) => exiting++;

			var window = new Window();
			var windowClosed = false;
			window.Closed += (s, e) => windowClosed = true;

			// Exit() closes every window: handling Closed keeps the test windows open, and with them the app.
			foreach (var openWindow in openWindows)
			{
				openWindow.Closed += KeepOpen;
			}

			global::Windows.ApplicationModel.Core.CoreApplication.Exiting += OnExiting;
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
				Assert.AreEqual(0, exiting, "CoreApplication.Exiting was raised, while windows stayed open.");
			}
			finally
			{
				global::Windows.ApplicationModel.Core.CoreApplication.Exiting -= OnExiting;
				foreach (var openWindow in openWindows)
				{
					openWindow.Closed -= KeepOpen;
				}

				app.DispatcherShutdownMode = initialMode;
				window.Close();
			}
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
