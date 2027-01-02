using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.RuntimeTests.Helpers;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using static Private.Infrastructure.TestServices;
using Colors = Microsoft.UI.Colors;
using WebGpuColor = Silk.NET.WebGPU.Color;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_WebGpuCanvasElement
{
	[TestMethod]
	public async Task When_Rendered_Then_Target_Is_Displayed()
	{
		var SUT = new ClearingWebGpuCanvasElement { Width = 100, Height = 100 };
		var host = new Grid { Width = 200, Height = 200, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Red), Children = { SUT } };

		await UITestHelper.Load(host);
		await UITestHelper.WaitFor(() => SUT.IsWebGpuInitialized is not null, timeoutMS: 5000);

		if (RuntimeTestsBackendHelper.CurrentBackend != RuntimeTestBackends.WebGpu)
		{
			Assert.IsFalse(SUT.IsWebGpuInitialized);
			Assert.IsTrue(SUT.UnavailableReported);
			Assert.AreEqual(0, SUT.RenderCount);
			return;
		}

		Assert.IsTrue(SUT.IsWebGpuInitialized);
		await UITestHelper.WaitFor(() => SUT.RenderCount > 0, timeoutMS: 5000);
		await UITestHelper.WaitForRender(2);

		var bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(bitmap, 100, 100, Colors.Blue, tolerance: 2);
		ImageAssert.HasColorAt(bitmap, 10, 10, Colors.Red, tolerance: 2);

		SUT.ClearColor = new WebGpuColor(0, 1, 0, 1);
		SUT.Invalidate();
		await UITestHelper.WaitFor(() => SUT.RenderCount > 1, timeoutMS: 5000);
		await UITestHelper.WaitForRender(2);

		bitmap = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(bitmap, 100, 100, Colors.Lime, tolerance: 2);
	}

	[TestMethod]
	public async Task When_Unloaded_Then_Resources_Are_Destroyed()
	{
		var SUT = new ClearingWebGpuCanvasElement { Width = 100, Height = 100 };

		await UITestHelper.Load(SUT);
		await UITestHelper.WaitFor(() => SUT.IsWebGpuInitialized is not null, timeoutMS: 5000);

		if (RuntimeTestsBackendHelper.CurrentBackend != RuntimeTestBackends.WebGpu)
		{
			Assert.Inconclusive("Requires the WebGPU backend.");
		}

		Assert.AreEqual(1, SUT.InitCount);
		Assert.AreEqual(0, SUT.DestroyCount);

		await UITestHelper.Load(new Border(), x => x.IsLoaded);

		Assert.AreEqual(1, SUT.DestroyCount);
		Assert.IsNull(SUT.IsWebGpuInitialized);
	}

	[TestMethod]
	[BackendCondition(ConditionMode.Include, RuntimeTestBackends.WebGpu)]
	public async Task When_Error_Scope_Popped_Then_Message_Is_Readable()
	{
		var SUT = new ErrorScopeWebGpuCanvasElement { Width = 10, Height = 10 };

		await UITestHelper.Load(SUT);
		await UITestHelper.WaitFor(() => ErrorScopeWebGpuCanvasElement.Message is not null, timeoutMS: 5000);

		// In the browser, a callback that read its message struct by value took the struct's address as the text, and
		// the next argument as its length: the message came back as binary junk, up to ~150 MB of it.
		var message = ErrorScopeWebGpuCanvasElement.Message;
		Assert.IsTrue(
			message.Length is >= 8 and < 4096 && !message.Any(c => c == '\uFFFD' || (char.IsControl(c) && c is not '\n' and not '\r' and not '\t')),
			$"Expected readable text ({ErrorScopeWebGpuCanvasElement.Type}), got {message.Length} characters: '{message[..System.Math.Min(80, message.Length)]}'");
	}

	private sealed unsafe class ErrorScopeWebGpuCanvasElement : WebGpuCanvasElement
	{
		public static ErrorType Type { get; private set; }

		public static string Message { get; private set; }

		protected override void Init(WebGpuCanvasContext context)
		{
			Message = null;
			var wgpu = context.Api;
			wgpu.DevicePushErrorScope(context.Device, ErrorFilter.Validation);
			// Mapping for both reading and writing is invalid.
			var descriptor = new BufferDescriptor { Size = 16, Usage = BufferUsage.MapRead | BufferUsage.MapWrite };
			var buffer = wgpu.DeviceCreateBuffer(context.Device, &descriptor);
			wgpu.DevicePopErrorScope(context.Device, new PfnErrorCallback(&OnPopped), null);
			wgpu.BufferRelease(buffer);
		}

		protected override void OnDestroy(WebGpuCanvasContext context)
		{
		}

		protected override void RenderOverride(WebGpuCanvasContext context)
		{
		}

		[System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
		private static void OnPopped(ErrorType type, byte* message, void* userdata)
		{
			Type = type;
			Message = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr)message) ?? "";
		}
	}

	private const string DeviceLossChildVariable = "UNO_TEST_WEBGPU_DEVICE_LOSS_CHILD";

	// The device is process-wide and wgpu answers a bad call with an abort, so the loss runs in a child process: this
	// one keeps its device, and a crash shows up as a child that died without reporting.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.MacOS)]
	[BackendCondition(ConditionMode.Include, RuntimeTestBackends.WebGpu)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26086")]
	public async Task When_Device_Is_Lost_Then_Process_Survives()
	{
		if (Environment.GetEnvironmentVariable(DeviceLossChildVariable) == "1")
		{
			await RunDeviceLossScenario();
			return;
		}

		var resultsPath = Path.Combine(Path.GetTempPath(), $"webgpu-device-loss-{Guid.NewGuid():N}.xml");
		ProcessStartInfo start = new(Environment.ProcessPath!) { UseShellExecute = false };
		if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
		{
			start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
		}

		start.ArgumentList.Add($"--runtime-tests={resultsPath}");
		start.Environment[DeviceLossChildVariable] = "1";
		start.Environment["UITEST_RUNTIME_TESTS_FILTER"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(
			$"{typeof(Given_WebGpuCanvasElement).FullName}.{nameof(When_Device_Is_Lost_Then_Process_Survives)}"));

		using var child = Process.Start(start)!;
		using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
		try
		{
			await child.WaitForExitAsync(timeout.Token);
		}
		catch (OperationCanceledException)
		{
			child.Kill();
			Assert.Fail("The child process did not finish within 3 minutes.");
		}

		Assert.IsTrue(File.Exists(resultsPath), $"The child process died without reporting (exit code {child.ExitCode}).");
		var results = await File.ReadAllTextAsync(resultsPath);
		File.Delete(resultsPath);
		StringAssert.Contains(results, "passed=\"1\"", results);
		Assert.AreEqual(0, child.ExitCode);
	}

	private static async Task RunDeviceLossScenario()
	{
		var SUT = new DeviceDestroyingWebGpuCanvasElement { Width = 100, Height = 100 };
		var sibling = new Border { Width = 50, Height = 50, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Red) };
		var host = new StackPanel { Width = 200, Height = 200, Children = { SUT, sibling } };

		await UITestHelper.Load(host);
		await UITestHelper.WaitFor(() => SUT.DeviceDestroyed, timeoutMS: 5000);

		// A frame: submit, acquire and present.
		sibling.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Green);
		await UITestHelper.WaitForRender(5);

		// An offscreen render and a readback, which map a buffer.
		await UITestHelper.ScreenShot(host);

		// A new window size, which configures the surface.
		var window = WindowHelper.CurrentTestWindow!.AppWindow;
		var size = window.Size;
		window.Resize(new(size.Width + 40, size.Height + 40));
		await UITestHelper.WaitForRender(5);
		window.Resize(size);
		await UITestHelper.WaitForRender(5);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
	[BackendCondition(ConditionMode.Include, RuntimeTestBackends.WebGpu)]
	public async Task When_App_Loses_Its_Own_Device_Then_Renderer_Is_Unaffected()
	{
		var SUT = new OwnDeviceWebGpuCanvasElement { Width = 100, Height = 100 };
		var sibling = new Border { Width = 50, Height = 50, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Red) };
		var host = new StackPanel { Width = 200, Height = 200, Children = { sibling, SUT } };

		await UITestHelper.Load(host);
		await UITestHelper.WaitFor(() => SUT.OwnDeviceReleased, timeoutMS: 5000);

		sibling.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Lime);
		await UITestHelper.WaitForRender(2);

		var bitmap = await UITestHelper.ScreenShot(sibling);
		ImageAssert.HasColorAt(bitmap, 25, 25, Colors.Lime, tolerance: 2);
	}

	// Requests a device of its own next to the renderer's, then loses and releases it.
	private sealed unsafe class OwnDeviceWebGpuCanvasElement : WebGpuCanvasElement
	{
		private static nint _ownAdapter;
		private static nint _ownDevice;

		public bool OwnDeviceReleased { get; private set; }

		protected override void Init(WebGpuCanvasContext context)
		{
			_ownAdapter = _ownDevice = 0;
			// An adapter of its own too: Dawn creates only one device from each.
			context.Api.InstanceRequestAdapter(context.Instance, null, new PfnRequestAdapterCallback(&OnAdapter), null);
			for (var i = 0; i < 1000 && _ownAdapter == 0; i++)
			{
				context.Api.InstanceProcessEvents(context.Instance);
			}

			if (_ownAdapter == 0)
			{
				throw new InvalidOperationException("The instance returned no second adapter.");
			}

			var descriptor = new DeviceDescriptor();
			context.Api.AdapterRequestDevice((Adapter*)_ownAdapter, &descriptor, new PfnRequestDeviceCallback(&OnDevice), null);
			for (var i = 0; i < 1000 && _ownDevice == 0; i++)
			{
				context.Api.InstanceProcessEvents(context.Instance);
			}

			if (_ownDevice == 0)
			{
				throw new InvalidOperationException("The adapter returned no second device.");
			}

			context.Api.DeviceDestroy((Device*)_ownDevice);
			context.Api.DeviceRelease((Device*)_ownDevice);
			context.Api.AdapterRelease((Adapter*)_ownAdapter);
			OwnDeviceReleased = true;
		}

		protected override void OnDestroy(WebGpuCanvasContext context) { }

		protected override void RenderOverride(WebGpuCanvasContext context) { }

		[System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
		private static void OnAdapter(RequestAdapterStatus status, Adapter* adapter, byte* message, void* userdata) => _ownAdapter = (nint)adapter;

		[System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
		private static void OnDevice(RequestDeviceStatus status, Device* device, byte* message, void* userdata) => _ownDevice = (nint)device;
	}

	private sealed unsafe class DeviceDestroyingWebGpuCanvasElement : WebGpuCanvasElement
	{
		public bool DeviceDestroyed { get; private set; }

		protected override void Init(WebGpuCanvasContext context) { }

		protected override void OnDestroy(WebGpuCanvasContext context) { }

		protected override void RenderOverride(WebGpuCanvasContext context)
		{
			if (!DeviceDestroyed)
			{
				context.Api.DeviceDestroy(context.Device);
				DeviceDestroyed = true;
			}
		}
	}

	private sealed unsafe class ClearingWebGpuCanvasElement : WebGpuCanvasElement
	{
		public WebGpuColor ClearColor { get; set; } = new(0, 0, 1, 1);

		public int InitCount { get; private set; }

		public int DestroyCount { get; private set; }

		public int RenderCount { get; private set; }

		public bool UnavailableReported { get; private set; }

		protected override void Init(WebGpuCanvasContext context) => InitCount++;

		protected override void OnDestroy(WebGpuCanvasContext context) => DestroyCount++;

		protected override void OnWebGpuUnavailable() => UnavailableReported = true;

		protected override void RenderOverride(WebGpuCanvasContext context)
		{
			var wgpu = context.Api;
			var encoder = wgpu.DeviceCreateCommandEncoder(context.Device, null);
			var attachment = new RenderPassColorAttachment
			{
				View = context.TargetView,
				DepthSlice = uint.MaxValue,
				LoadOp = LoadOp.Clear,
				StoreOp = StoreOp.Store,
				ClearValue = ClearColor,
			};
			var descriptor = new RenderPassDescriptor { ColorAttachmentCount = 1, ColorAttachments = &attachment };
			var pass = wgpu.CommandEncoderBeginRenderPass(encoder, &descriptor);
			wgpu.RenderPassEncoderEnd(pass);
			wgpu.RenderPassEncoderRelease(pass);

			var commands = wgpu.CommandEncoderFinish(encoder, null);
			wgpu.QueueSubmit(context.Queue, 1, &commands);
			wgpu.CommandBufferRelease(commands);
			wgpu.CommandEncoderRelease(encoder);

			RenderCount++;
		}
	}
}
