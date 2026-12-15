#nullable enable

namespace Uno.Storage.Internal;

internal sealed class InMemorySettingsStoreProvider : SettingsStoreProvider
{
	internal override ISettingsStore OpenRoot() => new InMemorySettingsStore();

	internal override ISettingsStore OpenIndex() => new InMemorySettingsStore();

	internal override ISettingsStore OpenContainer(string id) => new InMemorySettingsStore();

	internal override void DeleteContainer(string id)
	{
	}
}
