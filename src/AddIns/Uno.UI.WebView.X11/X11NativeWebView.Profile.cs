#nullable enable

using System;

using Microsoft.Web.WebView2.Core;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.WebView.X11;

/// <remarks>
/// The profile is a facade: this host keeps one WebKit data directory per process, so every member here
/// describes that single unnamed, non-private profile.
/// <para>
/// <see cref="PreferredColorScheme"/> is remembered and reported back, but it does not repaint the page:
/// WebKitGTK derives the CSS <c>prefers-color-scheme</c> media query from the GTK theme of the process, and
/// exposes no per-view switch. Hosts that rely on this value to steer a page's own theme get the value they
/// set and no visual change — a limitation of the backend, not a placeholder.
/// </para>
/// </remarks>
public partial class X11NativeWebView : ISupportsWebViewProfile
{
	private string? _defaultDownloadFolderPath;

	private CoreWebView2PreferredColorScheme _preferredColorScheme = CoreWebView2PreferredColorScheme.Auto;


	/// <summary>This host never requests a named profile, so the name is empty.</summary>
	public string ProfileName => string.Empty;


	/// <summary>The data folder the host already keeps cookies and local storage in.</summary>
	public string ProfilePath => ((ISupportsWebViewEnvironmentInfo)this).UserDataFolder;


	/// <summary>The host always runs a persistent profile.</summary>
	public bool IsInPrivateModeEnabled => false;


	/// <summary>Defaults to the profile folder, matching a browser that downloads next to its profile.</summary>
	public string DefaultDownloadFolderPath
	{
		get => _defaultDownloadFolderPath ?? ProfilePath;
		set => _defaultDownloadFolderPath = value ?? throw new ArgumentNullException(nameof(value));
	}


	/// <summary>Remembered only; see the remarks on this class.</summary>
	public CoreWebView2PreferredColorScheme PreferredColorScheme
	{
		get => _preferredColorScheme;
		set => _preferredColorScheme = value;
	}
}
