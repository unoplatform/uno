using System;
using System.Linq;
using System.Reflection;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

internal static class RuntimeTestsBackendHelper
{
	private static RuntimeTestBackends? _currentBackend;

	/// <summary>
	/// Returns the renderer the current run negotiated, or <see cref="RuntimeTestBackends.None"/> before
	/// negotiation.
	/// </summary>
	public static RuntimeTestBackends CurrentBackend
	{
		get
		{
			if (_currentBackend is { } cached)
			{
				return cached;
			}

			// Only a resolved backend is cached: a read before negotiation must not pin None for the rest of the run.
			var backend = GetCurrentBackend();
			if (backend != RuntimeTestBackends.None)
			{
				_currentBackend = backend;
			}

			return backend;
		}
	}

	/// <summary>Whether the WebGPU library in use is Dawn rather than wgpu-native.</summary>
	public static bool IsWebGpuDawn
	{
		get
		{
			if (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Uno.UI.Composition.WebGpu.Init") is not { } init)
			{
				return false;
			}

			// Read by name: a rename must fail the test, not silently report wgpu-native.
			var isDawn = init.GetType("Uno.UI.Composition.WebGpu.SilkCompat.WebGpuLoader")
				?.GetProperty("IsDawn", BindingFlags.Static | BindingFlags.NonPublic)
				?? throw new InvalidOperationException("WebGpuLoader.IsDawn was not found in Uno.UI.Composition.WebGpu.Init; update this lookup.");

			return isDawn.GetValue(null) is true;
		}
	}

	// The negotiated factory, not the environment variable that asked for it: a backend that fails to initialize
	// falls back, and a test conditioned on WebGPU must follow what actually rendered.
	private static RuntimeTestBackends GetCurrentBackend()
	{
#if __SKIA__
		try
		{
			// The main window's negotiated backend. There is no process-wide holder to ask: a factory belongs to
			// the window that negotiated it.
			var renderer = Private.Infrastructure.TestServices.WindowHelper.XamlRoot?.VisualTree.RootElement?.Visual.CompositionTarget?.Renderer;
			return renderer?.GetType().Assembly.GetName().Name switch
			{
				"Uno.UI.Composition.WebGpu" => RuntimeTestBackends.WebGpu,
				null => RuntimeTestBackends.None,
				_ => RuntimeTestBackends.Skia,
			};
		}
		catch (InvalidOperationException)
		{
			// Read before negotiation ran; no backend is in effect yet.
			return RuntimeTestBackends.None;
		}
#elif WINAPPSDK
		return RuntimeTestBackends.WinAppSdk;
#else
		return RuntimeTestBackends.None;
#endif
	}
}
