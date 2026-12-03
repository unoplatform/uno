#nullable enable

using System;
using Windows.ApplicationModel.Core;

namespace Uno.UI.Runtime.Uwp.Interop;

public static class UwpCoreApplication
{
	/// <summary>
	/// Runs the UWP view and calls <paramref name="run"/> on the view thread once the <c>CoreWindow</c> is
	/// active. <paramref name="run"/> is expected to block for the app's lifetime, typically by building and
	/// running the Uno host: <c>UnoPlatformHostBuilder.Create().App(...).UseUwp(adapter).Build().Run()</c>.
	/// </summary>
	public static void Run(Action<IUwpCoreWindowAdapter> run)
	{
		ArgumentNullException.ThrowIfNull(run);

		CoreApplication.Run(new UwpFrameworkViewSource(run));
	}
}
