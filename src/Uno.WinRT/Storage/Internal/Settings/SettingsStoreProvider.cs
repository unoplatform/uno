#nullable enable

using Windows.Storage;

namespace Uno.Storage.Internal;

/// <summary>
/// Opens the native stores that hold the settings of one <see cref="ApplicationDataLocality"/>.
/// </summary>
/// <remarks>
/// Every container has a store of its own, opened the first time the container is used. This is the layout of
/// the settings hive on Windows, where a container is a registry key: a container that is never opened costs
/// nothing, and the application's keys share their store with nothing else.
/// </remarks>
internal abstract partial class SettingsStoreProvider
{
	/// <summary>
	/// Maps a locality to the one whose stores back it, for the targets that keep a single set of stores.
	/// </summary>
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality);

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality);

	/// <summary>
	/// Whether other processes of the app can change the stores while this one runs.
	/// </summary>
	internal virtual bool IsSharedAcrossProcesses => false;

	/// <summary>
	/// The store of the root container, at the location it has always had.
	/// </summary>
	internal abstract ISettingsStore OpenRoot();

	/// <summary>
	/// The store of what Uno Platform keeps for itself: the list of containers and the application data version.
	/// </summary>
	internal abstract ISettingsStore OpenIndex();

	internal abstract ISettingsStore OpenContainer(string id);

	/// <summary>
	/// Removes the store of a container together with its content.
	/// </summary>
	internal abstract void DeleteContainer(string id);
}
