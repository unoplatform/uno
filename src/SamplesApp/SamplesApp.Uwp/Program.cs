#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Uno.UI.Composition.Managed;
using Uno.UI.Composition.Skia;
using Uno.UI.Composition.WebGpu;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Uwp;
using Uno.UI.Runtime.Uwp.Interop;

namespace SamplesApp.Uwp;

public static class Program
{
	[MTAThread]
	public static void Main()
	{
		// The SamplesApp payload isn't in this head's deps.json, so the default context can't find it on its own.
		AssemblyLoadContext.Default.Resolving += ResolveFromAppDirectory;

		UwpCoreApplication.Run(Run);
	}

	// No Windows.* type is named here: both Uno's and the WinRT projections are in scope in this head.
	private static void Run(IUwpCoreWindowAdapter adapter)
	{
		var logPath = Path.Combine(adapter.ApplicationDataRootPath, "LocalState", "uno.log");
		AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(logPath, $"Unhandled: {e.ExceptionObject}");

		try
		{
			adapter = LaunchArgumentsOverride.Apply(adapter, Path.Combine(adapter.ApplicationDataRootPath, "LocalState", "launch-arguments.txt"));
			Log(logPath, $"Starting on {adapter.DeviceFamily} / {adapter.DeviceForm}, arguments \"{adapter.LaunchArguments}\"");
			RunUno(adapter);
		}
		catch (Exception ex)
		{
			Log(logPath, $"Failed: {ex}");
			throw;
		}
	}

	// Kept apart so a missing assembly surfaces inside Run's try/catch rather than while jitting Run.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void RunUno(IUwpCoreWindowAdapter adapter)
	{
		App.ConfigureLogging();

		var builder = UnoPlatformHostBuilder.Create().App(() => new App());
		if (IsWebGpuRequested(adapter))
		{
			// The samples label their renderer from this variable (wrong only if WebGPU then falls back to Skia).
			Environment.SetEnvironmentVariable("UNO_WEBGPU", "1");
			// WebGPU where the console has it, else Skia; WebGPU flattens geometry, so both use the managed engine.
			builder
				.GraphicsBackend(WebGpuBackend.CreateGraphicsProvider())
				.GraphicsBackend(SkiaBackend.CreateGraphicsProvider())
				.GeometryFactory(ManagedBackend.CreateGeometryFactory());
		}
		else
		{
			builder
				.GraphicsBackend(SkiaBackend.CreateGraphicsProvider())
				.GeometryFactory(SkiaBackend.CreateGeometryFactory());
		}

		builder
			.FontProvider(SkiaBackend.CreateFontProvider())
			.ImageEncoderDecoder(SkiaBackend.CreateImageDecoder())
			.UseUwp(adapter)
			.Build()
			.Run();
	}

	// deploy-xbox.ps1 -WebGpu drops the flag file, as Device Portal can't set environment variables.
	private static bool IsWebGpuRequested(IUwpCoreWindowAdapter adapter)
		=> File.Exists(Path.Combine(adapter.ApplicationDataRootPath, "LocalState", "uno-webgpu"))
			|| Environment.GetEnvironmentVariable("UNO_WEBGPU") is "1" or "true";

	private static Assembly? ResolveFromAppDirectory(AssemblyLoadContext context, AssemblyName name)
	{
		var path = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
		return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
	}

	private static void Log(string path, string message)
	{
		try
		{
			File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
		}
		catch
		{
		}
	}
}
