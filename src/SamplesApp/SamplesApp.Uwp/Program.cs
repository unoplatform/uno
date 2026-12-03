#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Uno.UI.Composition.Skia;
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

		UnoPlatformHostBuilder.Create()
			.App(() => new App())
			.GraphicsBackend(SkiaBackend.CreateGraphicsProvider())
			.FontProvider(SkiaBackend.CreateFontProvider())
			.ImageEncoderDecoder(SkiaBackend.CreateImageDecoder())
			.GeometryFactory(SkiaBackend.CreateGeometryFactory())
			.UseUwp(adapter)
			.Build()
			.Run();
	}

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
