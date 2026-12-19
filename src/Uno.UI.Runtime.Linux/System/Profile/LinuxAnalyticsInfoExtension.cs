using Windows.System.Profile.Internal;

namespace Uno.UI.Runtime.Linux;

internal class LinuxAnalyticsInfoExtension : IAnalyticsInfoExtension
{
	public static LinuxAnalyticsInfoExtension Instance { get; } = new();

	private LinuxAnalyticsInfoExtension()
	{
	}

	public UnoDeviceForm GetDeviceForm() => UnoDeviceForm.Desktop;
}
