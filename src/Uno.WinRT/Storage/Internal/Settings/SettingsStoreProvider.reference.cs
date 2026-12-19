#nullable enable

using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => locality;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality) => new InMemorySettingsStoreProvider();
}
