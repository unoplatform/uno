#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Uno.Storage.Internal;
using Windows.Foundation.Collections;

namespace Windows.Storage;

/// <summary>
/// Represents a container for app settings. The methods and properties of this class support
/// creating, deleting, enumerating, and traversing the container hierarchy.
/// </summary>
public sealed partial class ApplicationDataContainer
{
	// The limit Windows applies.
	private const int MaxNameLength = 255;

	// What Windows reports when opening a container that does not exist.
	private const int ContainerNotFoundHResult = unchecked((int)0x800710D8);

	private readonly SettingsHierarchy _hierarchy;

	// What names this container in the tree, and the id of the container it named when this object was created.
	// As on Windows, an object whose container was deleted stays invalid when a container of that name is created again.
	private readonly string _key;
	private readonly string _id;

	private ApplicationDataContainerSettings? _values;
	private int _verifiedGeneration = -1;

	internal ApplicationDataContainer(string name, ApplicationDataLocality locality)
		: this(SettingsHierarchy.GetForLocality(locality), "", SettingsHierarchy.RootId, name, locality)
	{
	}

	internal ApplicationDataContainer(SettingsHierarchy hierarchy, string key, string id, string name, ApplicationDataLocality locality)
	{
		_hierarchy = hierarchy;
		_key = key;
		_id = id;
		Name = name;
		Locality = locality;
	}

	/// <summary>
	/// Gets the type (local or roaming) of the app data store that is associated with the current settings container.
	/// </summary>
	public ApplicationDataLocality Locality { get; }

	/// <summary>
	/// Gets the name of the current settings container.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// Gets an object that represents the settings in this settings container.
	/// </summary>
	public IPropertySet Values => _values ??= new ApplicationDataContainerSettings(this);

	/// <summary>
	/// Gets the child settings containers of this settings container.
	/// </summary>
	public IReadOnlyDictionary<string, ApplicationDataContainer> Containers
	{
		get
		{
			Dictionary<string, ApplicationDataContainer> containers = new(StringComparer.Ordinal);

			foreach (var (name, id) in _hierarchy.GetChildren(_id))
			{
				containers[name] = new(_hierarchy, SettingsHierarchy.GetKey(_id, name), id, name, Locality);
			}

			return containers;
		}
	}

	/// <summary>
	/// The store to read from. As on Windows, reading from a container that was deleted fails.
	/// </summary>
	/// <remarks>
	/// A container another process of the app deleted is not noticed here, and reads as empty: noticing it
	/// would cost reading the index on every read.
	/// </remarks>
	internal ISettingsStore Store
	{
		get
		{
			if (!_hierarchy.IsCurrent(_key, _id, ref _verifiedGeneration, acrossProcesses: false))
			{
				throw CreateDeletedException();
			}

			return _hierarchy.GetStore(_id);
		}
	}

	/// <summary>
	/// Creates or opens the specified settings container in the current settings container.
	/// </summary>
	/// <param name="name">The name of the container.</param>
	/// <param name="disposition">One of the enumeration values.</param>
	/// <returns>The settings container.</returns>
	public ApplicationDataContainer CreateContainer(string name, ApplicationDataCreateDisposition disposition)
	{
		ValidateContainerName(name);

		var key = SettingsHierarchy.GetKey(_id, name);
		string? id;

		if (disposition == ApplicationDataCreateDisposition.Existing)
		{
			id = _hierarchy.Find(key) ?? throw new COMException($"The settings container '{name}' does not exist.", ContainerNotFoundHResult);
		}
		else
		{
			id = _hierarchy.Find(key);

			if (id is null)
			{
				EnsureExists();
				id = _hierarchy.GetOrCreate(key);
			}
		}

		return new(_hierarchy, key, id, name, Locality);
	}

	/// <summary>
	/// Deletes the specified settings container, its subcontainers, and all application settings in the hierarchy.
	/// </summary>
	/// <param name="name">The name of the settings container.</param>
	public void DeleteContainer(string name)
	{
		ValidateContainerName(name);

		// A container that does not exist is not an error, as on Windows.
		_hierarchy.Delete(SettingsHierarchy.GetKey(_id, name));
	}

	/// <summary>
	/// Rejects a change to a container that was deleted, which would otherwise leave settings nothing can reach.
	/// </summary>
	internal void EnsureExists()
	{
		if (!_hierarchy.IsCurrent(_key, _id, ref _verifiedGeneration, acrossProcesses: true))
		{
			throw CreateDeletedException();
		}
	}

	private InvalidOperationException CreateDeletedException()
		=> new($"The settings container '{Name}' was deleted.");

	private static void ValidateContainerName(string name)
	{
		ArgumentNullException.ThrowIfNull(name);

		// Windows reads a backslash as a separator and creates the containers of the path it makes.
		if (name.Length == 0 || name.Length > MaxNameLength || name.Contains('\\'))
		{
			throw new ArgumentException($"'{name}' is not a valid settings container name.", nameof(name));
		}
	}
}
