using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Private.Infrastructure;
using SkiaSharp;
using Uno.Extensions;
using Uno.Foundation.Extensibility;
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;
using Uno.Graphics;
using Uno.UI.RuntimeTests.Helpers;
using Uno.WinUI.Graphics2DSK;
using Size = Windows.Foundation.Size;
namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_SKCanvasElement
{
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_Canvas_Overlaps_Transparent_Border(bool isHitTestVisible)
	{
		var underlay = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
		var canvas = new BlueFillSKCanvasElement { IsHitTestVisible = isHitTestVisible };
		var host = new Grid { Width = 100, Height = 100, Children = { underlay, canvas } };
		object originalSource = null;
		host.PointerPressed += (_, args) => originalSource = args.OriginalSource;

		await UITestHelper.Load(host);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.Press(canvas.GetAbsoluteBounds().GetCenter());
		mouse.Release();

		Assert.AreSame(isHitTestVisible ? (UIElement)canvas : underlay, originalSource);
	}

#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Pressed_After_First_Render_Then_Canvas_Is_Source()
	{
		var canvas = new BlueFillSKCanvasElement { Width = 100, Height = 100 };
		object originalSource = null;
		canvas.PointerPressed += (_, args) => originalSource = args.OriginalSource;

		await UITestHelper.Load(canvas);

		// Without a native SKCanvas (WebGPU), an internal child that draws the canvas is in the tree by now.
		await UITestHelper.WaitFor(() => canvas.Rendered, timeoutMS: 5000);

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
		using var mouse = injector.GetMouse();
		mouse.Press(canvas.GetAbsoluteBounds().GetCenter());
		mouse.Release();

		Assert.AreSame(canvas, originalSource);
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Clipped_Inside_ScrollViewer()
	{
		var SUT = new BlueFillSKCanvasElement
		{
			Height = 400,
			Width = 400
		};

		var border = new Border
		{
			BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Green),
			Height = 400,
			Child = new ScrollViewer
			{
				VerticalAlignment = VerticalAlignment.Top,
				Height = 100,
				Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red),
				Content = SUT
			}
		};

		await UITestHelper.Load(border);

		// A backend without a native SKCanvas (WebGPU) draws through a GL island that comes up a few frames after load;
		// its output composites on the frame after its first render.
		await UITestHelper.WaitFor(() => SUT.Rendered, timeoutMS: 5000);
		await UITestHelper.WaitForRender(2, timeoutMS: 5000);

		var bitmap = await UITestHelper.ScreenShot(border);

		ImageAssert.HasColorInRectangle(bitmap, new Rectangle(0, 0, 400, 300), Microsoft.UI.Colors.Blue);
		ImageAssert.DoesNotHaveColorInRectangle(bitmap, new Rectangle(0, 101, 400, 299), Microsoft.UI.Colors.Blue);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false)]
	[DataRow(true, false)]
	[DataRow(false, true)]
	[DataRow(true, true)]
	public async Task When_Opacity(bool onAncestor, bool forceSoftwareFallback)
	{
		var SUT = new BlueFillSKCanvasElement
		{
			Height = 100,
			Width = 100,
			Opacity = onAncestor ? 1 : 0.5
		};

		if (forceSoftwareFallback)
		{
			ForceSoftwareFallback(SUT);
		}

		var container = new Border
		{
			Height = 100,
			Width = 100,
			Opacity = onAncestor ? 0.5 : 1,
			Child = SUT
		};

		// An opaque backdrop, so that the expected color doesn't depend on the screenshot's transparency.
		var border = new Border
		{
			Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
			Height = 100,
			Width = 100,
			Child = container
		};

		await UITestHelper.Load(border);
		await UITestHelper.WaitFor(() => SUT.Rendered, timeoutMS: 5000);
		await UITestHelper.WaitForRender(2, timeoutMS: 5000);

		var bitmap = await UITestHelper.ScreenShot(border);

		// Blue at 50% over white.
		ImageAssert.HasColorAt(bitmap, 50, 50, "#8080FF", tolerance: 8);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25656")]
	public async Task When_Drawn_Through_Software_Surface_Then_Sharp_At_Device_Scale()
	{
		var SUT = new HalfBlackSKCanvasElement { Width = 100, Height = 100 };

		// The path a backend without an SKCanvas takes when no GL island is available: marked as already requested,
		// or the next paint would still bring up an island and draw through both. Under Skia the element draws into
		// the SKCanvas directly and none of this applies.
		ForceSoftwareFallback(SUT);

		await UITestHelper.Load(SUT);
		await UITestHelper.WaitFor(() => SUT.Rendered, timeoutMS: 5000);
		await UITestHelper.WaitForRender(2, timeoutMS: 5000);

		var renderer = new RenderTargetBitmap();
		await renderer.RenderAsync(SUT);
		var bitmap = await RawBitmap.From(renderer, SUT, implicitScaling: 1);

		// The fill ends on a device pixel boundary: a surface rasterized at 1x and stretched blends the pixels beside it.
		var edge = (int)Math.Round(50 * SUT.XamlRoot!.RasterizationScale);
		var row = string.Join(" ", Enumerable.Range(edge - 3, 6).Select(x => $"{x}:{bitmap.GetPixel(x, 20).A}"));
		Assert.AreEqual(255, bitmap.GetPixel(edge - 1, 20).A, $"inside the fill, at scale {SUT.XamlRoot.RasterizationScale} ({row})");
		Assert.AreEqual(0, bitmap.GetPixel(edge, 20).A, $"outside the fill, at scale {SUT.XamlRoot.RasterizationScale} ({row})");
	}

	private static void ForceSoftwareFallback(SKCanvasElement element)
	{
		typeof(SKCanvasElement).GetField("_islandRequested", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(element, true);
		typeof(SKCanvasElement).GetMethod("OnIslandUnavailable", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(element, null);
	}

	[TestMethod]
	[PlatformSensitive]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25656")]
	public async Task When_Drawn_Through_GL_Island_Then_Sharp_At_Device_Scale()
	{
		// Under a backend without an SKCanvas the element draws through the GL island when Graphics3DGL is present
		// (falling back to the software surface without a usable GL context); under Skia it draws directly.
		var SUT = new HalfBlackSKCanvasElement { Width = 100, Height = 100 };

		await UITestHelper.Load(SUT);
		await UITestHelper.WaitFor(() => SUT.Rendered, timeoutMS: 5000);
		// The island comes up a few frames after load, and its output composites on the frame after its first render.
		await UITestHelper.WaitForRender(5, timeoutMS: 5000);

		var renderer = new RenderTargetBitmap();
		await renderer.RenderAsync(SUT);
		var bitmap = await RawBitmap.From(renderer, SUT, implicitScaling: 1);

		var edge = (int)Math.Round(50 * SUT.XamlRoot!.RasterizationScale);
		var row = string.Join(" ", Enumerable.Range(edge - 3, 6).Select(x => $"{x}:{bitmap.GetPixel(x, 20).A}"));
		Assert.AreEqual(255, bitmap.GetPixel(edge - 1, 20).A, $"inside the fill, at scale {SUT.XamlRoot.RasterizationScale} ({row})");
		Assert.AreEqual(0, bitmap.GetPixel(edge, 20).A, $"outside the fill, at scale {SUT.XamlRoot.RasterizationScale} ({row})");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/brain-products-private/issues/14")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)] // https://github.com/unoplatform/uno/issues/22665
	public async Task When_Waiting_For_Another_Thread()
	{
		if (OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test on WASM throws an Uncaught ManagedError: Cannot wait on monitors on this runtime.");
		}
		var SUT = new TaskWaitingSKCanvasElement() { Width = 400, Height = 400 };
		await UITestHelper.Load(SUT);
		await Task.Delay(3000);
		Assert.IsFalse(SUT.RenderOverrideCalledNestedly);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/brain-products-private/issues/14")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Android)] // https://github.com/unoplatform/uno/issues/22665
	public async Task When_Waiting_For_Another_Thread2()
	{
		if (OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test requires a multithreaded environment.");
		}
		var gate = new object();
		var SUT = new LockWaitingSKCanvasElement(gate) { Width = 400, Height = 400 };
		await UITestHelper.Load(SUT);
		_ = Task.Run(() =>
		{
			while (SUT.IsLoaded)
			{
				lock (gate)
				{
					Thread.Sleep(200);
				}
				// On Android, we need this additional delay because otherwise, this thread will reacquire the lock
				// after releasing it before the UI thread has a chance to acquire the lock in
				// LockWaitingSKCanvasElement.RenderOverride.
				Thread.Sleep(200);
			}
		});
		await Task.Delay(3000);
		Assert.IsFalse(SUT.RenderOverrideCalledNestedly);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24699")]
	public void When_Graphics3DGL_Not_Referenced_By_Graphics2DSK()
	{
		// AOT and eager linkers (Android AOT, .NET 11 iOS CoreTypeMap) fail on a reference the package doesn't carry.
		System.Reflection.AssemblyName[] references;
		try
		{
			references = typeof(SKCanvasElement).Assembly.GetReferencedAssemblies();
		}
		catch (PlatformNotSupportedException) when (!RuntimeFeature.IsDynamicCodeSupported)
		{
			// NativeAOT keeps no assembly references; the JIT platforms check the same assembly. On those, the
			// exception would be unexpected, so it still fails the test there.
			Assert.Inconclusive("Assembly references are not available on this runtime (NativeAOT).");
			return;
		}

		Assert.IsFalse(
			references.Any(r => r.Name is "Uno.WinUI.Graphics3DGL" or "Silk.NET.OpenGL"),
			$"Graphics2DSK must not reference Graphics3DGL or Silk; found: {string.Join(", ", references.Select(r => r.Name))}");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24699")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	public void When_GL_Island_Registered_By_Graphics3DGL()
	{
		// SKCanvasElement falls back to the GL island only through this registration.
		Assert.IsTrue(ApiExtensibility.IsRegistered<IGLIsland>());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24699")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
	public async Task When_GL_Island_Renders_Or_Reports_Unavailable()
	{
		var renderer = new RecordingGLIslandRenderer();
		Assert.IsTrue(ApiExtensibility.CreateInstance<IGLIsland>(renderer, out var island));
		island.Element.Width = 100;
		island.Element.Height = 100;

		try
		{
			await UITestHelper.Load(island.Element);
			await UITestHelper.WaitFor(() => renderer.Rendered || renderer.Unavailable, timeoutMS: 5000);

			if (renderer.Rendered)
			{
				Assert.IsTrue(renderer.Initialized);
				Assert.AreNotEqual(0u, renderer.Framebuffer);
				// The framebuffer is in device pixels.
				var pixels = (int)Math.Round(100 * island.Element.XamlRoot!.RasterizationScale);
				Assert.AreEqual((pixels, pixels), renderer.Size);
			}
		}
		finally
		{
			TestServices.WindowHelper.WindowContent = null;
		}
	}

	private class RecordingGLIslandRenderer : IGLIslandRenderer
	{
		public bool Initialized { get; private set; }
		public bool Rendered { get; private set; }
		public bool Unavailable { get; private set; }
		public uint Framebuffer { get; private set; }
		public (int Width, int Height) Size { get; private set; }

		public void Init() => Initialized = true;

		public void Render(uint framebuffer, int width, int height)
		{
			Rendered = true;
			Framebuffer = framebuffer;
			Size = (width, height);
		}

		public void Destroy() { }

		public void OnUnavailable() => Unavailable = true;
	}

	[TestMethod]
	public async Task When_Invalidated_From_Background_Thread()
	{
		if (OperatingSystem.IsBrowser())
		{
			Assert.Inconclusive("This test requires a multithreaded environment.");
		}

		// Invalidating disposes this visual's cached recording and those of its ancestors, so doing it
		// off the UI thread can free a picture the render thread is replaying. The element redraws
		// continuously here to keep frames in flight while other threads invalidate.
		//
		// This covers the supported call pattern rather than the race itself: the window is too
		// narrow to hit reliably on demand, and this passed even before Invalidate marshalled.
		var SUT = new CountingSKCanvasElement { Width = 400, Height = 400 };
		await UITestHelper.Load(SUT);
		await UITestHelper.WaitFor(() => SUT.RenderCount > 0, timeoutMS: 5000);

		var before = SUT.RenderCount;
		using var cts = new CancellationTokenSource();
		var workers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
		{
			while (!cts.IsCancellationRequested)
			{
				SUT.Invalidate();
				// Past the first call Invalidate only finds a post already pending, so without this the loop has no
				// GC safe point: CoreCLR on iOS then cannot suspend the thread and the first GC hangs the app.
				Thread.Yield();
			}
		})).ToArray();

		try
		{
			await Task.Delay(2000);
		}
		finally
		{
			await cts.CancelAsync();
			await Task.WhenAll(workers);
		}

		Assert.IsTrue(SUT.RenderCount > before, "the element should have kept rendering");
	}

	private class CountingSKCanvasElement : SKCanvasElement
	{
		private readonly SKPaint _paint = new() { Color = SKColors.Blue };
		private int _renderCount;

		public int RenderCount => Volatile.Read(ref _renderCount);

		protected override void RenderOverride(SKCanvas canvas, Size area)
		{
			Interlocked.Increment(ref _renderCount);

			// Paint enough that recording and replaying a frame is not instant, which keeps the
			// window the invalidating threads are racing against open. Deliberately does not
			// self-invalidate: that would keep the render loop hot after the test and stop anything
			// waiting for idle afterwards from ever settling.
			for (var i = 0; i < 100; i++)
			{
				_paint.Color = new SKColor((byte)i, (byte)(255 - i), 0x80);
				canvas.DrawRect(new SKRect(i % 50, i % 50, (float)area.Width, (float)area.Height), _paint);
			}
		}
	}

	private class BlueFillSKCanvasElement : SKCanvasElement
	{
		public bool Rendered { get; private set; }

		protected override void RenderOverride(SKCanvas canvas, Size area)
		{
			Rendered = true;
			using var paint = new SKPaint { Color = SKColors.Blue };
			canvas.DrawRect(new SKRect(0, 0, (float)area.Width, (float)area.Height), paint);
		}
	}

	private class HalfBlackSKCanvasElement : SKCanvasElement
	{
		public bool Rendered { get; private set; }

		protected override void RenderOverride(SKCanvas canvas, Size area)
		{
			Rendered = true;
			using var paint = new SKPaint { Color = SKColors.Black };
			canvas.DrawRect(new SKRect(0, 0, 50, (float)area.Height), paint);
		}
	}

	public class TaskWaitingSKCanvasElement : SKCanvasElement
	{
		private bool _insideRenderOverride;
		public bool RenderOverrideCalledNestedly { get; private set; }
		protected override void RenderOverride(SKCanvas canvas, Size area)
		{
			Invalidate(); // We need to invalidate before the Task.Wait() call
			RenderOverrideCalledNestedly |= _insideRenderOverride;
			_insideRenderOverride = true;
			var tcs = new TaskCompletionSource();
			_ = Task.Run(async () =>
			{
				await Task.Delay(20);
				tcs.SetResult();
			});
			tcs.Task.Wait();
			_insideRenderOverride = false;
		}
	}

	public class LockWaitingSKCanvasElement(object gate) : SKCanvasElement
	{
		private bool _insideRenderOverride;
		public bool RenderOverrideCalledNestedly { get; private set; }
		protected override void RenderOverride(SKCanvas canvas, Size area)
		{
			Invalidate(); // We need to invalidate before the lock statement
			RenderOverrideCalledNestedly |= _insideRenderOverride;
			_insideRenderOverride = true;
			Monitor.Enter(gate);
			Monitor.Exit(gate);
			_insideRenderOverride = false;
		}
	}
}
