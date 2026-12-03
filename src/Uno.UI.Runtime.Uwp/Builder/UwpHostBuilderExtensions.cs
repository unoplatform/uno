#nullable enable

using System;
using Uno.UI.Runtime.Uwp;

namespace Uno.UI.Hosting;

// Uniquely named (not "HostBuilder") so it doesn't collide with the other Skia hosts' Uno.UI.Hosting.HostBuilder (CS0433).
public static class UwpHostBuilderExtensions
{
	/// <summary>
	/// Runs the app in a UWP <c>CoreWindow</c>, e.g. on Xbox. The <paramref name="adapter"/> comes from
	/// <c>UwpCoreApplication.Run</c> in <c>Uno.UI.Runtime.Uwp.Interop</c>.
	/// </summary>
	public static IUnoPlatformHostBuilder UseUwp(this IUnoPlatformHostBuilder builder, IUwpCoreWindowAdapter adapter, Action<UwpHostBuilder>? configure = null)
	{
		// Eager: AddHostBuilder defers the callback, so a null would only fault when the host is built.
		ArgumentNullException.ThrowIfNull(adapter);

		builder.AddHostBuilder(() =>
		{
			var uwpBuilder = new UwpHostBuilder(adapter);
			configure?.Invoke(uwpBuilder);
			return uwpBuilder;
		});

		return builder;
	}
}
