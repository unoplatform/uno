#nullable enable

using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;
using Uno.Extensions.System;

namespace Uno.UI.Runtime.Uwp.Extensions;

internal sealed class UwpLauncherExtension(IUwpCoreWindowAdapter adapter) : ILauncherExtension
{
	public Task<bool> LaunchUriAsync(Uri uri) => adapter.LaunchUriAsync(uri.OriginalString);

	public Task<bool> LaunchFileAsync(IStorageFile file) => adapter.LaunchFileAsync(file.Path);

	// UWP can't tell without launching; let the launch itself report failure.
	public Task<LaunchQuerySupportStatus> QueryUriSupportAsync(Uri uri, LaunchQuerySupportType launchQuerySupportType)
		=> Task.FromResult(LaunchQuerySupportStatus.Available);
}
