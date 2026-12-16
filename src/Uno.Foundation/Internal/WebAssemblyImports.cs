#nullable enable

using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Uno.Foundation;

/// <remarks>
/// Property reads through <see cref="JSHost.GlobalThis"/> instead of evaluated script strings, so the
/// runtime works under a Content-Security-Policy that doesn't allow 'unsafe-eval'.
/// </remarks>
internal static class WebAssemblyImports
{
	[SupportedOSPlatform("browser")]
	internal static string GetLocationHref() => GetGlobalString("location", "href");

	[SupportedOSPlatform("browser")]
	internal static string GetLocationProtocol() => GetGlobalString("location", "protocol");

	[SupportedOSPlatform("browser")]
	internal static string GetLocationHostname() => GetGlobalString("location", "hostname");

	[SupportedOSPlatform("browser")]
	internal static string GetLocationPort() => GetGlobalString("location", "port");

	[SupportedOSPlatform("browser")]
	internal static string GetNavigatorUserAgent() => GetGlobalString("navigator", "userAgent");

	[SupportedOSPlatform("browser")]
	internal static string GetNavigatorPlatform() => GetGlobalString("navigator", "platform");

	[SupportedOSPlatform("browser")]
	internal static int GetNavigatorMaxTouchPoints()
	{
		using var navigator = JSHost.GlobalThis.GetPropertyAsJSObject("navigator");
		return navigator is not null && navigator.HasProperty("maxTouchPoints")
			? navigator.GetPropertyAsInt32("maxTouchPoints")
			: 0;
	}

	[SupportedOSPlatform("browser")]
	private static string GetGlobalString(string objectName, string propertyName)
	{
		using var obj = JSHost.GlobalThis.GetPropertyAsJSObject(objectName);
		return obj?.GetPropertyAsString(propertyName) ?? "";
	}
}
