#nullable enable

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Uno.Storage.Internal;

/// <summary>
/// The serialized settings of a single <see cref="Windows.Storage.ApplicationDataContainer"/>.
/// </summary>
/// <remarks>
/// A store holds nothing but the application's own keys, so no key is reserved. Implementations read from the
/// native store on demand, and every member is safe to call from any thread.
/// </remarks>
internal interface ISettingsStore
{
	int Count { get; }

	bool ContainsKey(string key);

	bool TryGetValue(string key, [NotNullWhen(true)] out string? value);

	/// <summary>
	/// A snapshot of the keys, unaffected by later changes.
	/// </summary>
	IReadOnlyCollection<string> GetKeys();

	/// <summary>
	/// A snapshot of the settings, unaffected by later changes.
	/// </summary>
	IReadOnlyCollection<KeyValuePair<string, string>> GetEntries();

	void Set(string key, string value);

	/// <summary>
	/// Sets a key that has no value yet, and returns the value the key has afterwards.
	/// </summary>
	string GetOrAdd(string key, string value);

	bool Remove(string key);

	/// <summary>
	/// Removes several settings in a single write, where the native store has one.
	/// </summary>
	void Remove(IReadOnlyCollection<string> keys);

	void Clear();
}
