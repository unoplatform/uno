#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Uno.Storage.Internal;
using Windows.Foundation.Collections;

namespace Windows.Storage;

/// <summary>
/// Provides access to the settings in a settings container. The ApplicationDataContainer.Values
/// property returns an object that can be cast to this type.
/// </summary>
/// <remarks>
/// Every member reads from the store of its container when it is called. A setting whose stored value can not
/// be read back keeps its key and reads as <see langword="null"/>.
/// </remarks>
public sealed partial class ApplicationDataContainerSettings : IPropertySet, IObservableMap<string, object>, IDictionary<string, object>, IEnumerable<KeyValuePair<string, object>>
{
	private readonly ApplicationDataContainer _container;

	internal ApplicationDataContainerSettings(ApplicationDataContainer container)
	{
		_container = container;
	}

	/// <summary>
	/// Occurs when the map changes.
	/// </summary>
	public event MapChangedEventHandler<string, object>? MapChanged;

	private ISettingsStore Store => _container.Store;

	public object this[string key]
	{
		get
		{
			ArgumentNullException.ThrowIfNull(key);

			return (Store.TryGetValue(key, out var value) ? DataTypeSerializer.Deserialize(value) : null)!;
		}
		set
		{
			ArgumentNullException.ThrowIfNull(key);

			if (value is null)
			{
				Remove(key);
				return;
			}

			Set(key, value);
		}
	}

	public int Count => Store.Count;

	public bool IsReadOnly => false;

	public ICollection<string> Keys
	{
		get
		{
			var storeKeys = Store.GetKeys();
			var keys = new string[storeKeys.Count];

			if (storeKeys is ICollection<string> collection)
			{
				collection.CopyTo(keys, 0);
				return keys;
			}

			var index = 0;

			foreach (var key in storeKeys)
			{
				keys[index++] = key;
			}

			return keys;
		}
	}

	public ICollection<object> Values
	{
		get
		{
			var entries = Store.GetEntries();
			var values = new object[entries.Count];
			var index = 0;

			foreach (var (_, value) in entries)
			{
				values[index++] = DataTypeSerializer.Deserialize(value)!;
			}

			return values;
		}
	}

	public void Add(string key, object value)
	{
		if (ContainsKey(key))
		{
			throw new ArgumentException("An item with the same key has already been added.");
		}

		if (value is not null)
		{
			Set(key, value);
		}
	}

	public void Add(KeyValuePair<string, object> item)
		=> Add(item.Key, item.Value);

	public bool Contains(KeyValuePair<string, object> item)
		=> TryGetValue(item.Key, out var value) && Equals(value, item.Value);

	public bool ContainsKey(string key)
	{
		ArgumentNullException.ThrowIfNull(key);

		return Store.ContainsKey(key);
	}

	public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
	{
		ArgumentNullException.ThrowIfNull(array);
		ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(arrayIndex, array.Length);

		var entries = Store.GetEntries();

		if (array.Length - arrayIndex < entries.Count)
		{
			throw new ArgumentException("The number of elements in the source dictionary is greater than the available space from arrayIndex to the end of the destination array.");
		}

		foreach (var (key, value) in entries)
		{
			array[arrayIndex++] = new(key, DataTypeSerializer.Deserialize(value)!);
		}
	}

	public bool Remove(string key)
	{
		ArgumentNullException.ThrowIfNull(key);

		if (!Store.Remove(key))
		{
			return false;
		}

		MapChanged?.Invoke(this, new MapChangedEventArgs(CollectionChange.ItemRemoved, key));
		return true;
	}

	// As on Windows, the value of the pair is not compared.
	public bool Remove(KeyValuePair<string, object> item) => Remove(item.Key);

	public bool TryGetValue(string key, [MaybeNullWhen(false)] out object value)
	{
		ArgumentNullException.ThrowIfNull(key);

		if (Store.TryGetValue(key, out var serializedValue))
		{
			value = DataTypeSerializer.Deserialize(serializedValue)!;
			return true;
		}

		value = null;
		return false;
	}

	/// <summary>
	/// Removes all related application settings.
	/// </summary>
	/// <remarks>
	/// Only the settings of this container are removed. Its child containers are removed through
	/// <see cref="ApplicationDataContainer.DeleteContainer(string)"/>.
	/// </remarks>
	public void Clear()
	{
		Store.Clear();
		MapChanged?.Invoke(this, new MapChangedEventArgs(CollectionChange.Reset, null!));
	}

	public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
	{
		foreach (var (key, value) in Store.GetEntries())
		{
			yield return new(key, DataTypeSerializer.Deserialize(value)!);
		}
	}

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	private void Set(string key, object value)
	{
		var serializedValue = DataTypeSerializer.Serialize(value);

		_container.EnsureExists();

		var store = Store;

		// Whether the key is new only matters to a listener, so the extra read is skipped without one.
		var handler = MapChanged;
		var change = handler is not null && store.ContainsKey(key) ? CollectionChange.ItemChanged : CollectionChange.ItemInserted;

		store.Set(key, serializedValue);

		handler?.Invoke(this, new MapChangedEventArgs(change, key));
	}
}
