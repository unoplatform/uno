#if HAS_UNO_WINUI || WINDOWS
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using AwesomeAssertions;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Graphics;

namespace Uno.UI.RuntimeTests.Tests.Microsoft_UI_Windowing;

[TestClass]
[RunsOnUIThread]
#if !__SKIA__ && !WINDOWS
[Ignore]
#endif
public class Given_AppWindow
{
	[TestMethod]
	public async Task When_Resize()
	{
		if (OperatingSystem.IsLinux())
		{
			// Currently failing in CI #9080
			Assert.Inconclusive();
		}

		AssertSizingSupport();

		var appWindow = TestServices.WindowHelper.CurrentTestWindow.AppWindow;
		AppWindowChangedEventArgs args = null;
		void OnChanged(AppWindow s, AppWindowChangedEventArgs e)
		{
			args = e;
		}
		appWindow.Changed += OnChanged;
		var originalSize = appWindow.Size;
		try
		{
			// Smaller, as a window cannot grow taller than the screen.
			var adjustedSize = new SizeInt32() { Width = originalSize.Width - 10, Height = originalSize.Height - 10 };
			appWindow.Resize(adjustedSize);
			await TestServices.WindowHelper.WaitFor(() => args is not null);
			Assert.IsTrue(args.DidSizeChange);
			Assert.AreEqual(appWindow.Size, adjustedSize,
				$"Expected appWindow.Size {{ Width={appWindow.Size.Width}, Height={appWindow.Size.Height} }} == adjustedSize {{ Width={adjustedSize.Width}, Height={adjustedSize.Height} }}");
		}
		finally
		{
			appWindow.Resize(originalSize);
			await TestServices.WindowHelper.WaitFor(() => appWindow.Size.Equals(originalSize));
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27276")]
	public void When_Resize_And_Move_In_Browser_Then_No_Exception()
	{
		var appWindow = TestServices.WindowHelper.CurrentTestWindow.AppWindow;

		// Browsers ignore resizeTo/moveTo for a window they did not open, so this only checks the interop.
		appWindow.Resize(appWindow.Size);
		appWindow.Move(appWindow.Position);
	}

	[TestMethod]
	public async Task When_Move()
	{
		AssertPositioningSupport();

		var appWindow = TestServices.WindowHelper.CurrentTestWindow.AppWindow;
		AppWindowChangedEventArgs args = null;
		void OnChanged(AppWindow s, AppWindowChangedEventArgs e)
		{
			args = e;
		}
		appWindow.Changed += OnChanged;
		var originalPosition = appWindow.Position;
		try
		{
			var adjustedPosition = new PointInt32() { X = originalPosition.X + 10, Y = originalPosition.Y + 10 };
			appWindow.Move(adjustedPosition);
			await TestServices.WindowHelper.WaitFor(() => args is not null);
			Assert.IsTrue(args.DidPositionChange);
			Assert.AreEqual(appWindow.Position, adjustedPosition,
				$"Expected appWindow.Position {{ X={appWindow.Position.X}, Y={appWindow.Position.Y} }} == adjustedPosition {{ X={adjustedPosition.X}, Y={adjustedPosition.Y} }}");
		}
		finally
		{
			appWindow.Move(originalPosition);
			await TestServices.WindowHelper.WaitFor(() => appWindow.Position.Equals(originalPosition));
		}
	}

#if __UNO__
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25650")]
	public async Task When_Move_Down_Then_Window_Moves_Down_On_Screen()
	{
		AssertPositioningSupport();

		var window = TestServices.WindowHelper.CurrentTestWindow;
		var appWindow = window.AppWindow;
		var originalPosition = appWindow.Position;
		// Asks the platform where the window content is, so it does not just read back the value Move stored.
		var before = window.NativeWrapper!.ConvertLocalToScreen(default);
		try
		{
			// Downward, as the top of the screen can stop a window from moving up.
			appWindow.Move(new PointInt32(originalPosition.X, originalPosition.Y + 20));
			await TestServices.WindowHelper.WaitFor(() => appWindow.Position.Y != originalPosition.Y);

			var after = window.NativeWrapper!.ConvertLocalToScreen(default);
			Assert.AreEqual(before.Y + 20, after.Y, $"Window content moved from ({before.X}, {before.Y}) to ({after.X}, {after.Y}) on screen");
			Assert.AreEqual(before.X, after.X, $"Window content moved from ({before.X}, {before.Y}) to ({after.X}, {after.Y}) on screen");
		}
		finally
		{
			appWindow.Move(originalPosition);
			await TestServices.WindowHelper.WaitFor(() => appWindow.Position.Equals(originalPosition));
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25650")]
	public async Task When_Resize_Then_Top_Left_Stays()
	{
		if (OperatingSystem.IsLinux())
		{
			// Resizing is currently failing in CI #9080
			Assert.Inconclusive();
		}

		AssertPositioningSupport();

		var window = TestServices.WindowHelper.CurrentTestWindow;
		var appWindow = window.AppWindow;
		var originalSize = appWindow.Size;
		var originalPosition = appWindow.Position;
		var before = window.NativeWrapper!.ConvertLocalToScreen(default);
		try
		{
			// Smaller, as a window cannot grow taller than the screen.
			appWindow.Resize(new SizeInt32(originalSize.Width - 20, originalSize.Height - 20));
			await TestServices.WindowHelper.WaitFor(() => !appWindow.Size.Equals(originalSize));

			Assert.AreEqual(originalPosition, appWindow.Position, $"Position changed to ({appWindow.Position.X}, {appWindow.Position.Y})");
			var after = window.NativeWrapper!.ConvertLocalToScreen(default);
			Assert.AreEqual(before, after, $"Window content moved from ({before.X}, {before.Y}) to ({after.X}, {after.Y}) on screen");
		}
		finally
		{
			appWindow.Resize(originalSize);
			await TestServices.WindowHelper.WaitFor(() => appWindow.Size.Equals(originalSize));
		}
	}
#endif

	[TestMethod]
	public async Task When_Resize_Before_Activate()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		var appWindow = newWindow.AppWindow;
		// Small enough for any screen: macOS fits a window to the screen's usable area when it is first shown.
		var adjustedSize = new SizeInt32() { Width = 600, Height = 400 };
		var resized = false;
		void OnChanged(AppWindow sender, AppWindowChangedEventArgs args)
		{
			resized |= args.DidSizeChange && sender.Size.Equals(adjustedSize);
		}
		appWindow.Changed += OnChanged;
		try
		{
			appWindow.Resize(adjustedSize);
			// macOS reports sizes from asynchronous NSWindow/MTKView callbacks, so an earlier size change of the new
			// window can be raised before the one for this resize.
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => resized, timeoutMS: 5000,
				message: "AppWindow.Changed reporting the requested size"));
			Assert.AreEqual(adjustedSize, appWindow.Size);

			await ActivateAndWaitForBounds(newWindow, () =>
			{
				Assert.AreEqual(adjustedSize, appWindow.Size,
					$"Expected appWindow.Size {{ Width={appWindow.Size.Width}, Height={appWindow.Size.Height} }} == adjustedSize {{ Width={adjustedSize.Width}, Height={adjustedSize.Height} }}");
				Assert.AreEqual(OverlappedPresenterState.Restored, ((OverlappedPresenter)appWindow.Presenter).State);
			});
		}
		finally
		{
			appWindow.Changed -= OnChanged;
			newWindow.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27130")]
	public async Task When_Resize_Before_Activate_After_First_Frame()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		var appWindow = newWindow.AppWindow;
		try
		{
			// Keep the UI thread busy so a render thread can draw the hidden window at its initial size before the resize.
			Thread.Sleep(500);

			var requestedSize = new SizeInt32(600, 400);
			appWindow.Resize(requestedSize);
			await TestServices.WindowHelper.WaitForIdle();
			Assert.AreEqual(requestedSize, appWindow.Size, $"Size reverted to {appWindow.Size.Width}x{appWindow.Size.Height} before activation");

			await ActivateAndWaitForBounds(newWindow, () =>
				Assert.AreEqual(requestedSize, appWindow.Size, $"Size reverted to {appWindow.Size.Width}x{appWindow.Size.Height} after activation"));
		}
		finally
		{
			newWindow.Close();
		}
	}

	[TestMethod]
	public async Task When_Move_Before_Activate()
	{
		AssertPositioningSupport();

		var newWindow = new Window();
		var appWindow = newWindow.AppWindow;
		AppWindowChangedEventArgs args = null;
		void OnChanged(AppWindow s, AppWindowChangedEventArgs e)
		{
			args = e;
		}
		appWindow.Changed += OnChanged;
		var originalPosition = appWindow.Position;
		var activated = false;
		try
		{
			var adjustedPosition = new PointInt32() { X = 40, Y = 40 };
			appWindow.Move(adjustedPosition);
			await TestServices.WindowHelper.WaitFor(() => args is not null);
			Assert.IsTrue(args.DidPositionChange);
			Assert.AreEqual(appWindow.Position, adjustedPosition,
				$"Expected appWindow.Position {{ X={appWindow.Position.X}, Y={appWindow.Position.Y} }} == adjustedPosition {{ X={adjustedPosition.X}, Y={adjustedPosition.Y} }}");

			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);

			Assert.AreEqual(appWindow.Position, adjustedPosition,
				$"Expected appWindow.Position {{ X={appWindow.Position.X}, Y={appWindow.Position.Y} }} == adjustedPosition {{ X={adjustedPosition.X}, Y={adjustedPosition.Y} }}");
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.RunOnUIThread(() => newWindow.Close());
		}
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Resize_Twice_Before_Activate(bool extendContentIntoTitleBar)
	{
		AssertSizingSupport();

		var newWindow = new Window
		{
			Content = new Grid(),
			ExtendsContentIntoTitleBar = extendContentIntoTitleBar
		};
		var appWindow = newWindow.AppWindow;
		var resized = false;
		var requestedSize = new SizeInt32(720, 560);
		void OnChanged(AppWindow sender, AppWindowChangedEventArgs args)
		{
			resized |= args.DidSizeChange && sender.Size.Equals(requestedSize);
		}
		appWindow.Changed += OnChanged;
		try
		{
			appWindow.Resize(new SizeInt32(640, 480));
			appWindow.Resize(requestedSize);
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => resized));
			Assert.AreEqual(requestedSize, appWindow.Size);
			Assert.IsFalse(appWindow.IsVisible);

			await ActivateAndWaitForBounds(newWindow, () =>
			{
				Assert.AreEqual(requestedSize, appWindow.Size);
				Assert.AreEqual(OverlappedPresenterState.Restored, ((OverlappedPresenter)appWindow.Presenter).State);
			});
		}
		finally
		{
			appWindow.Changed -= OnChanged;
			newWindow.Close();
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wayland)]
	public async Task When_Resize_Before_Activate_Then_Maximize()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		var appWindow = newWindow.AppWindow;
		var requestedSize = new SizeInt32(320, 240);
		try
		{
			appWindow.Resize(requestedSize);
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => appWindow.Size.Equals(requestedSize)));
			var presenter = (OverlappedPresenter)appWindow.Presenter;
			presenter.Maximize();
			await ActivateAndWaitForBounds(newWindow, () => { });
			// CodeActivated can precede the UI application of the compositor's maximize configure, and the presenter
			// state is published ahead of the configure's geometry (or by a 0x0 configure that keeps the floating size).
			// A nonzero maximized configure then overrides the floating size requested before mapping.
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(
				() => presenter.State == OverlappedPresenterState.Maximized && !appWindow.Size.Equals(requestedSize),
				timeoutMS: 5000, message: "Compositor maximize configure applied to the presenter and size"));
			Assert.AreEqual(OverlappedPresenterState.Maximized, presenter.State);
		}
		finally
		{
			newWindow.Close();
		}
	}

	// A title change redraws the client-side title bar, which then waits for the next commit of the window. A maximize
	// configure arriving meanwhile must not be acknowledged by the commit that flushes that title bar at the old size:
	// a compositor that enforces the maximized geometry (Weston) disconnects the app.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wayland)]
	public async Task When_Title_Changes_Then_Maximize_And_Restore()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		var appWindow = newWindow.AppWindow;
		try
		{
			await ActivateAndWaitForBounds(newWindow, () => { });
			var presenter = (OverlappedPresenter)appWindow.Presenter;
			var xamlRoot = ((FrameworkElement)newWindow.Content).XamlRoot;
			var restoredSize = xamlRoot.Size;
			for (var i = 0; i < 5; i++)
			{
				appWindow.Title = $"{nameof(When_Title_Changes_Then_Maximize_And_Restore)} {i} maximized";
				presenter.Maximize();
				await WaitWithTimeout(TestServices.WindowHelper.WaitFor(
					() => presenter.State == OverlappedPresenterState.Maximized && xamlRoot.Size != restoredSize,
					timeoutMS: 5000, message: $"Maximized ({i})"));
				// The configure is only acknowledged when a frame at the new size is presented.
				await UITestHelper.WaitForRender(frameCount: 2, timeoutMS: 5000);

				appWindow.Title = $"{nameof(When_Title_Changes_Then_Maximize_And_Restore)} {i} restored";
				presenter.Restore();
				await WaitWithTimeout(TestServices.WindowHelper.WaitFor(
					() => presenter.State == OverlappedPresenterState.Restored && xamlRoot.Size == restoredSize,
					timeoutMS: 5000, message: $"Restored ({i})"));
				await UITestHelper.WaitForRender(frameCount: 2, timeoutMS: 5000);
			}
		}
		finally
		{
			newWindow.Close();
		}
	}

	[TestMethod]
	// Wayland: the compositor decides the mapped size; When_Resize_Before_Activate_Then_Maximize covers it.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wayland)]
	public async Task When_First_Activation_Observes_Applied_Bounds()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		var appWindow = newWindow.AppWindow;
		var requestedSize = new SizeInt32(320, 240);
		try
		{
			appWindow.Resize(requestedSize);
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => appWindow.Size.Equals(requestedSize)));
			var presenter = (OverlappedPresenter)appWindow.Presenter;
			await ActivateAndWaitForBounds(newWindow, () =>
			{
				Assert.AreEqual(OverlappedPresenterState.Restored, presenter.State);
				Assert.AreEqual(requestedSize, appWindow.Size);
			});
		}
		finally
		{
			newWindow.Close();
		}
	}

	[TestMethod]
	public async Task When_First_Activation_Is_CodeActivated()
	{
		AssertSizingSupport();

		var newWindow = new Window { Content = new Grid() };
		try
		{
			var states = await ActivateAndWaitForBounds(newWindow, () => { });
			Assert.AreEqual(WindowActivationState.CodeActivated, states[0], "Managed activation must precede focus-driven activation.");
			if (states.Contains(WindowActivationState.PointerActivated))
			{
				Assert.AreEqual(WindowActivationState.PointerActivated, states[1], "A focused window must raise PointerActivated after CodeActivated.");
			}
		}
		finally
		{
			newWindow.Close();
		}
	}

	[TestMethod]
	[CombinatorialData]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21435")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.WinAppSDK)] // Skia/X11: Fail in CI (#21194)
	public async Task When_Change_Window_State_Before_Activate(OverlappedPresenterState state)
	{
		AssertSizingSupport();
		var newWindow = new Window();
		var appWindow = newWindow.AppWindow;
		var activated = false;
		var stateAtActivation = OverlappedPresenterState.Restored;
		try
		{
			var overlappedPresenter = (OverlappedPresenter)appWindow.Presenter;
			Action act = state switch
			{
				OverlappedPresenterState.Maximized => () => overlappedPresenter.Maximize(),
				OverlappedPresenterState.Minimized => () => overlappedPresenter.Minimize(),
				_ => () => overlappedPresenter.Restore()
			};
			act.Should().NotThrow();
			newWindow.Activated += (s, e) =>
			{
				if (!activated && e.WindowActivationState != WindowActivationState.Deactivated)
				{
					stateAtActivation = overlappedPresenter.State;
					activated = true;
				}
			};
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated, timeoutMS: 5000);
			Assert.AreEqual(state, stateAtActivation);
			Assert.AreEqual(state, overlappedPresenter.State);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.RunOnUIThread(() => newWindow.Close());
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25726")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Window_Already_Has_Its_Maximized_Frame_Then_Maximize_Reports_Maximized()
	{
		// A window that fills a small screen is already the size maximizing gives it, as on CI's macOS VMs.
		AssertPositioningSupport();

		var newWindow = new Window();
		var appWindow = newWindow.AppWindow;
		var overlapped = (OverlappedPresenter)appWindow.Presenter;
		var activated = false;
		try
		{
			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);

			overlapped.Maximize();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Maximized);
			var maximizedPosition = appWindow.Position;
			var maximizedSize = appWindow.Size;

			overlapped.Restore();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Restored);
			appWindow.Move(maximizedPosition);
			appWindow.Resize(maximizedSize);
			await TestServices.WindowHelper.WaitFor(() => appWindow.Position.Equals(maximizedPosition) && appWindow.Size.Equals(maximizedSize));

			overlapped.Maximize();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Maximized);

			overlapped.Restore();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Restored);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.RunOnUIThread(() => newWindow.Close());
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21745")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Maximized_With_Extended_TitleBar_Client_Is_Inset_From_Window()
	{
		AssertSizingSupport();

		var newWindow = new Window();
		newWindow.ExtendsContentIntoTitleBar = true;
		var appWindow = newWindow.AppWindow;
		var overlapped = (OverlappedPresenter)appWindow.Presenter;
		var activated = false;
		try
		{
			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);

			overlapped.Maximize();
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Maximized);

			var size = appWindow.Size;             // outer window rect: overhangs the monitor when maximized
			var clientSize = appWindow.ClientSize; // client rect: must be inset back onto the visible work area

			// The maximized window rect overhangs the monitor by the resize frame on every edge. With the native
			// overhang correction the client is inset back inside the window, so it must be strictly smaller than
			// the window on both axes. Before the fix the client equalled the window (no inset), i.e. the chrome
			// bled off-screen and these would have been equal.
			clientSize.Width.Should().BeLessThan(size.Width);
			clientSize.Height.Should().BeLessThan(size.Height);

			// The inset equals the resize-frame thickness per side (a handful of DPI-scaled px), never the whole
			// window - guard against a degenerate or grossly over-large inset.
			(size.Width - clientSize.Width).Should().BeInRange(1, 120);
			(size.Height - clientSize.Height).Should().BeInRange(1, 120);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.RunOnUIThread(() => newWindow.Close());
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26672")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Minimized_Then_Window_Keeps_Its_Bounds()
	{
		AssertPositioningSupport();

		var content = new Microsoft.UI.Xaml.Controls.Grid();
		var newWindow = new Window { Content = content };
		var overlapped = (OverlappedPresenter)newWindow.AppWindow.Presenter;
		var activated = false;
		var sizeChangedCount = 0;
		try
		{
			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated && content.ActualWidth > 0);
			await TestServices.WindowHelper.WaitForIdle();

			var bounds = newWindow.Bounds;
			var contentWidth = content.ActualWidth;
			newWindow.SizeChanged += (s, e) => sizeChangedCount++;

			overlapped.Minimize();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Minimized);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(bounds, newWindow.Bounds, "A minimized window keeps its bounds.");
			Assert.AreEqual(contentWidth, content.ActualWidth, "The content of a minimized window is not laid out again.");
			Assert.AreEqual(0, sizeChangedCount, "Minimizing does not raise SizeChanged.");

			overlapped.Restore();
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Restored);
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual(bounds, newWindow.Bounds);
			Assert.AreEqual(contentWidth, content.ActualWidth);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			await TestServices.RunOnUIThread(() => newWindow.Close());
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS)]
	public async Task When_Activated_ClientSize_Is_Physical_Content_Size()
	{
		AssertPositioningSupport();

		var content = new Microsoft.UI.Xaml.Controls.Grid();
		var newWindow = new Window { Content = content };
		var activated = false;
		try
		{
			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated && content.ActualWidth > 0);

			// Without any resize or move: macOS used to report 0 until the next one.
			var xamlRoot = content.XamlRoot;
			var clientSize = newWindow.AppWindow.ClientSize;
			clientSize.Width.Should().BeCloseTo((int)(xamlRoot.Size.Width * xamlRoot.RasterizationScale), 2);
			clientSize.Height.Should().BeCloseTo((int)(xamlRoot.Size.Height * xamlRoot.RasterizationScale), 2);
		}
		finally
		{
			await TestServices.WindowHelper.WaitForIdle();
			newWindow.Close();
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25326")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Closed_Then_Presenter_Calls_Do_Nothing()
	{
		var newWindow = new Window();
		var overlapped = (OverlappedPresenter)newWindow.AppWindow.Presenter;
		var activated = false;
		try
		{
			newWindow.Activated += (s, e) => activated = true;
			newWindow.Activate();
			await TestServices.WindowHelper.WaitFor(() => activated);
		}
		finally
		{
			newWindow.Close();
		}

		// The NSWindow is freed once the close has completed; these calls used to reach it.
		await TestServices.WindowHelper.WaitForIdle();
		await Task.Delay(200);

		overlapped.Maximize();
		overlapped.Minimize();
		overlapped.Restore();
		overlapped.IsAlwaysOnTop = true;
		overlapped.IsResizable = false;
		overlapped.SetBorderAndTitleBar(false, false);
		overlapped.PreferredMinimumWidth = 100;

		Assert.AreEqual(OverlappedPresenterState.Restored, overlapped.State);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wayland)]
	public async Task When_Closed_During_Initial_Activation_No_Activation_Follows_Closed()
	{
		var window = new Window { Content = new Grid() };
		var events = new List<string>();
		var closed = false;
		window.Closed += (_, _) =>
		{
			closed = true;
			events.Add("Closed");
		};
		window.Activated += (_, args) =>
		{
			events.Add(args.WindowActivationState.ToString());
			if (args.WindowActivationState == WindowActivationState.CodeActivated)
			{
				window.Close();
			}
		};
		try
		{
			window.Activate();
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => closed));
			await TestServices.WindowHelper.WaitForIdle();
			CollectionAssert.AreEqual(new[] { "CodeActivated", "Closed" }, events);
		}
		finally
		{
			if (!closed)
			{
				window.Close();
			}
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wayland)]
	public async Task When_Scale_And_Presenter_Change_Together()
	{
#if __UNO__
		var content = new Grid();
		var window = new Window { Content = content };
		try
		{
			await ActivateAndWaitForBounds(window, () => { });
			var root = content.XamlRoot;
			var scale = (float)(root.RasterizationScale + 0.5);
			var wrapper = window.NativeWrapper;
			var wrapperType = wrapper.GetType();
			var applyConfigure = wrapperType.GetMethod("ApplyConfigurationUI", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.IsNotNull(applyConfigure);
			var statesField = wrapperType.GetField("_uiStates", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.IsNotNull(statesField);
			var maximized = Convert.ToUInt32(Enum.Parse(statesField.FieldType, "Maximized"));
			var states = Enum.ToObject(statesField.FieldType, Convert.ToUInt32(statesField.GetValue(wrapper)) ^ maximized);
			var expectedState = (Convert.ToUInt32(states) & maximized) != 0
				? OverlappedPresenterState.Maximized : OverlappedPresenterState.Restored;
			var configurationType = applyConfigure.GetParameters()[0].ParameterType;
			var layoutType = configurationType.GetProperty("Layout").PropertyType;
			var buttonsType = layoutType.GetProperty("Buttons").PropertyType;
			var layout = Activator.CreateInstance(layoutType, 400, 300, 0, 0, Enum.ToObject(buttonsType, 0));
			var generationField = wrapperType.GetField("_uiStateGeneration", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.IsNotNull(generationField);
			var generation = (long)generationField.GetValue(wrapper) + 1;
			var configuration = Activator.CreateInstance(configurationType, new object[]
			{
				generation, layout, (double)scale, 0u, 1, states, string.Empty, false, null, 0L, true
			});
			var presenterChanges = 0;
			var events = new List<string>();
			var observedScale = 0.0;
			var observedBounds = default(Windows.Foundation.Rect);
			var observedClientSize = default(SizeInt32);
			window.AppWindow.Changed += (_, args) =>
			{
				if (args.DidSizeChange)
				{
					// Staged: the presenter state is already the configured one, though its own event comes next.
					Assert.AreEqual(expectedState, ((OverlappedPresenter)window.AppWindow.Presenter).State);
					events.Add("AppWindowSize");
				}
				if (args.DidPresenterChange)
				{
					presenterChanges++;
					observedScale = root.RasterizationScale;
					observedBounds = window.Bounds;
					observedClientSize = window.AppWindow.ClientSize;
					events.Add("Presenter");
				}
			};
			window.SizeChanged += (_, _) =>
			{
				Assert.AreEqual(expectedState, ((OverlappedPresenter)window.AppWindow.Presenter).State);
				events.Add("WindowSize");
			};
			root.Changed += (_, _) => events.Add("XamlRoot");

			// Inject one combined configure without relying on compositor-specific output scale controls.
			// No serial means the synthetic snapshot cannot submit a compositor buffer.
			applyConfigure.Invoke(wrapper, new[] { configuration });

			Assert.AreEqual(1, presenterChanges);
			CollectionAssert.AreEqual(new[] { "AppWindowSize", "Presenter", "WindowSize", "XamlRoot" }, events);
			Assert.AreEqual((double)scale, observedScale, "Presenter observers must see the configured XamlRoot scale.");
			Assert.AreEqual(new Windows.Foundation.Rect(0, 0, 400, 300), observedBounds);
			Assert.IsTrue(Math.Abs(observedBounds.Width * observedScale - observedClientSize.Width) <= 1);
			Assert.IsTrue(Math.Abs(observedBounds.Height * observedScale - observedClientSize.Height) <= 1);

			var applyState = wrapperType.GetMethod("ApplyConfigurationStateUI", BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.IsNotNull(applyState);
			applyState.Invoke(wrapper, new[] { configuration });
			Assert.AreEqual(1, presenterChanges, "The independent state callback must not notify the same presenter change twice.");
		}
		finally
		{
			window.Close();
		}
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Maximized_Then_Each_Event_Is_Raised_Once_In_Order()
	{
		AssertPositioningSupport();

		await RecordStateChange(
			overlapped => overlapped.Maximize(),
			OverlappedPresenterState.Maximized,
			["AppWindow.Size+Position", "AppWindow.Presenter", "Window.SizeChanged", "XamlRoot.Changed"]);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Restored_Then_Each_Event_Is_Raised_Once_In_Order()
	{
		AssertPositioningSupport();

#if WINAPPSDK
		// WinUI raises no presenter change on restore; Uno does, so an app can update its maximize/restore button.
		string[] expected = ["AppWindow.Size+Position", "Window.SizeChanged", "XamlRoot.Changed"];
#else
		string[] expected = ["AppWindow.Size+Position", "AppWindow.Presenter", "Window.SizeChanged", "XamlRoot.Changed"];
#endif
		await RecordStateChange(
			overlapped => overlapped.Restore(),
			OverlappedPresenterState.Restored,
			expected,
			maximizeFirst: true);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Resized_Then_Each_Event_Is_Raised_Once_In_Order()
	{
		AssertSizingSupport();

		var content = new Grid();
		var window = new Window { Content = content };
		try
		{
			await ActivateAndWaitForBounds(window, () => { });
			await TestServices.WindowHelper.WaitForIdle();

			var events = RecordEvents(window, content.XamlRoot, out var firstObserved);
			var target = new SizeInt32(window.AppWindow.Size.Width - 40, window.AppWindow.Size.Height - 30);
			window.AppWindow.Resize(target);
			await TestServices.WindowHelper.WaitFor(() => events.Contains("XamlRoot.Changed"));
			await TestServices.WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(new[] { "AppWindow.Size", "Window.SizeChanged", "XamlRoot.Changed" }, events);
			Assert.AreEqual(target, firstObserved.Size, "The first handler sees the new AppWindow size.");
			Assert.AreEqual(window.Bounds, firstObserved.Bounds, "The first handler sees the new window bounds.");
		}
		finally
		{
			window.Close();
		}
	}

	// The nested order asserted here and below was measured on WinUI 3 (Windows App SDK 2.5.1): a change made from a
	// window event handler is applied before the call returns, and its events are raised in place.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Restored_From_Maximize_Changed_Handler()
	{
		var window = new Window { Content = new Grid() };
		var appWindow = window.AppWindow;
		var presenter = (OverlappedPresenter)appWindow.Presenter;
		var presenterChanges = new List<OverlappedPresenterState>();
		var sizeChangedCount = 0;
		var requestedSize = new SizeInt32(400, 300);
		(OverlappedPresenterState State, SizeInt32 Size)? afterRestore = null;
		void OnChanged(AppWindow sender, AppWindowChangedEventArgs args)
		{
			if (args.DidSizeChange && afterRestore is null && presenter.State == OverlappedPresenterState.Maximized)
			{
				presenter.Restore();
				afterRestore = (presenter.State, appWindow.Size);
			}
			if (args.DidPresenterChange)
			{
				presenterChanges.Add(presenter.State);
			}
		}

		try
		{
			await ActivateAndWaitForBounds(window, () => { });
			appWindow.Resize(requestedSize);
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => appWindow.Size.Equals(requestedSize)));
			await TestServices.WindowHelper.WaitForIdle();

			appWindow.Changed += OnChanged;
			window.SizeChanged += (_, _) => sizeChangedCount++;
			presenter.Maximize();
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => afterRestore is not null));
			await TestServices.WindowHelper.WaitForIdle();

			Assert.AreEqual((OverlappedPresenterState.Restored, requestedSize), afterRestore.Value, "Restore() is applied before it returns.");
			// Nothing of the superseded maximize follows. WinUI raises neither event here; Uno raises each once, for the
			// restore itself.
			var changes = $"presenter: {string.Join(", ", presenterChanges)}; Window.SizeChanged: {sizeChangedCount}";
			CollectionAssert.DoesNotContain(presenterChanges, OverlappedPresenterState.Maximized, changes);
			Assert.IsTrue(presenterChanges.Count <= 1, changes);
			Assert.IsTrue(sizeChangedCount <= 1, changes);
		}
		finally
		{
			appWindow.Changed -= OnChanged;
			window.Close();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Resize_Is_Clamped_From_Handler(bool fromAppWindowChanged)
	{
		AssertSizingSupport();

		var content = new Grid();
		var window = new Window { Content = content };
		var appWindow = window.AppWindow;
		var events = new List<string>();
		try
		{
			await ActivateAndWaitForBounds(window, () => { });
			appWindow.Resize(new SizeInt32(500, 400));
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => appWindow.Size.Width == 500));
			await TestServices.WindowHelper.WaitForIdle();

			void Clamp()
			{
				if (appWindow.Size.Width > 600)
				{
					appWindow.Resize(new SizeInt32(600, appWindow.Size.Height));
					events.Add($"Resize returned {appWindow.Size.Width}");
				}
			}
			appWindow.Changed += (_, args) =>
			{
				if (args.DidSizeChange)
				{
					events.Add($"AppWindow.Size {appWindow.Size.Width}");
					if (fromAppWindowChanged)
					{
						Clamp();
					}
				}
			};
			window.SizeChanged += (_, _) =>
			{
				events.Add($"Window.SizeChanged {appWindow.Size.Width}");
				if (!fromAppWindowChanged)
				{
					Clamp();
				}
			};
			content.XamlRoot.Changed += (_, _) => events.Add($"XamlRoot.Changed {appWindow.Size.Width}");

			appWindow.Resize(new SizeInt32(700, 400));
			await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() => events.Exists(e => e.StartsWith("XamlRoot.Changed", StringComparison.Ordinal))));
			await TestServices.WindowHelper.WaitForIdle();

			// A clamp from AppWindow.Changed supersedes the outer Window.SizeChanged.
			string[] expected = fromAppWindowChanged
				? ["AppWindow.Size 700", "AppWindow.Size 600", "Window.SizeChanged 600", "Resize returned 600", "XamlRoot.Changed 600"]
				:
				[
					"AppWindow.Size 700",
					"Window.SizeChanged 700",
					"AppWindow.Size 600",
					"Window.SizeChanged 600",
					"Resize returned 600",
					"XamlRoot.Changed 600",
				];
			CollectionAssert.AreEqual(expected, events, string.Join(", ", events));
		}
		finally
		{
			window.Close();
		}
	}

	private async Task RecordStateChange(Action<OverlappedPresenter> change, OverlappedPresenterState state, string[] expected, bool maximizeFirst = false)
	{
		var content = new Grid();
		var window = new Window { Content = content };
		var overlapped = (OverlappedPresenter)window.AppWindow.Presenter;
		try
		{
			await ActivateAndWaitForBounds(window, () => { });
			window.AppWindow.Resize(new SizeInt32(640, 480));
			await TestServices.WindowHelper.WaitFor(() => window.AppWindow.Size.Width == 640);
			if (maximizeFirst)
			{
				overlapped.Maximize();
				await TestServices.WindowHelper.WaitFor(() => overlapped.State == OverlappedPresenterState.Maximized);
			}
			await TestServices.WindowHelper.WaitForIdle();

			var events = RecordEvents(window, content.XamlRoot, out var firstObserved);
			change(overlapped);
			await TestServices.WindowHelper.WaitFor(() => overlapped.State == state && events.Contains("XamlRoot.Changed"));
			await TestServices.WindowHelper.WaitForIdle();

			CollectionAssert.AreEqual(expected, events, string.Join(", ", events));
			Assert.AreEqual(state, firstObserved.State, "The first handler sees the new presenter state.");
			Assert.AreEqual(window.AppWindow.Size, firstObserved.Size, "The first handler sees the new AppWindow size.");
			Assert.AreEqual(window.Bounds, firstObserved.Bounds, "The first handler sees the new window bounds.");
		}
		finally
		{
			window.Close();
		}
	}

	private static List<string> RecordEvents(Window window, XamlRoot xamlRoot, out FirstObserved firstObserved)
	{
		var events = new List<string>();
		var first = new FirstObserved();
		firstObserved = first;
		void Observe()
		{
			if (!first.Seen)
			{
				first.Seen = true;
				first.State = ((OverlappedPresenter)window.AppWindow.Presenter).State;
				first.Size = window.AppWindow.Size;
				first.Bounds = window.Bounds;
			}
		}

		window.AppWindow.Changed += (_, args) =>
		{
			Observe();
			if (args.DidSizeChange || args.DidPositionChange)
			{
				events.Add(args.DidSizeChange && args.DidPositionChange ? "AppWindow.Size+Position"
					: args.DidSizeChange ? "AppWindow.Size" : "AppWindow.Position");
			}
			if (args.DidPresenterChange)
			{
				events.Add("AppWindow.Presenter");
			}
		};
		window.SizeChanged += (_, _) =>
		{
			Observe();
			events.Add("Window.SizeChanged");
		};
		xamlRoot.Changed += (_, _) =>
		{
			Observe();
			events.Add("XamlRoot.Changed");
		};
		return events;
	}

	// What the first window event handler saw.
	private sealed class FirstObserved
	{
		public bool Seen;
		public OverlappedPresenterState State;
		public SizeInt32 Size;
		public Windows.Foundation.Rect Bounds;
	}

	/// <summary>Records the initial activation sequence, including focus callbacks queued while content loads.</summary>
	private static async Task<List<WindowActivationState>> ActivateAndWaitForBounds(Window window, Action assertBounds)
	{
		var appWindow = window.AppWindow;
		var activation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var states = new List<WindowActivationState>();
		var isWayland = RuntimeTestsPlatformHelper.CurrentPlatform == RuntimeTestPlatforms.Wayland;
		void OnActivated(object sender, WindowActivatedEventArgs args)
		{
			states.Add(args.WindowActivationState);
			if (activation.Task.IsCompleted || args.WindowActivationState == WindowActivationState.Deactivated)
			{
				return;
			}
			try
			{
				// Every host raises the managed CodeActivated before any focus-driven PointerActivated.
				Assert.AreEqual(WindowActivationState.CodeActivated, states[0]);
				Assert.IsTrue(appWindow.ClientSize.Width > 0 && appWindow.ClientSize.Height > 0);
				Assert.IsTrue(appWindow.ClientSize.Width <= appWindow.Size.Width && appWindow.ClientSize.Height <= appWindow.Size.Height);
				assertBounds();
				activation.TrySetResult(true);
			}
			catch (Exception error)
			{
				activation.TrySetException(error);
			}
		}
		window.Activated += OnActivated;
		try
		{
			window.Activate();
			await WaitWithTimeout(activation.Task);
			var content = (FrameworkElement)window.Content;
			await WaitWithTimeout(TestServices.WindowHelper.WaitForLoaded(content, timeoutMS: 5000));
			if (isWayland)
			{
				await WaitWithTimeout(TestServices.WindowHelper.WaitFor(() =>
					content.XamlRoot is { } root &&
					Math.Abs(root.Size.Width * root.RasterizationScale - appWindow.ClientSize.Width) <= 1 &&
					Math.Abs(root.Size.Height * root.RasterizationScale - appWindow.ClientSize.Height) <= 1,
					timeoutMS: 5000, message: "XamlRoot bounds matching AppWindow.ClientSize"));
			}
			await TestServices.WindowHelper.WaitForIdle();
		}
		finally
		{
			window.Activated -= OnActivated;
		}
		return states;
	}

	private static async Task WaitWithTimeout(Task task)
	{
		Assert.AreSame(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5))), "Timed out waiting for window state.");
		await task;
	}

	private void AssertPositioningSupport()
	{
		AssertSizingSupport();
		if (RuntimeTestsPlatformHelper.CurrentPlatform == RuntimeTestPlatforms.Wayland)
		{
			Assert.Inconclusive("xdg-shell does not support positioning toplevel windows.");
		}
	}

	private void AssertSizingSupport()
	{
		if (!OperatingSystem.IsLinux() &&
			!OperatingSystem.IsWindows() &&
			!OperatingSystem.IsMacOS() ||
			TestServices.WindowHelper.IsXamlIsland ||
			IsGtk() ||
			RuntimeTestsPlatformHelper.CurrentPlatform == RuntimeTestPlatforms.FrameBuffer)
		{
			Assert.Inconclusive("This test only supported on Windows, macOS and Linux apps currently.");
		}
	}

	private bool IsGtk()
	{
		var assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly a in assemblies)
		{
			if (a.GetName().Name == "GtkSharp")
			{
				return true;
			}
		}

		return false;
	}
}
#endif
