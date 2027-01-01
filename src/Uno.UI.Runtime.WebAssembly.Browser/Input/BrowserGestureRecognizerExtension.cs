#nullable enable

using Microsoft.UI.Input;
using Uno.UI.Helpers;

namespace Uno.UI.Runtime.WebAssembly.Browser;

internal sealed class BrowserGestureRecognizerExtension : IGestureRecognizerExtension
{
	public static BrowserGestureRecognizerExtension Instance { get; } = new();

	// Browsers don't expose the system setting, so use the default of the mobile OS hosting the browser.
	public ulong? MultiTapMaxDelayMicroseconds => DeviceTargetHelper.BrowserHost switch
	{
		BrowserHostPlatform.Android => 300_000,
		BrowserHostPlatform.iOS => 350_000,
		_ => null,
	};
}
