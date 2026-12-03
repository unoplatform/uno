#nullable enable

using System;
using System.IO;
using System.Runtime.CompilerServices;
using Uno.UI.Composition.Skia;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Uwp;
using Uno.UI.Runtime.Uwp.Interop;

namespace UwpHostSample.Head;

public static class Program
{
	[MTAThread]
	public static void Main() => UwpCoreApplication.Run(Run);

	// No Windows.* type is named here: both Uno's and the WinRT projections are in scope in this head.
	private static void Run(IUwpCoreWindowAdapter adapter)
	{
		var logPath = Path.Combine(adapter.ApplicationDataRootPath, "LocalState", "uno.log");
		AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(logPath, $"Unhandled: {e.ExceptionObject}");

		try
		{
			Log(logPath, $"Starting on {adapter.DeviceFamily} / {adapter.DeviceForm}");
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
