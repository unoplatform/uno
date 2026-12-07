#nullable enable

using System;
using System.IO;

using Uno.UI.Xaml.Controls;

namespace Uno.UI.WebView.X11;

/// <remarks>
/// Only the portable half of the environment surface is answered here: the browser version comes from the
/// WebKitGTK library actually loaded, and the "user data folder" is the WebKit data directory this host
/// already keeps cookies and local storage in. The multi-process members are left unimplemented because
/// WebKitGTK reports no addressable helper processes through this binding.
/// </remarks>
public partial class X11NativeWebView
{
	public string BrowserVersionString
	{
		get
		{
			try
			{
				return $"{WebKit.Global.MajorVersion}.{WebKit.Global.MinorVersion}.{WebKit.Global.MicroVersion}";
			}
			catch (Exception)
			{
				return "unknown";
			}
		}
	}

	public string UserDataFolder
	{
		get
		{
			var baseFolder = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
			if (string.IsNullOrEmpty(baseFolder))
			{
				baseFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
			}

			return Path.Combine(baseFolder, "uno", "webview");
		}
	}
}
