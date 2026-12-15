#nullable enable

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Foundation;
using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	// A single set of stores backs every locality, as the UnoApplicationData suite always did.
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => ApplicationDataLocality.Local;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality) => new UserDefaultsStoreProvider();
}

/// <summary>
/// Keeps every container in an <see cref="NSUserDefaults"/> suite of its own.
/// </summary>
internal sealed class UserDefaultsStoreProvider : SettingsStoreProvider
{
	internal override ISettingsStore OpenRoot() => new UserDefaultsStore(UnoUserDefaults.Instance, UnoUserDefaults.SuiteName);

	internal override ISettingsStore OpenIndex() => OpenContainer("Index");

	internal override ISettingsStore OpenContainer(string id)
	{
		var suiteName = GetSuiteName(id);

		return new UserDefaultsStore(new NSUserDefaults(suiteName, NSUserDefaultsType.SuiteName), suiteName);
	}

	internal override void DeleteContainer(string id)
	{
		var suiteName = GetSuiteName(id);
		using NSUserDefaults defaults = new(suiteName, NSUserDefaultsType.SuiteName);

		defaults.RemovePersistentDomain(suiteName);
		defaults.Synchronize();
	}

	private static string GetSuiteName(string id) => UnoUserDefaults.SuiteName + "." + id;

	private sealed class UserDefaultsStore : ISettingsStore
	{
		private readonly NSUserDefaults _defaults;
		private readonly string _suiteName;

		internal UserDefaultsStore(NSUserDefaults defaults, string suiteName)
		{
			_defaults = defaults;
			_suiteName = suiteName;
		}

		// The keys the suite itself owns. The defaults object would also answer for the application and
		// global domains, which are part of its search list.
		private NSDictionary? Domain => _defaults.PersistentDomainForName(_suiteName);

		public int Count => (int)(Domain?.Count ?? 0);

		public bool ContainsKey(string key) => Domain?.ContainsKey((NSString)key) ?? false;

		public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
		{
			value = Domain is { } domain && domain.TryGetValue((NSString)key, out var nativeValue)
				? nativeValue?.ToString()
				: null;

			return value is not null;
		}

		public IReadOnlyCollection<string> GetKeys()
		{
			List<string> keys = new();

			if (Domain is { } domain)
			{
				foreach (var nativeKey in domain.Keys)
				{
					if (nativeKey?.ToString() is { } key)
					{
						keys.Add(key);
					}
				}
			}

			return keys;
		}

		public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries()
		{
			List<KeyValuePair<string, string>> entries = new();

			if (Domain is { } domain)
			{
				foreach (var pair in domain)
				{
					if (pair.Key?.ToString() is { } key && pair.Value?.ToString() is { } value)
					{
						entries.Add(new(key, value));
					}
				}
			}

			return entries;
		}

		public void Set(string key, string value)
			=> _defaults.SetValueForKey((NSString)value, (NSString)key);

		public string GetOrAdd(string key, string value)
		{
			lock (_defaults)
			{
				if (TryGetValue(key, out var current))
				{
					return current;
				}

				Set(key, value);
				return value;
			}
		}

		public bool Remove(string key)
		{
			if (!ContainsKey(key))
			{
				return false;
			}

			_defaults.RemoveObject(key);
			_defaults.Synchronize();

			return true;
		}

		public void Remove(IReadOnlyCollection<string> keys)
		{
			foreach (var key in keys)
			{
				_defaults.RemoveObject(key);
			}

			_defaults.Synchronize();
		}

		// Drops the whole suite in one native call instead of marshaling a removal per key.
		public void Clear()
		{
			_defaults.RemovePersistentDomain(_suiteName);
			_defaults.Synchronize();
		}
	}
}
