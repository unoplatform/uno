#nullable enable

using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;

namespace Uno.UI.Xaml.Controls;

/// <remarks>
/// The portable half of the environment surface: every host can name the browser engine it drives and the
/// folder it stores browsing data in. The multi-process members live in <see cref="ISupportsWebViewProcessInfo"/>
/// because a WebKit-based host has a single web process it cannot enumerate the way Chromium reports its helpers.
/// </remarks>
internal interface ISupportsWebViewEnvironmentInfo
{
	string BrowserVersionString { get; }

	string UserDataFolder { get; }
}

/// <remarks>
/// The Chromium-shaped half of the environment surface. Only a host that drives a multi-process browser whose
/// helpers are addressable can answer these, so they are kept apart from the portable pair above.
/// </remarks>
internal interface ISupportsWebViewProcessInfo
{
	string FailureReportFolderPath { get; }

	uint BrowserProcessId { get; }

	IReadOnlyList<CoreWebView2ProcessInfo> GetProcessInfos();
}
