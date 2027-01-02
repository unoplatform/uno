#if __SKIA__
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
public class Given_CompositionTarget
{
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_WebGpu_Requested_Then_It_Renders()
	{
		// A lane that asks for WebGPU must not quietly test the Skia fallback, nor a WebGPU that draws nothing.
		if (Environment.GetEnvironmentVariable("UNO_WEBGPU") is not ("1" or "true" or "neutral" or "swapchain"))
		{
			Assert.Inconclusive("WebGPU was not requested (UNO_WEBGPU).");
		}

		var border = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);

		Assert.AreEqual(RuntimeTestBackends.WebGpu, RuntimeTestsBackendHelper.CurrentBackend, "UNO_WEBGPU is set but another backend won negotiation.");
		var screenshot = await UITestHelper.ScreenShot(border);
		ImageAssert.HasColorAt(screenshot, 25, 25, Colors.Red, tolerance: 5);
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_SkipVisualTreePainting()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };

		Assert.IsFalse(FeatureConfiguration.Rendering.SkipVisualTreePainting);
		FeatureConfiguration.Rendering.SkipVisualTreePainting = true;
		try
		{
			await UITestHelper.Load(border);

			var target = (CompositionTarget)border.Visual.CompositionTarget!;
			var frameRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			Action onFrameRendered = () => frameRendered.TrySetResult();
			target.FrameRendered += onFrameRendered;
			try
			{
				// A property change must still schedule and produce a (blank) frame.
				border.Background = new SolidColorBrush(Colors.Blue);
				await Task.WhenAny(frameRendered.Task, Task.Delay(2000));
				Assert.IsTrue(frameRendered.Task.IsCompleted, "The rendering pipeline should keep producing frames while painting is skipped.");
			}
			finally
			{
				target.FrameRendered -= onFrameRendered;
			}

			// RenderTargetBitmap-based screenshots don't go through the frame pipeline and must still capture actual content.
			var screenshot = await UITestHelper.ScreenShot(border);
			ImageAssert.HasColorAt(screenshot, 50, 50, Colors.Blue, tolerance: 5);
		}
		finally
		{
			FeatureConfiguration.Rendering.SkipVisualTreePainting = false;
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Rendering_Carries_FrameData()
	{
		var border = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Green) };
		await UITestHelper.Load(border);

		var raised = new TaskCompletionSource<RenderingEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
		EventHandler<object> onRendering = (_, args) =>
		{
			if (args is RenderingEventArgs e && e.FrameData is { Count: > 0 })
			{
				raised.TrySetResult(e);
			}
		};

		CompositionTarget.Rendering += onRendering;
		try
		{
			border.Background = new SolidColorBrush(Colors.Blue);
			await Task.WhenAny(raised.Task, Task.Delay(5000));
			Assert.IsTrue(raised.Task.IsCompleted, "Rendering should be raised with frame data while a subscriber is attached.");

			var frameData = raised.Task.Result.FrameData!;
			var entry = frameData[0];
			Assert.IsNotNull(entry.Window, "Each entry should name the window the frame belongs to.");
			// Skia hands out its own SKPicture; a backend with nothing to expose hands out null.
#if UNO_DRAWING_SKIA
			if (RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.Skia)
			{
				Assert.IsInstanceOfType(entry.Data, typeof(SkiaSharp.SKPicture), "The Skia backend should expose the recorded frame as an SKPicture.");
			}
			else
#endif
			{
				Assert.IsNull(entry.Data, "A backend with no native recording type should expose null.");
			}
		}
		finally
		{
			CompositionTarget.Rendering -= onRendering;
		}
	}

	/// <summary>
	/// What a Rendering handler writes must be in the frame recorded right after it, from the same tick, rather
	/// than in the one after: that frame of latency also shows as uneven motion for per-frame animation.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Rendering_Handler_Writes_Then_Recorded_In_Same_Tick()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;
		var dispatcherQueue = border.DispatcherQueue;

		var sameTick = 0;
		var laterTick = 0;
		var pending = false;
		EventHandler<object> onRendering = (_, _) =>
		{
			border.Visual.Opacity = border.Visual.Opacity > 0.5f ? 0.4f : 0.6f;
			pending = true;

			// Can only run once the current dispatcher item is done, so it sees the write still unrecorded
			// unless the record happened within the same tick.
			dispatcherQueue.TryEnqueue(() =>
			{
				if (pending)
				{
					pending = false;
					laterTick++;
				}
			});
		};
		Action onFrameRendered = () =>
		{
			if (pending)
			{
				pending = false;
				sameTick++;
			}
		};

		CompositionTarget.Rendering += onRendering;
		target.FrameRendered += onFrameRendered;
		try
		{
			await WaitForFrames(() => sameTick + laterTick);
		}
		finally
		{
			target.FrameRendered -= onFrameRendered;
			CompositionTarget.Rendering -= onRendering;
		}

		Assert.IsTrue(sameTick >= 5, $"a Rendering write should be recorded by the same tick, got {sameTick} same-tick and {laterTick} later records");
		Assert.IsTrue(laterTick <= 2, $"a Rendering write should not wait for the next tick, got {sameTick} same-tick and {laterTick} later records");
	}

	/// <summary>
	/// A frame has one timestamp: the frame drivers and Rendering handlers of one frame must agree on it, or
	/// two motions in the same frame would move by different amounts.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frame_Driver_And_Rendering_Then_Same_Frame_Time()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;

		long? driverTimestamp = null;
		var pairs = new System.Collections.Generic.List<(long Driver, TimeSpan Rendering)>();
		EventHandler<long> driver = (_, timestamp) => driverTimestamp = timestamp;
		EventHandler<object> onRendering = (_, args) =>
		{
			if (driverTimestamp is { } timestamp)
			{
				pairs.Add((timestamp, ((RenderingEventArgs)args).RenderingTime));
				driverTimestamp = null;
			}
		};

		target.FrameStarting += driver;
		CompositionTarget.Rendering += onRendering;
		try
		{
			await WaitForFrames(() => pairs.Count);
		}
		finally
		{
			CompositionTarget.Rendering -= onRendering;
			target.FrameStarting -= driver;
		}

		Assert.IsTrue(pairs.Count >= 5, $"expected the driver and Rendering to be raised together, got {pairs.Count} frames");

		// RenderingTime is the frame time on another origin, so the offset between the two is constant for one window.
		// Another target armed in the same tick makes Rendering take the later of the two frame times, which is
		// a fraction of a frame later: anything beyond a frame would be a different frame.
		var offsets = pairs.Select(p => p.Rendering.Ticks - p.Driver).ToArray();
		var spread = offsets.Max() - offsets.Min();
		Assert.IsTrue(
			spread < target.FrameIntervalInTicks,
			$"RenderingTime drifted {spread} ticks from the driver's frame time (frame interval {target.FrameIntervalInTicks}); offsets: {string.Join(", ", offsets)}");
	}

	/// <summary>
	/// A frame driver is motion: it must be evaluated once per presented frame, on the frame's cadence.
	/// Evaluating it on every dispatcher pump samples raw wall-clock jitter into the motion, runs a layout
	/// pass per pump and collapses the frame clock's interval so its grid never engages.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frame_Driver_Writes_Then_Ticked_Once_Per_Frame()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;

		var (ticks, frames) = await CountDriverTicks(target, (_, _) => border.Visual.Opacity = border.Visual.Opacity > 0.5f ? 0.4f : 0.6f);

		Assert.IsTrue(frames >= 5, $"the pipeline should keep producing frames while a driver is subscribed, got {frames}");
		Assert.IsTrue(ticks <= frames + 2, $"a driver must tick once per frame, got {ticks} ticks for {frames} frames");
	}

	/// <summary>
	/// The tick that evaluates drivers is kept alive by the frame chain itself, not by the drivers writing
	/// something: a driver that skips a frame (or is about to stop) must still get its next tick.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frame_Driver_Writes_Nothing_Then_Still_Ticked_Every_Frame()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;

		var (ticks, frames) = await CountDriverTicks(target, (_, _) => { });

		Assert.IsTrue(frames >= 5, $"a silent driver must keep the frame chain alive, got {frames} frames");
		Assert.IsTrue(ticks >= frames - 2 && ticks <= frames + 2, $"a driver must tick once per frame, got {ticks} ticks for {frames} frames");
	}

	/// <summary>
	/// Virtual framebuffers usually can't wait for vsync. Frames must still be paced, or animations tick as fast
	/// as the CPU renders (a 10 ms scroll animation then raises several ViewChanged events instead of one or two).
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.FrameBuffer)]
	public async Task When_FrameBuffer_Renders_Continuously_Then_Frames_Are_Paced()
	{
		var border = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);

		var target = (CompositionTarget)border.Visual.CompositionTarget!;
		var ticks = 0;
		EventHandler<long> driver = (_, _) => ticks++;

		target.FrameStarting += driver;
		try
		{
			await Task.Delay(TimeSpan.FromSeconds(1));
		}
		finally
		{
			target.FrameStarting -= driver;
		}

		Assert.IsTrue(ticks >= 5, $"the frame driver should keep ticking, got {ticks} ticks");
		// 60 fps plus slack for timer jitter.
		Assert.IsTrue(ticks <= 75, $"frames should be paced to about 60 fps, got {ticks} ticks in one second");
	}

	/// <summary>
	/// A driver on a target whose host is gone can never tick again: the frame that would bring its next tick
	/// will not come. It has to be dropped, or the compositor keeps counting an animation in flight for the
	/// rest of the process.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.X11)]
	public async Task When_Window_Closed_Then_Frame_Drivers_Dropped()
	{
		var secondary = new Window();
		var content = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		secondary.Content = content;

		var activated = false;
		secondary.Activated += (_, _) => activated = true;
		secondary.Activate();
		await TestServices.WindowHelper.WaitFor(() => activated, message: "the secondary window should activate");
		await TestServices.WindowHelper.WaitForLoaded(content);

		var target = (CompositionTarget)content.Visual.CompositionTarget!;
		var compositor = content.Visual.Compositor;
		EventHandler<long> driver = (_, _) => { };

		target.FrameStarting += driver;
		try
		{
			Assert.IsTrue(compositor.IsAnimating, "a subscribed frame driver must count as an animation in flight");

			secondary.Close();

			await TestServices.WindowHelper.WaitFor(() => !compositor.IsAnimating, message: "closing a window must drop the frame drivers of its target");
		}
		finally
		{
			// A no-op once the target has dropped them, and keeps the count balanced if it hasn't.
			target.FrameStarting -= driver;
		}
	}

	/// <summary>
	/// Animations only evaluate on their own target's record, which a closed window never makes again. One running
	/// deep in its tree (not on the detached root) must still stop, or it never completes and counts forever.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.X11)]
	public async Task When_Window_Closed_Then_Its_Animations_Stop()
	{
		var secondary = new Window();
		var inner = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Blue) };
		secondary.Content = new Border { Width = 100, Height = 100, Child = inner };

		var activated = false;
		secondary.Activated += (_, _) => activated = true;
		secondary.Activate();
		await TestServices.WindowHelper.WaitFor(() => activated, message: "the secondary window should activate");
		await TestServices.WindowHelper.WaitForLoaded(inner);

		var compositor = inner.Visual.Compositor;
		var animation = compositor.CreateScalarKeyFrameAnimation();
		animation.InsertKeyFrame(0f, 0f);
		animation.InsertKeyFrame(1f, 1f);
		animation.Duration = TimeSpan.FromHours(1);

		var batch = compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
		inner.Visual.StartAnimation(nameof(Microsoft.UI.Composition.Visual.Opacity), animation);
		batch.End();

		var completed = false;
		batch.Completed += (_, _) => completed = true;

		try
		{
			Assert.IsTrue(compositor.IsAnimating, "the animation should be running");

			secondary.Close();

			await TestServices.WindowHelper.WaitFor(() => completed, message: "closing a window must stop the animations in its tree");
			Assert.IsFalse(compositor.IsAnimating, "a closed window's animations must not count as in flight");
		}
		finally
		{
			inner.Visual.StopAnimation(nameof(Microsoft.UI.Composition.Visual.Opacity));
		}
	}

	/// <summary>
	/// A driver subscribed once the host is gone would never tick either, so it must not count as motion: a
	/// component reacting to the close (or a driver replacing itself) would otherwise leave it counted forever.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.MacOS | RuntimeTestPlatforms.X11)]
	public async Task When_Window_Closed_Then_Later_Frame_Driver_Not_Counted()
	{
		var (secondary, content) = await OpenSecondaryWindow();
		var target = (CompositionTarget)content.Visual.CompositionTarget!;
		var compositor = content.Visual.Compositor;
		var xamlRoot = content.XamlRoot!;

		var closed = false;
		secondary.Closed += (_, _) => closed = true;
		secondary.Close();
		await TestServices.WindowHelper.WaitFor(() => closed, message: "the secondary window should close");

		// X11 unregisters after Closed, from a task continuation, and the drivers are then dropped on the UI thread.
		await TestServices.WindowHelper.WaitFor(() => Uno.UI.Hosting.XamlRootMap.GetHostForRoot(xamlRoot) is null, message: "the closed window should unregister");
		await TestServices.WindowHelper.WaitForIdle();
		await TestServices.WindowHelper.WaitFor(() => !compositor.IsAnimating, message: "nothing should be animating once the window is closed");

		EventHandler<long> driver = (_, _) => { };
		target.FrameStarting += driver;
		try
		{
			Assert.IsFalse(compositor.IsAnimating, "a frame driver on a closed window's target must not count as an animation in flight");
		}
		finally
		{
			target.FrameStarting -= driver;
		}
	}

	/// <summary>
	/// The layout tick can record ahead of the next vsync. After an idle gap, an animation started then must not
	/// date its start from the last frame before the gap, or its next frame plays the whole gap out at once.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Animation_Starts_After_Idle_Then_It_Starts_From_Now()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		await UITestHelper.WaitForIdle();
		await Task.Delay(1000);

		var visual = border.Visual;
		var compositor = visual.Compositor;
		var animation = compositor.CreateScalarKeyFrameAnimation();
		animation.InsertKeyFrame(0f, 0f, compositor.CreateLinearEasingFunction());
		animation.InsertKeyFrame(1f, 1000f, compositor.CreateLinearEasingFunction());
		animation.Duration = TimeSpan.FromSeconds(1000);

		visual.StartAnimation(nameof(Microsoft.UI.Composition.Visual.RotationAngleInDegrees), animation);
		try
		{
			// What the layout tick does when it runs ahead of the next vsync.
			((CompositionTarget)visual.CompositionTarget!).OnRenderFrameOpportunity();
			await Task.Delay(100);

			Assert.IsTrue(
				visual.RotationAngleInDegrees < 0.5f,
				$"the animation should have run for about 0.1s, but shows {visual.RotationAngleInDegrees:F2}s of progress");
		}
		finally
		{
			visual.StopAnimation(nameof(Microsoft.UI.Composition.Visual.RotationAngleInDegrees));
		}
	}

	/// <summary>
	/// As in WinUI, Rendering is raised after the tick's layout pass: a handler sees the layout of what changed
	/// earlier in the same tick, not the previous frame's.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Rendering_Then_Layout_Of_The_Tick_Is_Current()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		var host = new StackPanel { Children = { border } };
		await UITestHelper.Load(host);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;

		var frames = 0;
		var stale = 0;
		double? written = null;
		EventHandler<long> driver = (_, _) => written = border.Width = border.Width > 100 ? 100 : 120;
		EventHandler<object> onRendering = (_, _) =>
		{
			if (written is { } width)
			{
				frames++;
				if (border.ActualWidth != width)
				{
					stale++;
				}

				written = null;
			}
		};

		target.FrameStarting += driver;
		CompositionTarget.Rendering += onRendering;
		try
		{
			await WaitForFrames(() => frames);
		}
		finally
		{
			CompositionTarget.Rendering -= onRendering;
			target.FrameStarting -= driver;
		}

		Assert.IsTrue(frames >= 5, $"expected the driver and Rendering to be raised together, got {frames} frames");
		Assert.AreEqual(0, stale, $"Rendering saw the previous layout in {stale} of {frames} frames");
	}

	/// <summary>
	/// The frame tick belongs to every window that presents, not only the first one: with the main window
	/// minimized, another window's Rendering handlers and frame drivers must keep ticking.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Main_Window_Minimized_Then_Other_Window_Still_Ticks()
	{
		var mainPresenter = (Microsoft.UI.Windowing.OverlappedPresenter)TestServices.WindowHelper.CurrentTestWindow.AppWindow.Presenter;
		var (secondary, content) = await OpenSecondaryWindow();
		var target = (CompositionTarget)content.Visual.CompositionTarget!;

		var ticks = 0;
		var raises = 0;
		EventHandler<long> driver = (_, _) => ticks++;
		EventHandler<object> onRendering = (_, _) => raises++;

		mainPresenter.Minimize();
		try
		{
			await Task.Delay(500);

			target.FrameStarting += driver;
			CompositionTarget.Rendering += onRendering;
			await Task.Delay(1000);
		}
		finally
		{
			CompositionTarget.Rendering -= onRendering;
			target.FrameStarting -= driver;
			mainPresenter.Restore();
			secondary.Close();
		}

		Assert.IsTrue(ticks >= 5, $"the driver of the visible window should keep ticking, got {ticks} ticks");
		Assert.IsTrue(raises >= 5, $"Rendering should keep being raised for the visible window, got {raises} raises");
	}

	/// <summary>
	/// A minimized window presents nothing, but its frames must stay paced: WinUI keeps ticking a hidden window no
	/// faster than the refresh rate, while an unpaced render loop spun tens of thousands of frames a second.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public async Task When_Window_Minimized_Then_Frames_Stay_Paced()
	{
		var (secondary, content) = await OpenSecondaryWindow();
		var presenter = (Microsoft.UI.Windowing.OverlappedPresenter)secondary.AppWindow.Presenter;
		var target = (CompositionTarget)content.Visual.CompositionTarget!;

		var ticks = 0;
		var presentedSinceRestore = 0;
		EventHandler<long> driver = (_, _) => ticks++;
		EventHandler<FramePresentedInfo> onPresented = (_, _) => presentedSinceRestore++;

		try
		{
			presenter.Minimize();
			await TestServices.WindowHelper.WaitFor(() => presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized);
			await Task.Delay(500);

			// A driver asks for a frame on every tick, like a running animation.
			target.FrameStarting += driver;
			await Task.Delay(1000);
			target.FrameStarting -= driver;

			Assert.IsTrue(ticks >= 5, $"a minimized window should keep ticking its drivers, got {ticks} ticks");
			Assert.IsTrue(ticks <= 500, $"a minimized window should not tick faster than the refresh rate, got {ticks} ticks in one second");

			target.FramePresented += onPresented;
			presenter.Restore();
			await TestServices.WindowHelper.WaitFor(() => presentedSinceRestore > 0, 5000, "the restored window should present a frame");
		}
		finally
		{
			target.FrameStarting -= driver;
			target.FramePresented -= onPresented;
			secondary.Close();
		}
	}

	private static async Task<(Window Window, Border Content)> OpenSecondaryWindow()
	{
		var secondary = new Window();
		var content = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		secondary.Content = content;

		var activated = false;
		secondary.Activated += (_, _) => activated = true;
		secondary.Activate();
		await TestServices.WindowHelper.WaitFor(() => activated, message: "the secondary window should activate");
		await TestServices.WindowHelper.WaitForLoaded(content);

		return (secondary, content);
	}

	/// <summary>
	/// A driver starting after a pause must get the current frame's timestamp, not the last one before the pause:
	/// motion dates its start from its first tick, so a stale one plays the whole pause out in the next frame.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frame_Driver_Starts_After_A_Pause_Then_First_Step_Is_One_Frame()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;

		// A frame nothing ticks from, then a pause.
		border.Background = new SolidColorBrush(Colors.Blue);
		await UITestHelper.WaitForIdle();
		await Task.Delay(300);

		var timestamps = new System.Collections.Generic.List<long>();
		EventHandler<long> driver = (_, timestamp) => timestamps.Add(timestamp);
		var subscribed = border.Visual.Compositor.TimestampInTicks;
		target.FrameStarting += driver;
		try
		{
			await TestServices.WindowHelper.WaitFor(() => timestamps.Count >= 1, timeoutMS: SlowHostFrameTimeoutMs, message: "the driver should tick");
		}
		finally
		{
			target.FrameStarting -= driver;
		}

		// Relative to the subscription rather than to the next step: a software-rendered host can take longer
		// per frame than the pause, so the step that plays out the pause need not stand out from the others.
		var staleBy = subscribed - timestamps[0];
		Assert.IsTrue(
			staleBy <= 0,
			$"the first tick was dated {staleBy / (double)TimeSpan.TicksPerMillisecond:F1}ms before the driver subscribed, so it plays out the pause");
	}

	/// <summary>
	/// Swapping one driver for another between frames, as the InteractionTracker does on every wheel notch, must
	/// not tick the new one a second time within the frame: the extra tick advances the motion off the frame grid.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frame_Driver_Swapped_Between_Frames_Then_Ticked_Once_Per_Frame()
	{
		var border = new Border { Width = 100, Height = 100, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		var target = (CompositionTarget)border.Visual.CompositionTarget!;
		var dispatcherQueue = border.DispatcherQueue;

		var ticks = 0;
		var frames = 0;
		EventHandler<long> current = null;
		EventHandler<long> MakeDriver() => (_, _) => ticks++;
		void Swap()
		{
			if (current is null)
			{
				return;
			}

			target.FrameStarting -= current;
			current = MakeDriver();
			target.FrameStarting += current;
		}

		Action onFrameRendered = () =>
		{
			frames++;
			dispatcherQueue.TryEnqueue(Swap);
		};

		current = MakeDriver();
		target.FrameStarting += current;
		target.FrameRendered += onFrameRendered;
		try
		{
			await WaitForFrames(() => frames);
		}
		finally
		{
			target.FrameRendered -= onFrameRendered;
			target.FrameStarting -= current;
			current = null;
		}

		Assert.IsTrue(frames >= 5, $"the pipeline should keep producing frames, got {frames}");
		Assert.IsTrue(ticks <= frames + 2, $"a swapped driver must tick once per frame, got {ticks} ticks for {frames} frames");
	}

	// Long enough for a software-rendered host (SwiftShader WebGPU on CI) that presents a few frames per second
	// and can stall for seconds while the GPU catches up.
	private const int SlowHostFrameTimeoutMs = 30000;

	/// <summary>
	/// Waits a second, and on a host too slow to present <paramref name="minimum"/> frames in that time, until it has.
	/// </summary>
	private static async Task WaitForFrames(Func<int> frames, int minimum = 5)
	{
		var elapsed = System.Diagnostics.Stopwatch.StartNew();
		while (elapsed.ElapsedMilliseconds < 1000 || (frames() < minimum && elapsed.ElapsedMilliseconds < SlowHostFrameTimeoutMs))
		{
			await Task.Delay(50);
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Frames_Presented_Then_Sequences_Advance()
	{
		var border = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);

		var target = (CompositionTarget)border.Visual.CompositionTarget!;
		List<FramePresentedInfo> presented = new();
		EventHandler<FramePresentedInfo> onPresented = (_, info) =>
		{
			// Raised on the presenting thread.
			lock (presented)
			{
				presented.Add(info);
			}
		};

		target.FramePresented += onPresented;
		var recordedBefore = target.LastRecordedSequence;
		var colors = new[] { Colors.Blue, Colors.Green, Colors.Yellow, Colors.Red };
		try
		{
			foreach (var color in colors)
			{
				var previous = target.LastRecordedSequence;
				border.Background = new SolidColorBrush(color);
				await TestServices.WindowHelper.WaitFor(() =>
				{
					lock (presented)
					{
						return presented.Count > 0 && presented[^1].Sequence > previous;
					}
				}, timeoutMS: 5000, message: "each change should present a newly recorded frame");
			}
		}
		finally
		{
			target.FramePresented -= onPresented;
		}

		FramePresentedInfo[] snapshot;
		lock (presented)
		{
			snapshot = presented.ToArray();
		}

		Assert.IsTrue(snapshot.Select(p => p.Sequence).Distinct().Count() >= colors.Length, $"each change should present a newly recorded frame, got {string.Join(",", snapshot.Select(p => p.Sequence))}");
		// A frame the render thread was already drawing is presented after subscribing, and newer frames may have
		// been recorded meanwhile (Android). Every later present takes a frame recorded no earlier than that.
		Assert.IsTrue(snapshot.Length < 2 || snapshot[1].Sequence >= recordedBefore, $"only the frame in flight when subscribing may predate {recordedBefore}, got {string.Join(",", snapshot.Select(p => p.Sequence))}");
		for (var i = 1; i < snapshot.Length; i++)
		{
			// A re-present repeats the previous sequence; it never goes back to an older frame.
			Assert.IsTrue(snapshot[i].Sequence >= snapshot[i - 1].Sequence, $"sequence went backwards at {i}: {snapshot[i - 1].Sequence} -> {snapshot[i].Sequence}");
			Assert.IsTrue(snapshot[i].Timestamp >= snapshot[i - 1].Timestamp, $"timestamp went backwards at {i}");
		}
	}

	private static async Task<(int Ticks, int Frames)> CountDriverTicks(CompositionTarget target, EventHandler<long> driver)
	{
		var ticks = 0;
		var frames = 0;
		EventHandler<long> countingDriver = (s, e) =>
		{
			ticks++;
			driver(s, e);
		};
		Action onFrameRendered = () => frames++;

		target.FrameStarting += countingDriver;
		target.FrameRendered += onFrameRendered;
		try
		{
			await WaitForFrames(() => frames);
		}
		finally
		{
			target.FrameRendered -= onFrameRendered;
			target.FrameStarting -= countingDriver;
		}

		return (ticks, frames);
	}

	/// <summary>
	/// A swapchain replaced by another of the same size (an Android surface re-created when the app resumes) must
	/// be painted whole: the new one holds none of the previous frame's pixels, even when it otherwise preserves
	/// its contents between frames, and an unchanged frame must not be skipped onto it.
	/// </summary>
	[TestMethod]
	[RunsOnUIThread]
	public async Task When_SwapChain_Replaced_At_Same_Size_Then_It_Is_Painted_Whole()
	{
		var border = new Border { Width = 50, Height = 50, Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(border);
		await TestServices.WindowHelper.WaitForIdle();

		var target = (CompositionTarget)border.Visual.CompositionTarget!;
		if (target.Renderer is not IDrawingFactory<ISoftwareRenderTarget>)
		{
			Assert.Inconclusive("The negotiated backend cannot draw into a CPU framebuffer.");
		}

		var scale = border.XamlRoot!.RasterizationScale;
		var center = border.TransformToVisual(null).TransformPoint(new Point(25, 25));
		var (x, y) = ((int)(center.X * scale), (int)(center.Y * scale));

		// The first present consumes the frame's damage; the second has nothing new to draw, which is what a
		// re-created surface sees when the app resumes.
		using var previous = new PreservingSoftwareSwapChain();
		await PresentTo(target, previous);
		Assert.AreEqual(Colors.Red, previous.GetPixel(x, y), "The first swapchain was not painted.");

		using var replacement = new PreservingSoftwareSwapChain();
		await PresentTo(target, replacement);
		Assert.AreEqual(Colors.Red, replacement.GetPixel(x, y), "The replacement swapchain was left unpainted.");
		// Null damage: the whole target was cleared and replayed, not only a damaged region.
		Assert.IsNull(replacement.LastPresentDamage, "The replacement swapchain was not repainted whole.");
	}

	private static async Task PresentTo(CompositionTarget target, PreservingSoftwareSwapChain swapChain)
	{
		// The host keeps presenting on its own thread, and a frame it is drawing cannot be drawn here: ask again
		// until the frame reaches this swapchain.
		await TestServices.WindowHelper.WaitFor(() =>
		{
			target.OnNativePlatformFrameRequested(swapChain);
			return swapChain.Acquired;
		}, timeoutMS: 5000, message: "The frame never reached the swapchain.");
	}

	private sealed class PreservingSoftwareSwapChain : ISwapChain
	{
		private SoftwareTarget _target;

		public bool Acquired { get; private set; }

		public GraphicsContextKind Kind => GraphicsContextKind.Software;

		public bool PreservesContents => true;

		public IRenderTarget AcquireRenderTarget(int width, int height)
		{
			if (_target is null || _target.Width != width || _target.Height != height)
			{
				_target?.Dispose();
				_target = new SoftwareTarget(width, height);
			}

			Acquired = true;
			return _target;
		}

		public Rect[] LastPresentDamage { get; private set; }

		public void Present(Rect[] damage) => LastPresentDamage = damage;

		public Windows.UI.Color GetPixel(int x, int y)
		{
			var bgra = Marshal.ReadInt32(_target.Pixels, y * _target.RowBytes + x * 4);
			return Windows.UI.Color.FromArgb((byte)(bgra >> 24), (byte)(bgra >> 16), (byte)(bgra >> 8), (byte)bgra);
		}

		public void Dispose() => _target?.Dispose();

		private sealed class SoftwareTarget : ISoftwareRenderTarget
		{
			public SoftwareTarget(int width, int height)
			{
				Width = width;
				Height = height;
				RowBytes = width * 4;
				Pixels = Marshal.AllocHGlobal(RowBytes * height);
				Marshal.Copy(new byte[RowBytes * height], 0, Pixels, RowBytes * height);
			}

			public nint Pixels { get; private set; }

			public int RowBytes { get; }

			public int Width { get; }

			public int Height { get; }

			public GraphicsColorFormat ColorFormat => GraphicsColorFormat.Bgra8888;

			public void Dispose()
			{
				Marshal.FreeHGlobal(Pixels);
				Pixels = 0;
			}
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.MacOS)]
	public async Task When_Content_Changes_While_Minimized_Then_Restore_Presents_It()
	{
		// Skia-on-Metal and Dawn present into a minimized window's layer, which keeps that content when restored.
		// wgpu-native gets an Occluded surface instead and presents nothing, so its frame has to be retried once the window shows.
		if (Environment.GetEnvironmentVariable("UNO_WEBGPU") is not ("1" or "true" or "neutral" or "swapchain"))
		{
			Assert.Inconclusive("Only WebGPU skips the present of a hidden window.");
		}

		if (RuntimeTestsBackendHelper.IsWebGpuDawn)
		{
			Assert.Inconclusive("Dawn presents into a hidden window's layer, like Skia-on-Metal.");
		}

		var text = new TextBlock { Text = "Before" };
		var window = new Window { Content = new Border { Child = text } };
		var activated = false;
		window.Activated += (_, _) => activated = true;
		window.Activate();
		await TestServices.WindowHelper.WaitFor(() => activated);
		await TestServices.WindowHelper.WaitForLoaded(text);

		var presenter = (Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter;
		var target = (CompositionTarget)text.Visual.CompositionTarget!;
		var presentedSinceRestore = 0;
		EventHandler<FramePresentedInfo> onPresented = (_, _) => presentedSinceRestore++;
		try
		{
			presenter.Minimize();
			await TestServices.WindowHelper.WaitFor(() => presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized);
			await Task.Delay(1000);

			// The frame for this change is made while the window is hidden, so it cannot reach the screen.
			text.Text = "After";
			await Task.Delay(1000);

			target.FramePresented += onPresented;
			presenter.Restore();

			// Nothing changes after the restore, so only a retried frame can show the new text.
			await TestServices.WindowHelper.WaitFor(() => presentedSinceRestore > 0, 5000, "The frame made while the window was hidden was never presented.");
		}
		finally
		{
			target.FramePresented -= onPresented;
			window.Close();
		}
	}
}
#endif
