#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// A misspelled word's suggestions (a Hunspell suggest and a sort), computed the first time an automation client
/// reads them, not for every flagged word on every edit.
/// </summary>
/// <remarks>
/// It holds the word and the service only, never the layout the word came from: a spelling peer keeps its suggestions
/// across edits. Automation peers read it on the UI thread; two concurrent first reads would compute the list twice
/// and keep one.
/// </remarks>
internal sealed class LazySpellingSuggestions : IReadOnlyList<string>
{
	private readonly ISpellCheckingService _service;
	private readonly string _word;
	private IReadOnlyList<string>? _value;

	internal LazySpellingSuggestions(ISpellCheckingService service, string word)
	{
		_service = service;
		_word = word;
	}

	private IReadOnlyList<string> Value => LazyInitializer.EnsureInitialized(ref _value, Compute);

	private IReadOnlyList<string> Compute()
		=> _service.GetSpellCheckSuggestions(_word, new List<int>(1) { _word.Length }, 0, _word.Length)?.suggestions is { Count: > 0 } suggestions
			? suggestions.ToArray()
			: Array.Empty<string>();

	public string this[int index] => Value[index];

	public int Count => Value.Count;

	public IEnumerator<string> GetEnumerator() => Value.GetEnumerator();

	global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
