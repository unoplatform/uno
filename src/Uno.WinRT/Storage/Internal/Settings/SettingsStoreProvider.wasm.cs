#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using Uno.Foundation.Logging;
using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => locality;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality) => new LocalStorageStoreProvider(locality);
}

/// <summary>
/// Keeps every container under a local storage key prefix of its own.
/// </summary>
/// <remarks>
/// The root container keeps the "UnoApplicationDataContainer_{locality}_" prefix it has always had. The other
/// stores replace the locality with "{locality}.{id}", which that prefix does not match.
/// </remarks>
internal sealed partial class LocalStorageStoreProvider : SettingsStoreProvider
{
	private const string LegacyFileName = ".UWPAppSettings";
	private const string LegacyFileImportedKey = "LegacyFileImported";

	private readonly ApplicationDataLocality _locality;
	private readonly string _rootName;

	private ISettingsStore? _index;

	internal LocalStorageStoreProvider(ApplicationDataLocality locality)
	{
		_locality = locality;
		_rootName = locality.ToString();
	}

	internal override ISettingsStore OpenRoot()
	{
		LocalStorageStore root = new(_rootName);

		ImportLegacyFile(root);

		return root;
	}

	internal override ISettingsStore OpenIndex() => _index ??= OpenContainer("Index");

	internal override ISettingsStore OpenContainer(string id) => new LocalStorageStore(_rootName + "." + id);

	internal override void DeleteContainer(string id) => NativeMethods.Clear(_rootName + "." + id);

	/// <summary>
	/// Imports, once, the settings file written by the versions of Uno Platform that persisted settings to the
	/// virtual file system rather than to local storage.
	/// </summary>
	private void ImportLegacyFile(LocalStorageStore root)
	{
		var index = OpenIndex();

		if (index.ContainsKey(LegacyFileImportedKey))
		{
			return;
		}

		try
		{
			var folder = _locality switch
			{
				ApplicationDataLocality.Local => ApplicationData.Current.LocalFolder,
				ApplicationDataLocality.Roaming => ApplicationData.Current.RoamingFolder,
				ApplicationDataLocality.LocalCache => ApplicationData.Current.LocalCacheFolder,
				ApplicationDataLocality.Temporary => ApplicationData.Current.TemporaryFolder,
				_ => null,
			};

			if (folder is not null && Path.Combine(folder.Path, LegacyFileName) is var filePath && File.Exists(filePath))
			{
				using BinaryReader reader = new(File.OpenRead(filePath));

				var count = reader.ReadInt32();

				for (var i = 0; i < count; i++)
				{
					var key = reader.ReadString();
					var value = reader.ReadString();

					// The file holds serialized values, stored as they are. A value written since then wins,
					// unless it is what earlier versions made of this one by serializing it a second time.
					if (!root.TryGetValue(key, out var current) || current == "System.String:" + value)
					{
						root.Set(key, value);
					}
				}
			}

			index.Set(LegacyFileImportedKey, "1");
		}
		catch (Exception e)
		{
			// Not flagged as imported, so the next launch tries again.
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"Failed to import the settings file of a previous version of Uno Platform for {_locality}", e);
			}
		}
	}

	private sealed class LocalStorageStore : ISettingsStore
	{
		private readonly string _name;

		internal LocalStorageStore(string name)
		{
			_name = name;
		}

		public int Count => NativeMethods.GetCount(_name);

		public bool ContainsKey(string key) => NativeMethods.ContainsKey(_name, key);

		public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
		{
			value = NativeMethods.TryGetValue(_name, key);

			return value is not null;
		}

		public IReadOnlyCollection<string> GetKeys() => NativeMethods.GetKeys(_name);

		public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries()
		{
			var flatEntries = NativeMethods.GetEntries(_name);
			var entries = new KeyValuePair<string, string>[flatEntries.Length / 2];

			for (var i = 0; i < entries.Length; i++)
			{
				entries[i] = new(flatEntries[2 * i], flatEntries[2 * i + 1]);
			}

			return entries;
		}

		public void Set(string key, string value)
		{
			if (!NativeMethods.SetValue(_name, key, value) && this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"The setting '{key}' could not be stored. The local storage quota of the origin may be exceeded.");
			}
		}

		public string GetOrAdd(string key, string value)
		{
			if (TryGetValue(key, out var current))
			{
				return current;
			}

			Set(key, value);
			return value;
		}

		public bool Remove(string key) => NativeMethods.Remove(_name, key);

		public void Remove(IReadOnlyCollection<string> keys)
		{
			foreach (var key in keys)
			{
				NativeMethods.Remove(_name, key);
			}
		}

		public void Clear() => NativeMethods.Clear(_name);
	}

	private static partial class NativeMethods
	{
		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.tryGetValue")]
		internal static partial string? TryGetValue(string locality, string key);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.setValue")]
		internal static partial bool SetValue(string locality, string key, string value);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.containsKey")]
		internal static partial bool ContainsKey(string locality, string key);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.getCount")]
		internal static partial int GetCount(string locality);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.getKeys")]
		[return: JSMarshalAs<JSType.Array<JSType.String>>]
		internal static partial string[] GetKeys(string locality);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.getEntries")]
		[return: JSMarshalAs<JSType.Array<JSType.String>>]
		internal static partial string[] GetEntries(string locality);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.clear")]
		internal static partial void Clear(string locality);

		[JSImport("globalThis.Windows.Storage.ApplicationDataContainer.remove")]
		internal static partial bool Remove(string locality, string key);
	}
}
