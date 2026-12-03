#nullable enable

using System;
using Windows.System.Profile.Internal;
using Uno.UI.Hosting;

namespace Uno.UI.Runtime.Uwp.Extensions;

internal sealed class UwpAnalyticsInfoExtension(IUwpCoreWindowAdapter adapter) : IAnalyticsInfoExtension
{
	public UnoDeviceForm GetDeviceForm()
		=> string.Equals(adapter.DeviceFamily, UwpHostBuilder.XboxDeviceFamily, StringComparison.OrdinalIgnoreCase)
			? UnoDeviceForm.GameConsole
			: UnoDeviceForm.Desktop;

	// The real value, so the usual UWP check (DeviceFamily == "Windows.Xbox") holds.
	public string? GetDeviceFamily() => adapter.DeviceFamily;
}
