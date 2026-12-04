using System;
using Uno.UI.Runtime;
using Uno.UI.Runtime.Linux;

namespace Uno.UI.Hosting;

public static class HostBuilder
{
	public static IUnoPlatformHostBuilder UseLinuxFrameBuffer(this IUnoPlatformHostBuilder builder)
	{
		builder.AddHostBuilder(() => new FramebufferHostBuilder());
		LinuxPasswordVaultExtension.Register();
		return builder;
	}

	public static IUnoPlatformHostBuilder UseLinuxFrameBuffer(this IUnoPlatformHostBuilder builder, Action<FramebufferHostBuilder> action)
	{
		// Eager: AddHostBuilder defers the callback, so a null would only fault when the host is built.
		ArgumentNullException.ThrowIfNull(action);

		builder.AddHostBuilder(() =>
		{
			var fbBuilder = new FramebufferHostBuilder();
			if (((IPlatformHostBuilder)fbBuilder).IsSupported)
			{
				action.Invoke(fbBuilder);
			}
			return fbBuilder;
		});
		LinuxPasswordVaultExtension.Register();

		return builder;
	}
}
