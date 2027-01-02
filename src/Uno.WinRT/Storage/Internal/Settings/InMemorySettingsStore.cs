#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Uno.Storage.Internal;

/// <summary>
/// Settings that live only as long as the process, for the targets that have no store to persist them to.
/// </summary>
internal sealed class InMemorySettingsStore : ISettingsStore
{
	private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

	public int Count
	{
		get
		{
			lock (_values)
			{
				return _values.Count;
			}
		}
	}

	public bool ContainsKey(string key)
	{
		lock (_values)
		{
			return _values.ContainsKey(key);
		}
	}

	public bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
	{
		lock (_values)
		{
			return _values.TryGetValue(key, out value);
		}
	}

	public IReadOnlyCollection<string> GetKeys()
	{
		lock (_values)
		{
			return _values.Keys.ToArray();
		}
	}

	public IReadOnlyCollection<KeyValuePair<string, string>> GetEntries()
	{
		lock (_values)
		{
			return _values.ToArray();
		}
	}

	public void Set(string key, string value)
	{
		lock (_values)
		{
			_values[key] = value;
		}
	}

	public string GetOrAdd(string key, string value)
	{
		lock (_values)
		{
			if (!_values.TryGetValue(key, out var current))
			{
				_values[key] = current = value;
			}

			return current;
		}
	}

	public bool Remove(string key)
	{
		lock (_values)
		{
			return _values.Remove(key);
		}
	}

	public void Remove(IReadOnlyCollection<string> keys)
	{
		lock (_values)
		{
			foreach (var key in keys)
			{
				_values.Remove(key);
			}
		}
	}

	public void Clear()
	{
		lock (_values)
		{
			_values.Clear();
		}
	}
}
