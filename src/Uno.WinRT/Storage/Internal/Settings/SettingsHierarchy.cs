#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Windows.Storage;

namespace Uno.Storage.Internal;

/// <summary>
/// The tree of settings containers of one <see cref="ApplicationDataLocality"/>.
/// </summary>
/// <remarks>
/// The tree is kept in the index store as one entry per container, "Container:{id of the parent}/{name}",
/// whose value is the id of the container. An id is random and names the store that holds the settings.
/// <para>
/// A container is therefore deleted by removing its one entry, in a single write: its settings and the
/// containers below it can no longer be reached, and a container created later under the same name gets a new
/// id, so it never sees them again. What was left behind is removed afterwards. A "Deleted:{id}" entry, written
/// first, lets a later delete finish that when it was interrupted.
/// </para>
/// </remarks>
internal sealed class SettingsHierarchy
{
	internal const string RootId = "";

	private const string ContainerKeyPrefix = "Container:";
	private const string DeletedKeyPrefix = "Deleted:";
	private const char NameSeparator = '/';
	private const string VersionKey = "Version";

	private static readonly ConcurrentDictionary<ApplicationDataLocality, SettingsHierarchy> _instances = new();

	private readonly SettingsStoreProvider _provider;
	private readonly object _gate = new();
	private readonly Dictionary<string, ISettingsStore> _stores = new(StringComparer.Ordinal);

	private ISettingsStore? _index;
	private int _deleteGeneration;

	internal SettingsHierarchy(SettingsStoreProvider provider)
	{
		_provider = provider;
	}

	internal static SettingsHierarchy GetForLocality(ApplicationDataLocality locality)
		=> _instances.GetOrAdd(
			SettingsStoreProvider.GetBackingLocality(locality),
			static backingLocality => new SettingsHierarchy(SettingsStoreProvider.Create(backingLocality)));

	internal ISettingsStore Index
	{
		get
		{
			lock (_gate)
			{
				return _index ??= _provider.OpenIndex();
			}
		}
	}

	internal uint Version
	{
		get => Index.TryGetValue(VersionKey, out var value) && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
			? version
			: 0;
		set => Index.Set(VersionKey, value.ToString(CultureInfo.InvariantCulture));
	}

	/// <summary>
	/// The index key of the container named <paramref name="name"/> in the container <paramref name="parentId"/>.
	/// </summary>
	internal static string GetKey(string parentId, string name)
		// Escaping leaves ASCII only, which every native store keeps intact.
		=> ContainerKeyPrefix + parentId + NameSeparator + Uri.EscapeDataString(name);

	internal ISettingsStore GetStore(string id)
	{
		lock (_gate)
		{
			if (!_stores.TryGetValue(id, out var store))
			{
				store = id.Length == 0 ? _provider.OpenRoot() : _provider.OpenContainer(id);
				_stores.Add(id, store);
			}

			return store;
		}
	}

	/// <summary>
	/// Gets the id of a container, when it is part of the tree.
	/// </summary>
	internal string? Find(string key)
		=> Index.TryGetValue(key, out var id) ? id : null;

	/// <summary>
	/// Gets the id of a container, adding the container to the tree when it is not part of it.
	/// </summary>
	internal string GetOrCreate(string key)
	{
		if (Find(key) is { } existingId)
		{
			return existingId;
		}

		var id = Index.GetOrAdd(key, Guid.NewGuid().ToString("N"));

		// A store that is full, as local storage can be, drops the entry: the container would then look deleted.
		if (Find(key) != id)
		{
			throw new IOException("The settings container could not be saved.");
		}

		return id;
	}

	/// <summary>
	/// Whether the container <paramref name="id"/> is still the one <paramref name="key"/> names.
	/// </summary>
	/// <param name="acrossProcesses">
	/// Whether to also notice a container another process of the app deleted, which takes reading the index.
	/// Without it, the index is read again only after this process deleted a container.
	/// </param>
	internal bool IsCurrent(string key, string id, ref int verifiedGeneration, bool acrossProcesses)
	{
		if (id.Length == 0)
		{
			return true;
		}

		var generation = Volatile.Read(ref _deleteGeneration);

		if (verifiedGeneration == generation && !(acrossProcesses && _provider.IsSharedAcrossProcesses))
		{
			return true;
		}

		if (Find(key) != id)
		{
			return false;
		}

		verifiedGeneration = generation;
		return true;
	}

	internal List<KeyValuePair<string, string>> GetChildren(string id)
	{
		var prefix = ContainerKeyPrefix + id + NameSeparator;
		List<KeyValuePair<string, string>> children = new();

		foreach (var (key, childId) in Index.GetEntries())
		{
			if (key.StartsWith(prefix, StringComparison.Ordinal))
			{
				children.Add(new(Uri.UnescapeDataString(key.Substring(prefix.Length)), childId));
			}
		}

		return children;
	}

	/// <summary>
	/// Removes a container, the containers below it and all their settings.
	/// </summary>
	internal void Delete(string key)
	{
		var index = Index;

		if (!index.TryGetValue(key, out var id))
		{
			return;
		}

		index.Set(DeletedKeyPrefix + id, "");

		if (!index.Remove(key))
		{
			return;
		}

		Interlocked.Increment(ref _deleteGeneration);

		RemoveUnreachable();
	}

	/// <summary>
	/// Removes the stores and the index entries of the containers that no longer have a path to the root.
	/// </summary>
	private void RemoveUnreachable()
	{
		lock (_gate)
		{
			var index = Index;
			Dictionary<string, List<KeyValuePair<string, string>>> entriesByParent = new(StringComparer.Ordinal);
			HashSet<string> deletedIds = new(StringComparer.Ordinal);

			foreach (var (key, id) in index.GetEntries())
			{
				if (key.StartsWith(DeletedKeyPrefix, StringComparison.Ordinal))
				{
					deletedIds.Add(key.Substring(DeletedKeyPrefix.Length));
					continue;
				}

				if (!key.StartsWith(ContainerKeyPrefix, StringComparison.Ordinal))
				{
					continue;
				}

				var parentId = key.Substring(ContainerKeyPrefix.Length, key.IndexOf(NameSeparator, ContainerKeyPrefix.Length) - ContainerKeyPrefix.Length);

				if (!entriesByParent.TryGetValue(parentId, out var entries))
				{
					entriesByParent.Add(parentId, entries = new());
				}

				entries.Add(new(key, id));
			}

			Stack<string> reachable = new();
			reachable.Push(RootId);

			List<string> obsoleteKeys = new();

			while (reachable.TryPop(out var id))
			{
				// Marked as deleted by a delete that stopped before it removed the container: it still exists.
				if (deletedIds.Remove(id))
				{
					obsoleteKeys.Add(DeletedKeyPrefix + id);
				}

				if (entriesByParent.Remove(id, out var children))
				{
					foreach (var (_, childId) in children)
					{
						reachable.Push(childId);
					}
				}
			}

			foreach (var id in deletedIds)
			{
				_stores.Remove(id);
				_provider.DeleteContainer(id);
				obsoleteKeys.Add(DeletedKeyPrefix + id);
			}

			foreach (var entries in entriesByParent.Values)
			{
				foreach (var (key, id) in entries)
				{
					_stores.Remove(id);
					_provider.DeleteContainer(id);
					obsoleteKeys.Add(key);
				}
			}

			// Last, so that an interruption leaves the entries for a later delete to find.
			index.Remove(obsoleteKeys);
		}
	}
}
