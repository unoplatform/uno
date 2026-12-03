#nullable enable

using Uno.ApplicationModel.Core;

namespace Uno.UI.Runtime.Uwp.Extensions;

internal sealed class UwpCoreApplicationExtension(IUwpCoreWindowAdapter adapter) : ICoreApplicationExtension
{
	public bool CanExit => true;

	public void Exit() => adapter.Exit();
}
