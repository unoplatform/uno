#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Uno.Foundation.Logging;
using Windows.Storage;

namespace Uno.Storage.Internal;

partial class SettingsStoreProvider
{
	internal static partial ApplicationDataLocality GetBackingLocality(ApplicationDataLocality locality) => locality;

	internal static partial SettingsStoreProvider Create(ApplicationDataLocality locality)
		=> new SettingsFileStoreProvider(ApplicationData.Current.GetSettingsFolderPath(), locality.ToString());
}

/// <summary>
/// Keeps every container in a settings file of its own.
/// </summary>
/// <remarks>
/// The root container stays in "{locality}.dat", where it has always been. The index and the other containers
/// are in the "{locality}.containers" folder next to it.
/// </remarks>
internal sealed class SettingsFileStoreProvider : SettingsStoreProvider
{
	private readonly string _rootPath;
	private readonly string _containersFolder;

	internal SettingsFileStoreProvider(string folder, string name)
	{
		_rootPath = Path.Combine(folder, name + ".dat");
		_containersFolder = Path.Combine(folder, name + ".containers");
	}

	internal override bool IsSharedAcrossProcesses => true;

	internal override ISettingsStore OpenRoot() => new SettingsFileStore(new SettingsFile(_rootPath));

	internal override ISettingsStore OpenIndex() => new SettingsFileStore(new SettingsFile(GetContainerPath("index")));

	internal override ISettingsStore OpenContainer(string id) => new SettingsFileStore(new SettingsFile(GetContainerPath(id)));

	internal override void DeleteContainer(string id)
	{
		var path = GetContainerPath(id);

		if (!File.Exists(path))
		{
			return;
		}

		// Emptied through the settings file first, which coordinates with the other instances of the app:
		// removing the file can fail while one of them has it open.
		new SettingsFile(path).Clear();

		try
		{
			File.Delete(path);

			// The lock, and what an interrupted write or a damaged file left next to it.
			foreach (var file in Directory.EnumerateFiles(_containersFolder, id + ".dat.*"))
			{
				File.Delete(file);
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"The emptied settings file {path} could not be removed: {e.Message}");
			}
		}
	}

	private string GetContainerPath(string id) => Path.Combine(_containersFolder, id + ".dat");

	private sealed class SettingsFileStore : ISettingsStore
	{
		private readonly SettingsFile _file;

		internal SettingsFileStore(SettingsFile file)
		{
			_file = file;
		}

		public int Count => _file.Values.Count;

		public bool ContainsKey(string key) => _file.Values.ContainsKey(key);

		public bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => _file.Values.TryGetValue(key, out value);

		// The settings file replaces its dictionary on every change, so the one it hands out is a snapshot.
		public IReadOnlyCollection<string> GetKeys() => (IReadOnlyCollection<string>)_file.Values.Keys;

		public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries() => _file.Values;

		public void Set(string key, string value) => _file.Set(key, value);

		public string GetOrAdd(string key, string value) => _file.GetOrAdd(key, value);

		public bool Remove(string key) => _file.Remove(key);

		public void Remove(IReadOnlyCollection<string> keys) => _file.Remove(keys);

		public void Clear() => _file.Clear();
	}
}
